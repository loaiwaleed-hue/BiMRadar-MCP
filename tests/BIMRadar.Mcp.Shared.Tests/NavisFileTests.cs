using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

            Add("files: open asks only when something is loaded and always warns then; append always asks; No loads nothing", () =>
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
                Throws<RpcException>(() => Files(store, true, confirm, A("paths", L(b), "dry_run", false)));
                Equal(2, confirm.Asked, "asked twice");
                Equal(a, store.Loaded.Single(), "unchanged");
                Throws<RpcException>(() => Files(new FakeFiles(), true, confirm, A("paths", L(b), "dry_run", false)));
                Equal(3, confirm.Asked, "append asks on an empty document too");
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
