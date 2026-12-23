using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class FakeClash
        {
            public ClashResultEntry Entry;
            public ClashDetails<Node> Details = new ClashDetails<Node>();
            public readonly List<ClashComment> Comments = new List<ClashComment>();
            public string Grid;
        }

        private sealed class FakeClashStore : IClashStore<Node>
        {
            public string Units { get; set; }
            public readonly List<ClashTestEntry> TestList = new List<ClashTestEntry>();
            public readonly Dictionary<string, List<FakeClash>> Clashes = new Dictionary<string, List<FakeClash>>();
            public readonly List<string> Calls = new List<string>();

            public FakeClash Add(ClashTestEntry test, string id, string status = "New", string group = null)
            {
                var c = new FakeClash
                {
                    Entry = new ClashResultEntry { Id = id, Name = "Clash " + id, Status = status, GroupName = group, GroupId = group == null ? null : "g-" + group }
                };
                c.Entry.Handle = c;
                Clashes[test.Id].Add(c);
                return c;
            }

            public ClashTestEntry Test(string id, string name)
            {
                var t = new ClashTestEntry { Id = id, Name = name, Status = "Complete" };
                TestList.Add(t);
                Clashes[id] = new List<FakeClash>();
                return t;
            }

            public IList<ClashTestEntry> Tests() { return TestList; }
            public IEnumerable<ClashResultEntry> Results(ClashTestEntry test) { return Clashes[test.Id].Select(c => c.Entry).ToList(); }
            private static FakeClash Of(ClashResultEntry r) { return (FakeClash)r.Handle; }
            public ClashDetails<Node> Details(ClashResultEntry r) { return Of(r).Details; }
            public IList<ClashComment> Comments(ClashResultEntry r) { return Of(r).Comments; }
            public string GridName(ClashResultEntry r) { return Of(r).Grid; }
            public void RunTest(ClashTestEntry test) { Calls.Add("run " + test.Id); }
            public void SetStatus(ClashResultEntry r, string status) { r.Status = status; Calls.Add("status " + r.Id); }
            public void Assign(ClashResultEntry r, string who) { Of(r).Details.AssignedTo = who; Calls.Add("assign " + r.Id); }
            public void AddComment(ClashResultEntry r, string body) { Of(r).Comments.Add(new ClashComment { Author = "me", Body = body }); }
            public void MoveIntoGroup(ClashTestEntry test, string groupName, IList<ClashResultEntry> results)
            {
                foreach (ClashResultEntry r in results) { r.GroupName = groupName; }
                Calls.Add("group " + groupName + ":" + results.Count);
            }
        }

        private sealed class FakeUndo : IUndoScope
        {
            public int Groups;
            public void BeginGroup(string name) { Groups++; }
            public void BeginStep(string name) { }
            public void CommitStep() { }
            public void RollbackStep() { }
            public void Assimilate() { }
            public void RollbackGroup() { }
            public IList<FailureNote> Warnings { get { return new List<FailureNote>(); } }
            public IList<FailureNote> Errors { get { return new List<FailureNote>(); } }
        }

        private sealed class NoAudit : IAuditSink { public string Write(AuditEntry entry) { return null; } }
        private sealed class Answer : IConfirm
        {
            public bool Yes = true;
            public int Asked;
            public bool Confirm(string title, string message) { Asked++; return Yes; }
        }

        private static FakeClashStore SampleClashes(out FakeModel model)
        {
            model = SampleModel();
            Node wall = model.RootList[0].Kids[0].Kids[0];
            wall.Rows.Add(new PropertyRow("Element", "Level", "Level 1"));
            Node pipe = model.RootList[1].Kids[0];
            var store = new FakeClashStore { Units = "Feet" };
            ClashTestEntry a = store.Test("t1", "Walls vs Pipes");
            store.Test("t2", "Other");
            FakeClash c1 = store.Add(a, "r1");
            c1.Details = new ClashDetails<Node> { Distance = -0.5, Center = new[] { 1.0, 2.0, 0.0 }, Item1 = wall.Kids[0], Item2 = pipe, AssignedTo = "" };
            c1.Grid = "A-1";
            FakeClash c2 = store.Add(a, "r2", "Active");
            c2.Details.Item1 = pipe;
            c2.Grid = "A-1";
            store.Add(a, "r3", "Resolved", "Old");
            return store;
        }

        private static Dictionary<string, object> RunClashOp(FakeClashStore store, IWriteOp<IClashStore<Node>> op,
            Dictionary<string, object> args, FakeUndo undo = null, Answer confirm = null)
        {
            var runner = new WriteRunner<IClashStore<Node>>(() => McpSettings.AllOn(null), new NoAudit(), confirm ?? new Answer(), () => "t", "Navisworks");
            var steps = new List<WriteStep<IClashStore<Node>>>
            {
                new WriteStep<IClashStore<Node>> { Op = op, Arguments = WriteRunner<IClashStore<Node>>.WithoutDryRun(args) }
            };
            return ClashWriteOp<Node>.Tidy(runner.Execute(store, undo ?? new FakeUndo(), "model", op.Name, args, op.ActionTitle, steps));
        }

        private static Dictionary<string, object> CA(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) { d[(string)pairs[i]] = pairs[i + 1]; }
            return d;
        }

        private static List<object> L(params object[] items) { return items.ToList(); }

        private static List<Dictionary<string, object>> Dicts(Dictionary<string, object> d, string key)
        {
            return ((List<object>)d[key]).Cast<Dictionary<string, object>>().ToList();
        }

        private static void RegisterNavisworksClash()
        {
            Add("clash: status spelling and unit factors", () =>
            {
                Equal("Resolved", ClashStatus.Parse(" resolved "), "canonical");
                Throws<RpcException>(() => ClashStatus.Parse("Closed"));
                Equal(304.8, LengthUnits.ToMillimetres("Feet").Value, "feet");
                Equal(1000.0, LengthUnits.ToMillimetres("Meters").Value, "metres");
                True(LengthUnits.ToMillimetres("Parsecs") == null, "unknown unit");
                Throws<RpcException>(() => LengthUnits.RequireMillimetres(""));
            });

            Add("clash: list tests counts results by status", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                var tests = Dicts(ClashQueries<Node>.ListTests(store, CA()), "tests");
                Equal(3, tests[0]["resultCount"], "count");
                var by = (Dictionary<string, object>)tests[0]["resultsByStatus"];
                Equal(1, by["New"], "new");
                Equal(0, by["Approved"], "approved");
                Equal(0, tests[1]["resultCount"], "empty test");
            });

            Add("clash: results are converted to mm, carry Revit ids from the ancestor, filter and page", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                var page = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "walls vs pipes", "limit", 1L), ScanBudget.Default());
                Equal(3, page["total"], "total");
                Equal(1, page["nextOffset"], "next");
                var r = Dicts(page, "results")[0];
                Equal(-152.4, r["distanceMm"], "distance");
                Equal(609.6, ((Dictionary<string, object>)r["centerMm"])["y"], "centre");
                var revit = (Dictionary<string, object>)((Dictionary<string, object>)r["item1"])["revit"];
                Equal(316065L, revit["elementId"], "element id");
                Equal(WallUniqueId, revit["uniqueId"], "unique id");
                True(revit.ContainsKey("foundOnAncestorId"), "ancestor");

                var filtered = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "status", L("active", "resolved")), ScanBudget.Default());
                Equal(2, filtered["total"], "status filter");
                Equal(1, ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group", "old"), ScanBudget.Default())["total"], "group");
                Equal(2, ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group", ""), ScanBudget.Default())["total"], "ungrouped");
                Throws<RpcException>(() => ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "nope"), ScanBudget.Default()));

                string id = (string)Dicts(page, "results")[0]["id"];
                var only = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "result_ids", L(id, "nope")), ScanBudget.Default());
                Equal(1, only["total"], "result_ids filter");
                Equal(id, Dicts(only, "results")[0]["id"], "the asked result");
            });

            Add("clash: a slow page is cut short and says where to continue", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                var page = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1"), new ScanBudget(1, 1000, () => 0));
                Equal(1, page["returned"], "returned");
                Equal(1, page["nextOffset"], "next");
                Equal(true, page["truncated"], "truncated");
            });

            Add("clash: ambiguous test names are refused", () =>
            {
                var store = new FakeClashStore();
                store.Test("a", "Same");
                store.Test("b", "same");
                True(Throws<RpcException>(() => ClashArgs.FindTest(store.Tests(), "Same")).Message.Contains("a, b"), "ids listed");
                Equal("b", ClashArgs.FindTest(store.Tests(), "b").Id, "by id");
            });

            Add("clash: set status previews, applies once, skips unchanged and fails as a whole on a bad id", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                var args = CA("result_ids", L("r1", "r2", "r1"), "status", "active");
                var preview = RunClashOp(store, new SetClashStatusOp<Node>(), args);
                Equal(true, preview["dryRun"], "dry run by default");
                Equal(1, preview["willChange"], "r2 is already Active");
                Equal("r1", Dicts(preview, "items")[0]["id"], "id");
                True(!Dicts(preview, "items")[0].ContainsKey("elementId"), "no element id");
                Equal(0, store.Calls.Count, "nothing done");

                var undo = new FakeUndo();
                args["dry_run"] = false;
                RunClashOp(store, new SetClashStatusOp<Node>(), args, undo);
                Equal("status r1", string.Join(";", store.Calls), "one change");
                Equal(1, undo.Groups, "one undo group");

                Throws<RpcException>(() => RunClashOp(store, new SetClashStatusOp<Node>(), CA("result_ids", L("r1", "zz"), "status", "New", "dry_run", false)));
                Throws<RpcException>(() => RunClashOp(store, new SetClashStatusOp<Node>(), CA("result_ids", Enumerable.Range(0, 501).Select(i => (object)("x" + i)).ToList(), "status", "New")));
            });

            Add("clash: assign and comment", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                RunClashOp(store, new AssignClashOp<Node>(), CA("result_ids", L("r1"), "assigned_to", "MEP", "dry_run", false));
                Equal("MEP", store.Details(store.Results(store.TestList[0]).First()).AssignedTo, "assigned");
                RunClashOp(store, new CommentClashOp<Node>(), CA("result_ids", L("r1", "r2"), "comment", "check", "dry_run", false));
                Equal(1, store.Clashes["t1"][1].Comments.Count, "comment added");
                Throws<RpcException>(() => RunClashOp(store, new CommentClashOp<Node>(), CA("result_ids", L("r1"), "comment", "  ")));
            });

            Add("clash: run test previews with the undo warning and needs the user's confirmation", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                var preview = RunClashOp(store, new RunClashTestOp<Node>(), CA("all", true));
                Equal(2, preview["count"], "both tests");
                True(((List<object>)preview["warnings"]).Cast<string>().Any(w => w.Contains("NOT be possible to undo")), "warned");

                var no = new Answer { Yes = false };
                Throws<RpcException>(() => RunClashOp(store, new RunClashTestOp<Node>(), CA("test", "t1", "dry_run", false), null, no));
                Equal(1, no.Asked, "asked");
                Equal(0, store.Calls.Count, "not run");

                var done = RunClashTestOp<Node>.Tidied(RunClashOp(store, new RunClashTestOp<Node>(), CA("test", "t1", "dry_run", false)));
                Equal("run t1", store.Calls.Single(), "ran");
                True(!((string)done["note"]).Contains("Ctrl+Z"), "no clean-undo promise");
                Throws<RpcException>(() => RunClashOp(store, new RunClashTestOp<Node>(), CA()));
                Throws<RpcException>(() => RunClashOp(store, new RunClashTestOp<Node>(), CA("test", "t1", "all", true)));
            });

            Add("clash: grouping by list, level, grid and property", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                Func<GroupClashesOp<Node>> op = () => new GroupClashesOp<Node>(m, ScanBudget.Default());

                var level = RunClashOp(store, op(), CA("test", "t1", "by", "level"));
                Equal(1, level["willChange"], "only the ungrouped result with a level (r1 via its ancestor)");
                Equal("Level 1", Dicts(level, "items")[0]["after"], "group name");
                True(((List<object>)level["warnings"]).Cast<string>().Any(w => w.StartsWith("1 ungrouped")), "r2 has no level");

                RunClashOp(store, op(), CA("test", "t1", "by", "grid", "dry_run", false));
                Equal("group A-1:2", store.Calls.Single(), "one group, r3 left alone");
                Equal("Old", store.Clashes["t1"][2].Entry.GroupName, "existing group kept");

                store.Calls.Clear();
                RunClashOp(store, op(), CA("test", "t1", "by", "list", "result_ids", L("r3", "r1"), "group_name", "A-1", "dry_run", false));
                Equal("group A-1:1", store.Calls.Single(), "r1 already there, r3 moves");

                store.Clashes["t1"][0].Entry.GroupName = null;
                var property = RunClashOp(store, op(), CA("test", "t1", "by", "item1_property", "category", "Element", "property", "Category"));
                Equal("Walls", Dicts(property, "items")[0]["after"], "property value");
                Throws<RpcException>(() => RunClashOp(store, op(), CA("test", "t1", "by", "colour")));
            });

            Add("clash report: markup is escaped and control characters dropped, in HTML and XML", () =>
            {
                var report = new Report { Title = "<a & \"b\">", Created = "now" };
                report.Rows.Add(new ReportRow { Test = "<script>x</script>", Name = "n\u0001m \ud83d\ude00 \ud800" });
                string html = ClashReport.Html(report);
                True(!html.Contains("<script>"), "html escaped");
                var doc = new System.Xml.XmlDocument();
                doc.LoadXml(ClashReport.Xml(report));
                Equal("<a & \"b\">", doc.DocumentElement.GetAttribute("title"), "title");
                Equal("nm \ud83d\ude00 ", doc.DocumentElement.FirstChild["name"].InnerText, "cleaned");
            });

            Add("clash export: preview writes nothing; never overwrites without flag and setting", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                string dir = TempDir();
                try
                {
                    var off = McpSettings.Closed(null, null);
                    Func<Dictionary<string, object>, McpSettings, Dictionary<string, object>> run = (args, s) =>
                        ClashExport<Node>.Run(store, m, new PathCache(), args, ScanBudget.Default(), s, dir, new DateTime(2026, 1, 2, 3, 4, 5), "doc");

                    var preview = run(CA("file_name", "r"), off);
                    Equal(3, preview["matching"], "matching");
                    True(!File.Exists(Path.Combine(dir, "r.html")), "nothing written");

                    Equal(3, run(CA("file_name", "r.html", "dry_run", false), off)["written"], "written");
                    string first = File.ReadAllText(Path.Combine(dir, "r.html"));
                    True(first.Contains("316065") && first.Contains("-152.4"), "content");

                    Throws<RpcException>(() => run(CA("file_name", "r", "dry_run", false), off));
                    Throws<RpcException>(() => run(CA("file_name", "r", "dry_run", false, "overwrite", true), off));
                    Throws<RpcException>(() => run(CA("file_name", "r", "dry_run", false), McpSettings.AllOn(null)));
                    Equal(first, File.ReadAllText(Path.Combine(dir, "r.html")), "untouched");
                    run(CA("file_name", "r", "dry_run", false, "overwrite", true, "status", "New"), McpSettings.AllOn(null));
                    True(first != File.ReadAllText(Path.Combine(dir, "r.html")), "replaced");

                    var xml = run(CA("format", "xml", "file_name", "../..\\x", "dry_run", false), off);
                    Equal(dir, Path.GetDirectoryName((string)xml["path"]), "stays in the folder");
                    Equal(2, Directory.GetFiles(dir).Length, "two files, no temp left");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("rpc: a backend's tool list note is passed on", () =>
            {
                var session = new RpcSession(new NotedBackend(), "tok");
                bool close;
                session.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"tok\"}}", out close);
                string reply = session.HandleLine("{\"id\":2,\"method\":\"tools/list\",\"params\":{}}", out close);
                True(reply.Contains("\"note\":\"only Manage\""), reply);
            });
        }

        private sealed class NotedBackend : IToolBackend, IToolListNote
        {
            public string ToolListNote { get { return "only Manage"; } }
            public IList<object> ListTools() { return new List<object>(); }
            public object CallTool(string name, Dictionary<string, object> arguments) { return null; }
            public Dictionary<string, object> ServerInfo() { return new Dictionary<string, object>(); }
        }
    }
}
