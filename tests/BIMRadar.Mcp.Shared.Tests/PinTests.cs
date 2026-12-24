using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared.Pins;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static Pin NewPin(string id, string panel = "My Tools", string store = "personal", string kind = "routine")
        {
            return new Pin { Kind = kind, Store = store, Id = id, Name = "Button " + id, Panel = panel };
        }

        private static Pin Put(PinStore store, Pin pin, PinSession session = null)
        {
            Pin saved;
            string problem = store.Put(pin, session == null ? null : session.UsedSlots, out saved);
            True(problem == null, "pinned: " + problem);
            return saved;
        }

        private static string PinRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 12 && dir != null; i++, dir = Path.GetDirectoryName(dir))
            {
                if (File.Exists(Path.Combine(dir, "CONTEXT.md"))) { return dir; }
            }
            throw new Exception("repository root not found");
        }

        private static byte[] PngHeader(int width, int height)
        {
            var b = new byte[33];
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
            for (int i = 0; i < 4; i++) { b[16 + i] = (byte)(width >> (24 - 8 * i)); b[20 + i] = (byte)(height >> (24 - 8 * i)); }
            return b;
        }

        private static void RegisterPins()
        {
            Add("pins: a pin keeps its slot when edited; store, id and kind are what it is bound to", () =>
            {
                var store = new PinStore(Path.Combine(TempDir(), "pinned.json"));
                Equal(0, store.Load().Pins.Count, "no file, no pins");
                True(store.Load().Problem == null, "a missing file is not a problem");
                Pin a = Put(store, NewPin("a"));
                Pin b = Put(store, NewPin("b"));
                Put(store, NewPin("a", store: "team"));
                Put(store, NewPin("a", kind: "workflow"));
                Equal(0, a.Slot, "first slot");
                Equal(1, b.Slot, "second slot");
                Equal(4, store.Load().Pins.Count, "same id in another store or kind is another pin");

                Pin edit = a.Copy();
                edit.Name = "Renamed";
                edit.Panel = "Doors";
                edit.Icon = "door";
                Equal(0, Put(store, edit).Slot, "an edit keeps the slot");
                Pin read = store.Load().Find(a.Key);
                Equal("Renamed", read.Name, "name");
                Equal("Doors", read.Panel, "panel");
                Equal("door", read.Icon, "icon");
                Equal(4, store.Load().Pins.Count, "no second copy");
                True(File.Exists(store.Path + ".bak"), "previous version kept");
                Equal("My Tools", Put(store, NewPin("c", "my tools")).Panel, "an existing panel typed in another case is that panel");
            });

            Add("pins: unpin and re-pin in one session never reuses the slot; the old button does nothing", () =>
            {
                var store = new PinStore(Path.Combine(TempDir(), "pinned.json"));
                var session = new PinSession();
                Pin a = Put(store, NewPin("a"), session);
                Pin b = Put(store, NewPin("b"), session);
                Equal(2, session.Sync(store.Load().Pins).Count, "both shown");
                Equal(a.Key, session.TargetOf(a.Slot).Key, "bound by key");

                True(store.Remove(a.Key) == null, "removed");
                Equal(1, session.Sync(store.Load().Pins).Count, "one left");
                True(session.TargetOf(a.Slot) == null, "the unpinned button runs nothing");
                Equal(b.Key, session.TargetOf(b.Slot).Key, "the other is untouched");

                Pin again = Put(store, NewPin("a"), session);
                True(again.Slot != a.Slot && again.Slot != b.Slot, "a new slot, not the freed one");
                Equal(2, session.Sync(store.Load().Pins).Count, "shown at once");
                True(store.Remove("routine:personal/nothing") == null, "unpinning what is not pinned is fine");
            });

            Add("pins: after a restart, never-used slots go first, then the longest freed", () =>
            {
                var store = new PinStore(Path.Combine(TempDir(), "pinned.json"));
                for (int i = 0; i < PinStore.Slots; i++) { Put(store, NewPin("r" + i)); }
                Pin saved;
                True(store.Put(NewPin("extra"), null, out saved).Contains("Unpin one first"), "full");
                True(store.Remove("routine:personal/r7") == null, "free 7");
                True(store.Remove("routine:personal/r3") == null, "free 3");
                Equal(7, Put(store, NewPin("x")).Slot, "longest freed first");
                Equal(3, Put(store, NewPin("y")).Slot, "then the next");

                var other = new PinStore(Path.Combine(TempDir(), "pinned.json"));
                Put(other, NewPin("a"));
                other.Remove("routine:personal/a");
                Equal(1, Put(other, NewPin("b")).Slot, "an unused slot is preferred over a freed one");

                var session = new PinSession();
                session.Sync(store.Load().Pins);
                store.Remove("routine:personal/x");
                session.Sync(store.Load().Pins);
                True(store.Put(NewPin("z"), session.UsedSlots, out saved).Contains("restarted"), "only a retired slot is free: says restart");
            });

            Add("pins: a slot that another Revit session gave to something else stays hidden here", () =>
            {
                var store = new PinStore(Path.Combine(TempDir(), "pinned.json"));
                var session = new PinSession();
                for (int i = 0; i < PinStore.Slots; i++) { Put(store, NewPin("r" + i)); }
                session.Sync(store.Load().Pins);
                store.Remove("routine:personal/r0");   // the other session
                Equal(0, Put(store, NewPin("theirs")).Slot, "the other session may reuse it");
                List<Pin> shown = session.Sync(store.Load().Pins);
                True(!shown.Any(p => p.Id == "theirs"), "not drawn on a button bound to something else");
                True(session.TargetOf(0) == null, "and the old button runs nothing");
            });

            Add("pins: a damaged file counts as no pins, says so, and is kept aside on the next write", () =>
            {
                string path = Path.Combine(TempDir(), "pinned.json");
                var store = new PinStore(path);
                Put(store, NewPin("a"));
                Put(store, NewPin("b"));
                string good = File.ReadAllText(path + ".bak");
                File.WriteAllText(path, "{ \"pins\": [");
                PinList list = store.Load();
                Equal(0, list.Pins.Count, "no pins");
                True(list.Problem != null && list.Problem.Contains("damaged"), "says so: " + list.Problem);
                Put(store, NewPin("c"));
                Equal(1, store.Load().Pins.Count, "works again");
                True(store.Load().Problem == null, "clean");
                Equal("{ \"pins\": [", File.ReadAllText(path + ".damaged"), "damaged file kept");
                Equal(good, File.ReadAllText(path + ".bak"), "the last good backup is not overwritten");

                File.WriteAllText(path, "[1]");
                True(store.Load().Problem != null, "not an object");
                File.WriteAllText(path, "{\"pins\":[{\"slot\":99,\"kind\":\"routine\",\"store\":\"personal\",\"id\":\"a\",\"name\":\"A\",\"panel\":\"P\"},"
                    + "{\"slot\":1,\"kind\":\"routine\",\"store\":\"personal\",\"id\":\"../x\",\"name\":\"A\",\"panel\":\"P\"},"
                    + "{\"slot\":2,\"kind\":\"routine\",\"store\":\"personal\",\"id\":\"ok\",\"name\":\"A\",\"panel\":\"P\",\"icon\":\"user:..\\\\..\\\\x\"}]}");
                PinList partly = store.Load();
                Equal(1, partly.Pins.Count, "only the usable entry");
                Equal(PinIcons.Default, partly.Pins[0].Icon, "an unsafe icon value is replaced");
                True(partly.Problem.StartsWith("2 "), "counted: " + partly.Problem);
            });

            Add("pins: a missing target is found by store and id only (never another store's)", () =>
            {
                Pin p = NewPin("a", store: "team");
                Equal("routine:team/a", p.Key, "key");
                True(p.Key != NewPin("a").Key, "store is part of the key");
                True(p.Key != NewPin("a", store: "team", kind: "workflow").Key, "kind too");
            });

            Add("pins: button and panel names, two-line labels", () =>
            {
                True(PinText.NameProblem("  ") != null, "empty name");
                True(PinText.NameProblem(new string('a', 41)) != null, "too long");
                True(PinText.NameProblem("a\nb") != null, "one line");
                True(PinText.NameProblem("Renumber doors") == null, "fine");
                True(PinText.PanelProblem("mcp") != null, "BIMRadar's own panel is refused");
                True(PinText.PanelProblem("My Tools") == null, "default panel fine");
                Equal("Renumber\ndoors", PinText.Wrap("Renumber doors"), "wrapped");
                Equal("Doors", PinText.Wrap("Doors"), "short stays");
                Equal(40, PinText.Prefill(new string('x', 60)).Length, "prefill cut");
                Equal("My Tools,Doors", string.Join(",", PinText.PanelChoices(new[] { NewPin("a", "Doors"), NewPin("b", "my tools") })), "choices");
            });

            Add("pins: own picture rules (PNG only, size limits) and fitting into 16 and 32 px", () =>
            {
                string dir = TempDir();
                string png = Path.Combine(dir, "p.png");
                int w, h;
                File.WriteAllBytes(png, PngHeader(64, 32));
                True(PinImage.Check(png, out w, out h) == null, "accepted");
                Equal(64, w, "width");
                Equal(32, h, "height");
                File.WriteAllText(png, "not a picture, renamed to png");
                True(PinImage.Check(png, out w, out h).Contains("not a PNG"), "wrong content");
                File.WriteAllBytes(png, new byte[3]);
                True(PinImage.Check(png, out w, out h) != null, "truncated");
                File.WriteAllBytes(png, PngHeader(0, 5));
                True(PinImage.Check(png, out w, out h).Contains("damaged"), "zero width");
                File.WriteAllBytes(png, PngHeader(9000, 10));
                True(PinImage.Check(png, out w, out h).Contains("4096"), "too many pixels");
                using (var s = File.Create(png)) { s.SetLength(PinImage.MaxBytes + 1); }
                True(PinImage.Check(png, out w, out h).Contains("5 MB"), "too many bytes");
                True(PinImage.Check(Path.Combine(dir, "none.png"), out w, out h).Contains("not found"), "missing");

                double x, y, fw, fh;
                PinImage.Fit(64, 32, 32, out x, out y, out fw, out fh);
                True(x == 0 && y == 8 && fw == 32 && fh == 16, "wide picture is centred");
                PinImage.Fit(10, 40, 16, out x, out y, out fw, out fh);
                True(x == 6 && y == 0 && fw == 4 && fh == 16, "tall picture is centred");
                PinImage.Fit(8, 8, 32, out x, out y, out fw, out fh);
                True(fw == 32 && fh == 32, "small pictures are scaled up");
                PinImage.Fit(4000, 1, 16, out x, out y, out fw, out fh);
                True(fh == 1, "never thinner than a pixel");
            });

            Add("pins: every built-in icon has its 16 and 32 px PNG, embedded by the project", () =>
            {
                string revit = Path.Combine(PinRepoRoot(), "src", "BIMRadar.Mcp.Revit");
                Equal(12, PinIcons.BuiltIn.Length, "about twelve");
                foreach (string name in PinIcons.BuiltIn)
                {
                    foreach (int size in new[] { 16, 32 })
                    {
                        int w, h;
                        string file = Path.Combine(revit, "Resources", "pins", "pin-" + name + size + ".png");
                        True(PinImage.Check(file, out w, out h) == null && w == size && h == size, file);
                    }
                }
                True(File.ReadAllText(Path.Combine(revit, "BIMRadar.Mcp.Revit.csproj")).Contains("Resources\\pins\\*.png"), "embedded");
            });

            Add("pins: the generated command file has one class per slot, each running its own slot", () =>
            {
                string text = File.ReadAllText(Path.Combine(PinRepoRoot(), "src", "BIMRadar.Mcp.Revit", "UI", "Pins", "PinSlotCommands.cs"));
                Equal(PinStore.Slots, System.Text.RegularExpressions.Regex.Matches(text, @"public sealed class PinSlot\d\d : IExternalCommand").Count, "classes");
                for (int i = 0; i < PinStore.Slots; i++)
                {
                    True(text.Contains("typeof(PinSlot" + i.ToString("00") + ")"), "in the pool: " + i);
                    True(text.Contains("PinLauncher.Run(commandData.Application, " + i + ");"), "runs slot " + i);
                }
            });

            Add("settings reset: switches on, team folder and other keys kept", () =>
            {
                string path = Path.Combine(TempDir(), "settings.json");
                File.WriteAllText(path, "{\"allowWrites\": false, \"allowDelete\": \"yes\", \"teamRoutinesFolder\": \"%USERPROFILE%\\\\team\", \"mine\": 5}");
                var store = new SettingsStore(path);
                string note;
                True(store.Reset(DateTime.Now, out note) == null && note == null, "reset");
                McpSettings s = store.Load();
                True(s.AllowWrites && s.AllowDelete && s.AllowRunCode && s.AllowExportOverwrite && s.Problem == null, "all on");
                Equal("%USERPROFILE%\\team", store.StoredTeamRoutinesFolder(), "team folder as typed");
                True(File.ReadAllText(path).Contains("\"mine\""), "other keys kept");
                True(File.Exists(path + ".bak"), "backup");
            });

            Add("settings reset: a damaged file is repaired, the team folder recovered, a copy and the last backup kept", () =>
            {
                string path = Path.Combine(TempDir(), "settings.json");
                File.WriteAllText(path + ".bak", "good backup");
                string broken = "{\"allowWrites\": false,, \"teamRoutinesFolder\": \"\\\\\\\\server\\\\share\", }";
                File.WriteAllText(path, broken);
                var store = new SettingsStore(path);
                True(store.Load().Problem != null, "unreadable before");
                string note;
                True(store.Reset(new DateTime(2026, 1, 2, 3, 4, 5), out note) == null, "reset");
                True(store.Load().Problem == null && store.Load().AllowWrites, "usable again");
                Equal("\\\\server\\share", store.StoredTeamRoutinesFolder(), "team folder recovered");
                Equal(broken, File.ReadAllText(path + ".damaged-20260102-030405"), "copy of the damaged file");
                Equal("good backup", File.ReadAllText(path + ".bak"), "last backup untouched");
                True(note.Contains("damaged"), "told: " + note);

                File.WriteAllText(path, "{\"teamRoutinesFolder\": \"C:\\te");
                True(store.Reset(DateTime.Now, out note) == null, "reset");
                True(note.Contains("could not be recovered"), "says the folder is lost: " + note);
                True(store.StoredTeamRoutinesFolder() == null, "none");

                File.WriteAllText(path, "[]");
                True(store.Reset(DateTime.Now, out note) == null && store.Load().Problem == null, "not an object");
                File.Delete(path);
                True(store.Reset(DateTime.Now, out note) == null && File.Exists(path), "missing file is created");
            });
        }
    }
}
