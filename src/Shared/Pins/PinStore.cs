using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Pins
{
    /// <summary>What <see cref="PinStore.Load"/> found. <see cref="Problem"/> is null when the file is fine (or does not exist).</summary>
    public sealed class PinList
    {
        public readonly List<Pin> Pins = new List<Pin>();
        /// <summary>Slots that were freed, oldest first: they are handed out again only when no never-used slot is left.</summary>
        public readonly List<int> Freed = new List<int>();
        public string Problem;
        /// <summary>The file exists but could not be opened (locked, no access): it must not be overwritten.</summary>
        internal bool Unreadable;
        /// <summary>The file was read but something in it is unusable: it is copied aside before the next write.</summary>
        internal bool Damaged;

        public Pin Find(string key) { return Pins.Find(p => p.Key == key); }
    }

    /// <summary>
    /// The person's pinned buttons, <c>%APPDATA%\BIMRadar\Mcp\pinned.json</c>. Every change reads the file again first (two Revit sessions do not wipe each
    /// other), writes atomically and keeps the previous version as pinned.json.bak. A damaged file counts as no pins; it is copied to pinned.json.damaged
    /// before anything is written over it, and the .bak is left alone then. Nothing here throws.
    /// </summary>
    public sealed class PinStore
    {
        /// <summary>The number of pin command classes (run tools/gen_pin_slots.py after changing it).</summary>
        public const int Slots = 30;
        private const long MaxFileBytes = 1024 * 1024;

        private readonly string _path;

        public PinStore(string path) { _path = path; }

        public string Path { get { return _path; } }

        public static string DefaultPath() { return System.IO.Path.Combine(DataFolder(), "pinned.json"); }

        /// <summary>Where the person's own button pictures are kept (16 and 32 px copies).</summary>
        public static string IconFolder() { return System.IO.Path.Combine(DataFolder(), "pin-icons"); }

        private static string DataFolder()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(appData, "BIMRadar", "Mcp");
        }

        public PinList Load()
        {
            var list = new PinList();
            string text;
            try
            {
                if (!File.Exists(_path)) { return list; }
                if (new FileInfo(_path).Length > MaxFileBytes) { return Damaged(list, "the file is too large"); }
                text = File.ReadAllText(_path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                list.Unreadable = true;
                list.Problem = "The pinned buttons could not be read (" + ex.GetType().Name + ": " + ex.Message + ").";
                return list;
            }

            try
            {
                var root = Json.Parse(text) as Dictionary<string, object>;
                object pins;
                if (root == null || !root.TryGetValue("pins", out pins) || !(pins is List<object>)) { return Damaged(list, "it has no list of pins"); }

                int bad = 0;
                var slots = new HashSet<int>();
                var keys = new HashSet<string>();
                foreach (object item in (List<object>)pins)
                {
                    Pin p = ReadPin(item as Dictionary<string, object>);
                    if (p == null || !slots.Add(p.Slot) || !keys.Add(p.Key)) { bad++; continue; }
                    list.Pins.Add(p);
                }
                object freed;
                if (root.TryGetValue("freed", out freed) && freed is List<object>)
                {
                    foreach (object v in (List<object>)freed)
                    {
                        int slot;
                        if (TrySlot(v, out slot) && !list.Freed.Contains(slot)) { list.Freed.Add(slot); }
                    }
                }
                list.Pins.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                if (bad > 0)
                {
                    list.Damaged = true;
                    list.Problem = bad + " pinned button(s) in the pin file are damaged and are not shown.";
                }
                return list;
            }
            catch (Exception ex)
            {
                return Damaged(list, ex.Message);
            }
        }

        private static PinList Damaged(PinList list, string why)
        {
            list.Pins.Clear();
            list.Damaged = true;
            list.Problem = "The pinned buttons file is damaged, so there are no pinned buttons (" + why + "). Pin your routines again.";
            return list;
        }

        private static Pin ReadPin(Dictionary<string, object> d)
        {
            if (d == null) { return null; }
            object v;
            int slot;
            if (!d.TryGetValue("slot", out v) || !TrySlot(v, out slot)) { return null; }
            var p = new Pin
            {
                Slot = slot,
                Kind = Text(d, "kind"),
                Store = Text(d, "store"),
                Id = Text(d, "id"),
                Name = Text(d, "name"),
                Panel = Text(d, "panel"),
                Icon = PinIcons.Clean(Text(d, "icon")),
                Tip = Text(d, "tip") ?? ""
            };
            if (p.Kind != Pin.Routine && p.Kind != Pin.Workflow) { return null; }
            if (p.Store != RoutineStore.Personal && p.Store != RoutineStore.Team) { return null; }
            if (RoutineValidation.SlugProblem(p.Id) != null) { return null; }
            if (PinText.NameProblem(p.Name) != null || PinText.PanelProblem(p.Panel) != null) { return null; }
            return p;
        }

        private static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }

        private static bool TrySlot(object v, out int slot)
        {
            slot = -1;
            if (!(v is long)) { return false; }
            long l = (long)v;
            if (l < 0 || l >= Slots) { return false; }
            slot = (int)l;
            return true;
        }

        // ---------------------------------------------------------------- change

        /// <summary>
        /// Pins (or, when the same routine or workflow is pinned already, edits: it keeps its slot). <paramref name="unavailable"/> are slots this Revit session
        /// has already used; a new pin never gets one of them. Returns null when saved (<paramref name="saved"/> is the stored pin), otherwise the reason.
        /// </summary>
        public string Put(Pin pin, ICollection<int> unavailable, out Pin saved)
        {
            saved = null;
            string problem = PinText.NameProblem(pin.Name) ?? PinText.PanelProblem(pin.Panel);
            if (problem != null) { return problem; }
            if (RoutineValidation.SlugProblem(pin.Id) != null) { return "This item has no valid id, so it cannot be pinned."; }

            PinList list = Load();
            if (list.Unreadable) { return list.Problem; }

            Pin p = pin.Copy();
            p.Name = p.Name.Trim();
            p.Panel = p.Panel.Trim();
            p.Icon = PinIcons.Clean(p.Icon);
            // "my tools" typed for an existing "My Tools" means that panel
            Pin samePanel = list.Pins.Find(x => string.Equals(x.Panel, p.Panel, StringComparison.OrdinalIgnoreCase) && x.Key != p.Key);
            if (samePanel != null) { p.Panel = samePanel.Panel; }

            Pin old = list.Find(p.Key);
            if (old != null)
            {
                p.Slot = old.Slot;
                list.Pins[list.Pins.IndexOf(old)] = p;
            }
            else
            {
                p.Slot = FreeSlot(list, unavailable);
                if (p.Slot < 0)
                {
                    return list.Pins.Count >= Slots
                        ? "All " + Slots + " pinned buttons are in use. Unpin one first."
                        : "No free button is left until Revit is restarted (a freed one is not reused while Revit runs).";
                }
                list.Freed.Remove(p.Slot);
                list.Pins.Add(p);
            }

            problem = Write(list);
            if (problem == null) { saved = p.Copy(); }
            return problem;
        }

        /// <summary>Removes a pin. Returns null when done (also when it was not pinned), otherwise the reason.</summary>
        public string Remove(string key)
        {
            PinList list = Load();
            if (list.Unreadable) { return list.Problem; }
            Pin old = list.Find(key);
            if (old == null) { return null; }
            list.Pins.Remove(old);
            list.Freed.Remove(old.Slot);
            list.Freed.Add(old.Slot);
            return Write(list);
        }

        /// <summary>A never-used slot first, then the one freed longest ago; -1 when none is free.</summary>
        private static int FreeSlot(PinList list, ICollection<int> unavailable)
        {
            Predicate<int> free = s => !list.Pins.Exists(p => p.Slot == s) && (unavailable == null || !unavailable.Contains(s));
            for (int i = 0; i < Slots; i++) { if (free(i) && !list.Freed.Contains(i)) { return i; } }
            foreach (int i in list.Freed) { if (free(i)) { return i; } }
            return -1;
        }

        private string Write(PinList list)
        {
            string temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                var pins = new List<object>();
                list.Pins.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                foreach (Pin p in list.Pins)
                {
                    pins.Add(new Dictionary<string, object>
                    {
                        { "slot", p.Slot }, { "kind", p.Kind }, { "store", p.Store }, { "id", p.Id },
                        { "name", p.Name }, { "icon", p.Icon }, { "panel", p.Panel }, { "tip", p.Tip ?? "" }
                    });
                }
                var freed = new List<object>();
                foreach (int s in list.Freed) { freed.Add(s); }
                var root = new Dictionary<string, object> { { "format_version", 1 }, { "pins", pins }, { "freed", freed } };

                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path));
                File.WriteAllText(temp, RoutineJson.WriteIndented(root), new UTF8Encoding(false));
                if (!File.Exists(_path)) { File.Move(temp, _path); }
                else if (list.Damaged)
                {
                    // keep the damaged file for a person to look at, and do not replace the last good .bak with it
                    File.Copy(_path, _path + ".damaged", true);
                    File.Replace(temp, _path, null);
                }
                else { File.Replace(temp, _path, _path + ".bak"); }
                return null;
            }
            catch (Exception ex)
            {
                return "The pinned buttons could not be saved (" + ex.GetType().Name + ": " + ex.Message + ").";
            }
            finally
            {
                try { if (File.Exists(temp)) { File.Delete(temp); } } catch (Exception) { }
            }
        }
    }
}
