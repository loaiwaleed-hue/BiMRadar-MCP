using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>Viewpoints as a tree of names; Show, restore and saving are recorded in order.</summary>
        private sealed class FakeViews : IClashViewStore<Node>
        {
            public readonly List<ViewNode> Top = new List<ViewNode>();
            public readonly List<string> Calls = new List<string>();
            public string ShowProblem;
            public string FailShowFor;
            public bool SaveThrows, ClearThrows, RestoreThrows, CaptureThrows;

            public static ViewNode Node(string name, ViewKind kind = ViewKind.Viewpoint, Guid? guid = null)
            {
                return new ViewNode { Name = name, Kind = kind, Guid = guid ?? Guid.NewGuid() };
            }

            public IList<ViewNode> Tree() { Index(Top, new List<string>(), new int[0]); return Top; }

            private static void Index(IList<ViewNode> nodes, List<string> folder, int[] path)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    nodes[i].Folder = folder;
                    nodes[i].IndexPath = path.Concat(new[] { i }).ToArray();
                    Index(nodes[i].Children, new List<string>(folder) { nodes[i].Name }, nodes[i].IndexPath);
                }
            }

            public void GoTo(ViewNode node) { Calls.Add("goto " + node.Path); }

            public void SaveCurrentView(IList<string> folder, string name)
            {
                if (SaveThrows) { throw new InvalidOperationException("no insert"); }
                List<ViewNode> level = Top;
                foreach (string part in folder)
                {
                    ViewNode f = level.FirstOrDefault(n => n.Kind == ViewKind.Folder && n.Name == part);
                    if (f == null) { level.Add(f = Node(part, ViewKind.Folder)); }
                    level = f.Children;
                }
                level.RemoveAll(n => n.Kind != ViewKind.Folder && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
                level.Add(Node(name));
                Calls.Add("save " + string.Join("/", folder.Concat(new[] { name })));
            }

            public object CaptureView()
            {
                if (CaptureThrows) { throw new InvalidOperationException("no camera"); }
                Calls.Add("capture");
                return "camera";
            }

            public void RestoreView(object view)
            {
                if (RestoreThrows) { throw new InvalidOperationException("camera stuck"); }
                Calls.Add("restore " + view);
            }

            public string Show(IList<Node> red, IList<Node> green)
            {
                Calls.Add("show " + red[0].Name + "+" + green[0].Name);
                return FailShowFor == red[0].Name ? "cannot show" : ShowProblem;
            }

            public void ClearColours()
            {
                if (ClearThrows) { throw new InvalidOperationException("colours stuck"); }
                Calls.Add("clear");
            }
        }

        private sealed class FakeSave : ISaveStore
        {
            public string Title { get { return "Tower.nwf"; } }
            public readonly List<string> Saved = new List<string>();
            public bool Refuses, WritesNothing;
            public int Refreshes;
            public bool TrySave(string path)
            {
                if (Refuses) { return false; }
                Saved.Add(path);
                if (!WritesNothing) { File.WriteAllText(path, "new content"); }
                return true;
            }
            public bool TryRefresh() { Refreshes++; return !Refuses; }
            public IList<string> ModelFiles() { return new List<string> { "a.nwc", "b.nwc" }; }
        }

        private static FakeViews SampleViews()
        {
            var v = new FakeViews();
            var folder = FakeViews.Node("Coordination", ViewKind.Folder);
            folder.Children.Add(FakeViews.Node("Level 1"));
            folder.Children.Add(FakeViews.Node("Walk", ViewKind.Other));
            v.Top.Add(folder);
            v.Top.Add(FakeViews.Node("Level 1", guid: Guid.Empty));
            return v;
        }

        private static Dictionary<string, object> RunView<TStore>(TStore store, IWriteOp<TStore> op, Dictionary<string, object> args,
            McpSettings settings = null)
        {
            var runner = new WriteRunner<TStore>(() => settings ?? McpSettings.AllOn(null), new NoAudit(), new Answer(), () => "t", "Navisworks");
            var steps = new List<WriteStep<TStore>>
            {
                new WriteStep<TStore> { Op = op, Arguments = WriteRunner<TStore>.WithoutDryRun(args) }
            };
            return ViewpointResults.Tidy(runner.Execute(store, new FakeUndo(), "m", op.Name, args, op.ActionTitle, steps));
        }

        private static CreateClashViewpointsOp<Node> ClashViews(FakeClashStore clashes, FakeModel model)
        {
            return new CreateClashViewpointsOp<Node>(clashes, model, new PathCache(), Unlimited());
        }

        private static SaveOps Saver(string folder, McpSettings settings = null, Answer confirm = null)
        {
            return new SaveOps(() => settings ?? McpSettings.AllOn(null), new NoAudit(), confirm ?? new Answer(), () => "u", () => folder);
        }

        private static void RegisterNavisworksViewpoints()
        {
            Add("viewpoints: list is paged with GUID ids, and path ids when there is no unique GUID", () =>
            {
                var views = SampleViews();
                Guid twin = Guid.NewGuid();
                views.Top.Add(FakeViews.Node("A", guid: twin));
                views.Top.Add(FakeViews.Node("B", guid: twin));
                var all = Rows(ViewpointQueries.List(views, A()), "viewpoints");
                Equal(6, all.Count, "folders and viewpoints");
                Equal("Coordination/Level 1", (string)all[1]["path"], "path");
                Equal(views.Top[0].Guid.ToString(), (string)all[0]["id"], "guid id");
                Equal(2, all[0]["children"], "children");
                Equal("path:1", (string)all[3]["id"], "no guid");
                Equal("path:2", (string)all[4]["id"], "shared guid");
                var page = ViewpointQueries.List(views, A("limit", 2L, "offset", 2L));
                Equal(2, Rows(page, "viewpoints").Count, "page");
            });

            Add("viewpoints: go to by id, Folder/Name or unique name; folders, animations, unknown and ambiguous are refused", () =>
            {
                var views = SampleViews();
                ViewpointQueries.GoTo(views, A("viewpoint", "coordination/level 1"));
                ViewpointQueries.GoTo(views, A("viewpoint", "path:1"));
                ViewpointQueries.GoTo(views, A("viewpoint", "Level 1")); // the path of the top-level one wins over names
                Equal("goto Coordination/Level 1,goto Level 1,goto Level 1", string.Join(",", views.Calls), "shown");
                foreach (string bad in new[] { "Coordination", views.Top[0].Guid.ToString(), "Walk", "nope", "path:9" })
                {
                    Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => ViewpointQueries.GoTo(views, A("viewpoint", bad))).Code, bad);
                }
                views.Top.RemoveAt(1);
                views.Top.Add(FakeViews.Node("Other", ViewKind.Folder));
                views.Top[1].Children.Add(FakeViews.Node("Level 1"));
                True(Throws<RpcException>(() => ViewpointQueries.GoTo(views, A("viewpoint", "Level 1"))).Message.Contains("Use the id"), "ambiguous");
                Equal(3, views.Calls.Count, "nothing shown");
            });

            Add("viewpoints: save previews first, needs overwrite to replace, and does not promise undo", () =>
            {
                var views = SampleViews();
                var preview = RunView<IViewpointStore>(views, new SaveViewpointOp(), A("name", "New", "folder", "Coordination/Deep"));
                Equal(true, preview["canApply"], "can");
                True(((List<object>)preview["warnings"]).Contains(SaveViewpointOp.UndoNotVerified), "undo warning");
                Equal("Coordination/Deep/New", (string)Rows(preview, "items")[0]["viewpoint"], "path, not uniqueId");
                Equal(0, views.Calls.Count, "preview saves nothing");

                var done = RunView<IViewpointStore>(views, new SaveViewpointOp(), A("name", "New", "folder", "Coordination/Deep", "dry_run", false));
                Equal("save Coordination/Deep/New", views.Calls.Single(), "saved");
                True(!((string)done["note"]).Contains("Ctrl+Z in") && ((string)done["note"]).Contains("not been verified"), (string)done["note"]);

                var again = A("name", "level 1", "folder", "Coordination", "dry_run", false);
                True(Throws<RpcException>(() => RunView<IViewpointStore>(views, new SaveViewpointOp(), again)).Message.Contains("overwrite=true"), "exists");
                again["overwrite"] = true;
                RunView<IViewpointStore>(views, new SaveViewpointOp(), again);
                Equal(2, views.Calls.Count, "replaced");
                Throws<RpcException>(() => RunView<IViewpointStore>(views, new SaveViewpointOp(),
                    A("name", "Walk", "folder", "Coordination", "overwrite", true, "dry_run", false)));
                Throws<RpcException>(() => RunView<IViewpointStore>(views, new SaveViewpointOp(), A("name", "a/b")));
                Equal(ErrorCodes.Disabled, Throws<RpcException>(() => RunView<IViewpointStore>(views, new SaveViewpointOp(),
                    A("name", "x", "dry_run", false), McpSettings.Closed(null, null))).Code, "writes off");
            });

            Add("clash viewpoints: results are shown and saved in the test's folder; colours and view are restored", () =>
            {
                FakeModel model;
                var clashes = SampleClashes(out model);
                clashes.Clashes["t1"][1].Details.Item2 = model.RootList[0].Kids[0].Kids[1];
                var views = new FakeViews();
                var args = A("result_ids", L("r1", "r2"));
                var preview = RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), args);
                True(((List<object>)preview["warnings"]).Contains(CreateClashViewpointsOp<Node>.ColoursNote), "colours");
                Equal(0, views.Calls.Count, "preview touches nothing");

                args["dry_run"] = false;
                var done = RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), args);
                Equal("capture,show Geometry+Pipe,save Walls vs Pipes/Clash r1,show Pipe+Door,save Walls vs Pipes/Clash r2,clear,restore camera",
                    string.Join(",", views.Calls), "order");
                var result = (Dictionary<string, object>)done["result"];
                Equal("not verified", (string)result["coloursStored"], "honest");
                Equal(2, ((List<object>)result["saved"]).Count, "saved");
            });

            Add("clash viewpoints: one failure keeps the others; all failing still restores and says why", () =>
            {
                FakeModel model;
                var clashes = SampleClashes(out model);
                clashes.Clashes["t1"][1].Details.Item2 = model.RootList[0].Kids[0].Kids[1];
                var views = new FakeViews { FailShowFor = "Pipe" };
                var done = RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), A("result_ids", L("r1", "r2"), "dry_run", false));
                var result = (Dictionary<string, object>)done["result"];
                Equal(false, result["ok"], "partial");
                Equal(1, ((List<object>)result["failed"]).Count, "one");
                Equal("clear,restore camera", string.Join(",", views.Calls.Skip(views.Calls.Count - 2)), "restored");

                var broken = new FakeViews { SaveThrows = true, ClearThrows = true };
                var ex = Throws<RpcException>(() => RunView<IClashViewStore<Node>>(broken, ClashViews(clashes, model),
                    A("result_ids", L("r1"), "dry_run", false)));
                True(ex.Message.Contains("no insert") && ex.Message.Contains("colours stuck"), ex.Message);
                True(broken.Calls.Contains("restore camera"), "view restored although clearing failed");

                var stuck = new FakeViews { RestoreThrows = true };
                done = RunView<IClashViewStore<Node>>(stuck, ClashViews(clashes, model), A("result_ids", L("r1"), "dry_run", false));
                True(((string)((Dictionary<string, object>)done["result"])["restoreWarning"]).Contains("camera stuck"), "told");

                var blind = new FakeViews { CaptureThrows = true };
                Throws<RpcException>(() => RunView<IClashViewStore<Node>>(blind, ClashViews(clashes, model), A("result_ids", L("r1"), "dry_run", false)));
                Equal(0, blind.Calls.Count, "nothing moved without a way back");
            });

            Add("clash viewpoints: pairs, unique names, test name as folder, and bad requests", () =>
            {
                FakeModel model;
                var clashes = SampleClashes(out model);
                string door = ItemId.FromGuid(model.RootList[0].Kids[0].Kids[1].Guid);
                var pair = A("item1", door, "item2", "path:1/0");
                var views = new FakeViews();
                RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), A("pairs", L(pair, pair), "dry_run", false));
                True(views.Calls.Contains("save BIMRadar pairs/Door - Pipe") && views.Calls.Contains("save BIMRadar pairs/Door - Pipe (2)"),
                    string.Join(",", views.Calls));
                RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), A("pairs", L(pair), "test", "t1", "dry_run", false));
                True(views.Calls.Contains("save Walls vs Pipes/Door - Pipe"), "folder named after the test, given by id");
                True(Throws<RpcException>(() => RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model),
                    A("pairs", L(pair), "test", "t1", "dry_run", false))).Message.Contains("already exists"), "exists");

                foreach (var bad in new[]
                {
                    A(), A("result_ids", L("r1"), "pairs", L(pair)), A("result_ids", L("nope")), A("pairs", L()),
                    A("pairs", L(pair), "test", "nope"), A("result_ids", L("r1"), "folder", "x"),
                    A("pairs", L(A("item1", door, "item2", "path:9/9"))),
                    A("pairs", Enumerable.Range(0, 51).Select(i => (object)pair).ToList()),
                    A("result_ids", Enumerable.Range(0, 51).Select(i => (object)("r" + i)).ToList())
                })
                {
                    Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), bad)).Code,
                        Json.Serialize(bad));
                }
                clashes.Clashes["t1"][0].Details.Item2 = null;
                var preview = RunView<IClashViewStore<Node>>(views, ClashViews(clashes, model), A("result_ids", L("r1")));
                Equal(false, preview["canApply"], "missing item");
            });

            Add("viewpoints: nested unknown arguments are refused", () =>
            {
                Throws<RpcException>(() => ArgumentCheck.Check(ViewpointSchemas.Clash(), A("pairs", L(A("item1", "a", "item3", "b")))));
                Throws<RpcException>(() => ArgumentCheck.Check(ViewpointSchemas.Save(), A("nmae", "a")));
                Throws<RpcException>(() => ArgumentCheck.Check(SaveOps.RefreshSchema(), A("path", "a")));
                ArgumentCheck.Check(ViewpointSchemas.Clash(), A("pairs", L(A("item1", "a", "item2", "b")), "dry_run", true));
            });

            Add("save_file: default path, preview writes nothing, a new file is saved without a question", () =>
            {
                string dir = TempDir(), target = Path.Combine(dir, "exports");
                var store = new FakeSave();
                var confirm = new Answer();
                var preview = Saver(target, McpSettings.Closed(null, null), confirm).Save(store, A());
                Equal(Path.Combine(target, "Tower.nwd"), (string)preview["path"], "default");
                Equal(false, preview["applyEnabled"], "off");
                True(!Directory.Exists(target) && store.Saved.Count == 0 && confirm.Asked == 0, "nothing done");
                Equal(ErrorCodes.Disabled, Throws<RpcException>(() => Saver(target, McpSettings.Closed(null, null)).Save(store, A("dry_run", false))).Code, "refused");

                confirm.Yes = false;
                var done = Saver(target, null, confirm).Save(store, A("format", "nwf", "dry_run", false));
                Equal(0, confirm.Asked, "nothing to lose");
                Equal(Path.Combine(target, "Tower.nwf"), store.Saved.Single(), "nwf");
                Equal(11L, done["bytes"], "bytes");
            });

            Add("save_file: an existing file needs overwrite=true and the export switch; a save that did nothing is an error", () =>
            {
                string dir = TempDir(), path = NewFile(dir, "old.nwd");
                var store = new FakeSave();
                var writesOnly = new McpSettings(true, false, false, false, null, null);
                Throws<RpcException>(() => Saver(dir).Save(store, A("path", path, "dry_run", false)));
                True(Throws<RpcException>(() => Saver(dir, writesOnly).Save(store, A("path", path, "overwrite", true, "dry_run", false)))
                    .Message.Contains("Overwriting files is disabled"), "switch");
                Equal(false, Saver(dir, writesOnly).Save(store, A("path", path, "overwrite", true))["canApply"], "preview says so");
                Equal(0, store.Saved.Count, "nothing");
                var no = new Answer { Yes = false };
                Throws<RpcException>(() => Saver(dir, null, no).Save(store, A("path", path, "overwrite", true, "dry_run", false)));
                Equal("1 0", no.Asked + " " + store.Saved.Count, "replacing a file is asked about");
                Saver(dir).Save(store, A("path", path, "overwrite", true, "dry_run", false));
                Equal("new content", File.ReadAllText(path), "replaced");

                var lazy = new FakeSave { WritesNothing = true };
                True(Throws<RpcException>(() => Saver(dir).Save(lazy, A("path", path, "overwrite", true, "dry_run", false)))
                    .Message.Contains("not changed"), "unchanged");
                True(Throws<RpcException>(() => Saver(dir).Save(lazy, A("path", Path.Combine(dir, "no.nwd"), "dry_run", false)))
                    .Message.Contains("missing or empty"), "missing");
                Throws<RpcException>(() => Saver(dir).Save(new FakeSave { Refuses = true }, A("path", Path.Combine(dir, "r.nwd"), "dry_run", false)));
            });

            Add("save_file: bad paths and formats are refused", () =>
            {
                string dir = TempDir();
                foreach (var bad in new[]
                {
                    A("path", "relative.nwd"), A("path", Path.Combine(dir, "a.rvt")), A("path", Path.Combine(dir, "none", "a.nwd")),
                    A("path", Path.Combine(dir, "..", "a.nwd")), A("path", Path.Combine(dir, "a.nwd"), "format", "nwf"), A("format", "dwg")
                })
                {
                    Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => Saver(dir).Save(new FakeSave(), bad)).Code, Json.Serialize(bad));
                }
            });

            Add("refresh_files: preview by default, confirmation, models reported", () =>
            {
                var store = new FakeSave();
                var confirm = new Answer { Yes = false };
                Equal(true, Saver("x", null, confirm).Refresh(store, A())["dryRun"], "preview");
                Equal(0, store.Refreshes + confirm.Asked, "nothing");
                Throws<RpcException>(() => Saver("x", null, confirm).Refresh(store, A("dry_run", false)));
                Equal(1, confirm.Asked, "a refresh is asked about");
                Throws<RpcException>(() => Saver("x", McpSettings.Closed(null, null)).Refresh(store, A("dry_run", false)));
                Equal(0, store.Refreshes, "nothing");
                var done = Saver("x").Refresh(store, A("dry_run", false));
                Equal(2, done["modelCount"], "models");
                Throws<RpcException>(() => Saver("x").Refresh(new FakeSave { Refuses = true }, A("dry_run", false)));
            });
        }
    }
}
