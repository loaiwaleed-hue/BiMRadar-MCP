using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared.Recipes;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class FakeFiles : IFileStore
        {
            internal readonly List<string> Loaded = new List<string>();
            internal readonly List<string> Refuse = new List<string>();
            internal int Calls;
            public bool HasContent { get { return Loaded.Count > 0; } }
            public string Title { get { return "t"; } }
            public bool TryOpen(string path) { Calls++; if (Refused(path)) { return false; } Loaded.Clear(); Loaded.Add(path); return true; }
            public bool TryAppend(string path) { Calls++; if (Refused(path)) { return false; } Loaded.Add(path); return true; }
            public IList<string> ModelFiles() { return Loaded.ToList(); }
            private bool Refused(string path) { return Refuse.Contains(Path.GetFileName(path)); }
        }

        private sealed class FakeNwc : INwcStore
        {
            internal readonly List<LoadedFile> Loaded = new List<LoadedFile>();
            internal readonly Dictionary<string, string> Shares = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            internal readonly List<string> Done = new List<string>();
            internal string Document = "";
            internal bool Open = true, Succeeds = true;
            public bool HasContent { get { return Open; } }
            public string Title { get { return "t"; } }
            public string DocumentFile { get { return Document; } }
            public bool TryOpen(string path) { Done.Add("open"); return Succeeds; }
            public bool TryAppend(string path) { Done.Add("append"); return Succeeds; }
            public bool TryRefresh() { Done.Add("refresh"); return Succeeds; }
            public IList<string> ModelFiles() { return Loaded.Select(f => f.FileName).ToList(); }
            public IList<LoadedFile> LoadedFiles() { return Loaded.ToList(); }
            public string ShareOf(string drive) { string s; return Shares.TryGetValue(drive, out s) ? s : null; }
        }

        private static Dictionary<string, object> Update(FakeNwc store, CountingConfirm confirm, string path, bool apply = true, McpSettings settings = null)
        {
            var args = apply ? A("path", path, "dry_run", false) : A("path", path);
            return new FileOps(() => settings ?? McpSettings.AllOn(null), new NoAudit(), confirm, () => "u").Update(store, args);
        }

        private sealed class CountingConfirm : IConfirm
        {
            internal bool Yes = true;
            internal int Asked;
            public bool Confirm(string title, string message) { Asked++; return Yes; }
        }

        private static string NewFile(string dir, string name)
        {
            string p = Path.Combine(dir, name);
            File.WriteAllText(p, "12345");
            return p;
        }

        private static Dictionary<string, object> Files(FakeFiles store, bool append, CountingConfirm confirm, Dictionary<string, object> args, McpSettings settings = null)
        {
            return new FileOps(() => settings ?? McpSettings.AllOn(null), new NoAudit(), confirm, () => "u").Run(store, append, args);
        }

        private static void RegisterNavisworksFiles()
        {
            Add("update_nwc: opening and appending do not ask; only a refresh waits for a Yes", () =>
            {
                string a = NewFile(TempDir(), "a.nwc");
                var confirm = new CountingConfirm();
                var empty = new FakeNwc { Open = false };
                Equal("opened", Update(empty, confirm, a)["action"], "open");
                Equal(0, confirm.Asked, "empty document");
                var other = new FakeNwc { Document = "C:\\p\\all.nwf" };
                Equal("appended", Update(other, confirm, a)["action"], "append");
                Equal(0, confirm.Asked, "appending loses nothing");
                var loaded = new FakeNwc();
                loaded.Loaded.Add(new LoadedFile { FileName = a, SourceFileName = "C:\\p\\a.rvt" });
                var r = Update(loaded, confirm, a);
                Equal("refreshed", r["action"], "refresh");
                Equal(a, r["file"], "file");
                True(((string)r["note"]).Contains("cannot check"), "claims no more than it knows");
                Equal("open,append,refresh", string.Join(",", empty.Done.Concat(other.Done).Concat(loaded.Done)), "one call each");
                Equal(1, confirm.Asked, "asked for the refresh only");
                confirm.Yes = false;
                Throws<RpcException>(() => Update(loaded, confirm, a));
                Equal(1, loaded.Done.Count, "No does nothing");
            });

            Add("update_nwc: preview by default, the write switch, a failed refresh", () =>
            {
                string a = NewFile(TempDir(), "a.nwc");
                var store = new FakeNwc();
                store.Loaded.Add(new LoadedFile { FileName = a });
                var confirm = new CountingConfirm();
                var preview = Update(store, confirm, a, false, McpSettings.Closed(null, null));
                Equal("refresh", preview["action"], "what it would do");
                Equal(false, preview["applyEnabled"], "switch off");
                Equal(ErrorCodes.Disabled, Throws<RpcException>(() => Update(store, confirm, a, true, McpSettings.Closed(null, null))).Code, "refused");
                Equal(0, store.Done.Count + confirm.Asked, "nothing done");
                store.Succeeds = false;
                True(Throws<RpcException>(() => Update(store, confirm, a)).Message.StartsWith("Could not refresh", StringComparison.Ordinal), "failure");
            });

            Add("update_nwc: the same file written differently is refreshed, never appended", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwc");
                string sep = Path.DirectorySeparatorChar.ToString();
                foreach (LoadedFile f in new[]
                {
                    new LoadedFile { FileName = a.ToUpperInvariant().Replace(".NWC", ".nwc") },
                    new LoadedFile { FileName = dir + sep + "x" + sep + ".." + sep + "." + sep + "a.nwc" },
                    new LoadedFile { FileName = "C:\\cache\\a.rvt", SourceFileName = a }
                })
                {
                    var store = new FakeNwc();
                    store.Loaded.Add(f);
                    Equal("refresh", Update(store, new CountingConfirm(), a, false)["action"], f.FileName);
                }
                var opened = new FakeNwc { Document = a }; // the NWC itself was opened
                Equal("refresh", Update(opened, new CountingConfirm(), a, false)["action"], "document file");
                Func<string, string> share = d => d.ToUpperInvariant() == "Z:" ? "\\\\server\\jobs" : null;
                Equal(SamePath.Normal("\\\\server\\jobs\\m\\a.nwc", null), SamePath.Normal("Z:/m/a.nwc", share), "mapped drive");
                Equal("\\\\server\\jobs\\a.nwc", SamePath.Normal("\\\\?\\UNC\\server\\jobs\\..\\a.nwc", null), "long form, '..' stays in the share");
                Equal("C:\\a.nwc", SamePath.Normal("C:\\x\\..\\..\\a.nwc", null), "drive stays");
            });

            Add("update_nwc: the same name from elsewhere, or a name alone, is refused with what the files show", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwc");
                string twin = NewFile(TempDir(), "a.nwc"), older = NewFile(TempDir(), "A.nwc");
                File.SetLastWriteTimeUtc(twin, File.GetLastWriteTimeUtc(a));
                File.WriteAllText(older, "1");
                var cases = new[]
                {
                    new[] { twin, "may be this file" },
                    new[] { older, "looks like another file" },
                    new[] { "\\\\other\\share\\a.nwc", "cannot tell" },
                    new[] { "a.nwc", "cannot tell" }
                };
                foreach (string[] c in cases)
                {
                    var store = new FakeNwc();
                    store.Loaded.Add(new LoadedFile { FileName = c[0] });
                    RpcException ex = Throws<RpcException>(() => Update(store, new CountingConfirm(), a));
                    True(ex.Message.Contains(c[1]), ex.Message);
                    Equal(0, store.Done.Count, "nothing loaded");
                }
                var both = new FakeNwc();
                both.Loaded.Add(new LoadedFile { FileName = twin });
                both.Loaded.Add(new LoadedFile { FileName = a });
                Equal("refresh", Update(both, new CountingConfirm(), a, false)["action"], "the exact path wins");
            });

            Add("update_nwc: an open NWD, a file packed in an NWD and a missing or wrong file are refused", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwc"), nwd = NewFile(dir, "a.nwd");
                var open = new FakeNwc { Document = "C:\\p\\All.NWD" };
                True(Throws<RpcException>(() => Update(open, new CountingConfirm(), a, false)).Message.Contains("Open the NWF"), "NWD");
                var packed = new FakeNwc { Document = "C:\\p\\all.nwf" };
                packed.Loaded.Add(new LoadedFile { FileName = "a.nwc", InNwd = "C:\\p\\pack.nwd" });
                True(Throws<RpcException>(() => Update(packed, new CountingConfirm(), a)).Message.Contains("pack.nwd"), "packed");
                var store = new FakeNwc();
                True(Throws<RpcException>(() => Update(store, new CountingConfirm(), Path.Combine(dir, "gone.nwc"))).Message.Contains("not on disk"), "missing");
                Throws<RpcException>(() => Update(store, new CountingConfirm(), nwd));
                Throws<RpcException>(() => Update(store, new CountingConfirm(), "a.nwc"));
                Equal(0, open.Done.Count + packed.Done.Count + store.Done.Count, "nothing loaded");
            });

            Add("files: a preview lists sizes and loads nothing, even with writes off", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwc"), b = NewFile(dir, "b.RVT");
                var store = new FakeFiles();
                var confirm = new CountingConfirm();
                var r = Files(store, true, confirm, A("paths", L(a, b, a)), McpSettings.Closed(null, null));
                Equal(true, r["dryRun"], "default is a preview");
                Equal(2, ((List<object>)r["files"]).Count, "duplicate dropped");
                Equal(10L, r["totalBytes"], "sizes");
                Equal(false, r["applyEnabled"], "switch is off");
                Equal(0, store.Calls + confirm.Asked, "nothing done");
                RpcException off = Throws<RpcException>(() => Files(store, true, confirm, A("paths", L(a), "dry_run", false), McpSettings.Closed(null, null)));
                Equal(ErrorCodes.Disabled, off.Code, "apply refused");
                Equal(0, store.Calls, "still nothing");
            });

            Add("files: missing, relative and unsupported paths are refused before anything loads", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwc"), txt = NewFile(dir, "a.txt");
                var store = new FakeFiles();
                foreach (string bad in new[] { Path.Combine(dir, "missing.nwd"), "a.nwc", txt })
                {
                    RpcException ex = Throws<RpcException>(() => Files(store, true, new CountingConfirm(), A("paths", L(a, bad), "dry_run", false)));
                    Equal(ErrorCodes.InvalidParams, ex.Code, bad);
                }
                Throws<RpcException>(() => Files(store, true, new CountingConfirm(), A("paths", L())));
                Throws<RpcException>(() => Files(store, false, new CountingConfirm(), A("paths", L(a))));
                Equal(0, store.Calls, "nothing loaded");
            });

            Add("files: only opening over loaded content asks and warns; appending never does; No loads nothing", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwd"), b = NewFile(dir, "b.nwc");
                var store = new FakeFiles();
                var confirm = new CountingConfirm();
                var first = Files(store, false, confirm, A("path", a, "dry_run", false));
                Equal(0, confirm.Asked, "empty document: nothing to lose");
                Equal(1, first["modelCount"], "models returned");
                var preview = Files(store, false, confirm, A("path", b));
                True(((List<object>)preview["warnings"]).Contains(FileOps.UnsavedWarning), "warns");
                confirm.Yes = false;
                Throws<RpcException>(() => Files(store, false, confirm, A("path", b, "dry_run", false)));
                Equal(1, confirm.Asked, "open over content");
                Equal(a, store.Loaded.Single(), "unchanged");
                Files(store, true, confirm, A("paths", L(b), "dry_run", false));
                Files(new FakeFiles(), true, confirm, A("paths", L(b), "dry_run", false));
                Equal(1, confirm.Asked, "append never asks, with or without content");
                Equal(2, store.Loaded.Count, "appended although the answer would be No");
            });

            Add("files: a refused file is reported and the others load; all refused is an error", () =>
            {
                string dir = TempDir();
                string a = NewFile(dir, "a.nwc"), b = NewFile(dir, "bad.nwc");
                var store = new FakeFiles();
                store.Refuse.Add("bad.nwc");
                var r = Files(store, true, new CountingConfirm(), A("paths", L(b, a), "dry_run", false));
                Equal(false, r["ok"], "partial");
                Equal(1, ((List<object>)r["failed"]).Count, "one failed");
                Equal(1, r["modelCount"], "one loaded");
                Throws<RpcException>(() => Files(store, true, new CountingConfirm(), A("paths", L(b), "dry_run", false)));
            });

            Add("confirmation: while the question is open, both errors say BIMRadar waits for Yes or No", () =>
            {
                bool asking = false;
                using (var queued = new ManualResetEventSlim(false))
                using (var shown = new ManualResetEventSlim(false))
                using (var answer = new ManualResetEventSlim(false))
                {
                    var host = new SerialQueue<object>(() => { queued.Set(); return RaiseResult.Accepted; }, null, "Navisworks") { AwaitingClick = () => asking };
                    RpcException first = null;
                    var caller = new Thread(() =>
                    {
                        try { host.Submit("delete", c => { asking = true; shown.Set(); answer.Wait(); return null; }, 2000); }
                        catch (RpcException ex) { first = ex; }
                    });
                    var worker = new Thread(() => { queued.Wait(5000); host.Drain(null); });
                    caller.Start();
                    worker.Start();
                    True(shown.Wait(5000), "question shown");
                    RpcException second = Throws<RpcException>(() => host.Submit("read", c => null, 50));
                    caller.Join(5000);
                    answer.Set();
                    worker.Join(5000);
                    True(first.Code == ErrorCodes.Timeout && first.Message.Contains("click on Yes or No"), first.Message);
                    True(second.Code == ErrorCodes.Busy && second.Message.Contains("click on Yes or No"), second.Message);
                }
            });

            Add("recipe: the documented export_nwc then append_files example is valid and passes the path on", () =>
            {
                var recipe = new RecipeDefinition
                {
                    Id = "export-and-append", Name = "Export NWC and append",
                    Parameters = new List<Routines.RoutineParameter> { Param("name") },
                    Steps = RecipeJson.ParseSteps(Json.Parse(
                        "[{\"tool\":\"export_nwc\",\"app\":\"revit\",\"arguments\":{\"file_name\":\"{{name}}\"}},"
                        + "{\"tool\":\"append_files\",\"app\":\"navisworks\",\"arguments\":{\"paths\":[\"{{steps.1.result.path}}\"]}}]"))
                };
                Equal(0, RecipeValidation.Validate(recipe).Count, "valid");
                var host = new FakeHost { Handler = (s, args) => A("path", "C:\\x\\Tower.nwc") };
                var applied = RunRecipe(recipe, host, A("name", "Tower"));
                Equal(true, applied["ok"], "ran");
                Equal("C:\\x\\Tower.nwc", (string)((List<object>)host.Calls[1]["paths"])[0], "path passed");
                Equal(false, host.Calls[1]["dry_run"], "applied");
                var preview = RunRecipe(recipe, new FakeHost(), A("name", "Tower"), true);
                Equal("skipped", ((Dictionary<string, object>)((List<object>)preview["steps"])[1])["status"], "a preview has no path");
            });
        }
    }
}
