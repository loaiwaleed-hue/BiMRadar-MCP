using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static ClashTestEntry Entry(string id, string name, string status = "Complete")
        {
            return new ClashTestEntry { Id = id, Name = name, Status = status, LastRun = status == "New" ? (DateTime?)null : DateTime.UtcNow };
        }

        private static TestInfo Figures(int total, int open, params string[] clashes)
        {
            var t = new TestInfo { Total = total, Open = open };
            t.ClashNames.AddRange(clashes);
            return t;
        }

        /// <summary>0 nothing, 1 closed only, 2 two open, 3 never run, 4 five open.</summary>
        private static void ListCase(out List<ClashTestEntry> tests, out Dictionary<string, TestInfo> info)
        {
            tests = new List<ClashTestEntry> { Entry("a", "A empty"), Entry("b", "B closed"), Entry("c", "C two"), Entry("d", "D new", "New"), Entry("e", "E five") };
            info = new Dictionary<string, TestInfo>
            {
                { "a", Figures(0, 0) }, { "b", Figures(3, 0, "Clash7") }, { "c", Figures(2, 2, "Clash1", "Clash2") }, { "d", Figures(0, 0) }, { "e", Figures(9, 5) }
            };
        }

        private static string Listed(List<ClashTestEntry> tests, Dictionary<string, TestInfo> info, bool empty, string selected, string search = "")
        {
            return string.Join("", TestList.Order(tests, info, empty, selected, new PanelSearch(search)).Select(i => tests[i].Id));
        }

        private static ClashRunAll Runner(IList<ClashTestEntry> queue, List<string> ran, string failing = null)
        {
            return new ClashRunAll(queue, t =>
            {
                if (t.Id == failing) { throw new InvalidOperationException("no"); }
                ran.Add(t.Id);
            });
        }

        private static void RegisterNavisworksRunAll()
        {
            Add("test list: open clashes first (most first), then only closed, the rest behind the switch, the selected one always", () =>
            {
                List<ClashTestEntry> tests;
                Dictionary<string, TestInfo> info;
                ListCase(out tests, out info);
                Equal("ecb", Listed(tests, info, false, null), "switch off");
                Equal("ecbad", Listed(tests, info, true, null), "switch on");
                Equal("ecbd", Listed(tests, info, false, "d"), "selected stays");
                Equal("abcde", Listed(tests, null, false, null), "not counted: as in the file");
                Equal("e", TestList.FirstOpen(tests, info), "first with open");
                True(TestList.AnyWithoutClashes(tests, info), "switch needed");
                Equal("2 tests have open clashes, 2 have none, 1 not run yet", TestList.Line(tests, info), "line");
            });

            Add("test search: test and clash names, a number is an element id, names only while nothing is read", () =>
            {
                List<ClashTestEntry> tests;
                Dictionary<string, TestInfo> info;
                ListCase(out tests, out info);
                info["a"].ElementIds.Add(316065);
                Equal("e", Listed(tests, info, false, null, " FIVE "), "name");
                Equal("c", Listed(tests, info, false, null, "clash2"), "clash name");
                Equal("d", Listed(tests, info, false, null, "new"), "a match shows although the switch hides it");
                Equal("a", Listed(tests, info, false, null, "316065"), "exact id");
                Equal("", Listed(tests, info, false, null, "31606"), "not a part of an id");
                Equal("ca", Listed(tests, info, false, "a", "clash2"), "selected is never hidden");
                Equal("c", Listed(tests, null, false, null, "two"), "before reading");
                Equal("", Listed(tests, null, false, null, "clash2"), "clash names not read");
            });

            Add("test search: cards by element name, element id and clash name; a test named so keeps all its cards", () =>
            {
                PanelSide<Node> duct = PSide("d1", "Rectangular Duct", "Ducts", "Supply Air 6", "Level 2", 11);
                PanelSide<Node> beam = PSide("b1", "IPE 300", "Structural Framing", null, "Level 2", 21);
                PanelSide<Node> wall = PSide("w1", "Basic Wall", "Walls", null, "Level 1", 31);
                PanelClash<Node> one = PClash("r1", duct, beam, 1), two = PClash("r2", wall, beam, 1);
                one.Name = "Clash1";
                two.Name = "Clash2";
                var all = PanelGrouping.Build(new[] { one, two });
                Func<string, int> found = text => new PanelSearch(text).Cards<Node>(all, "Ducts VS Steel").Count;
                Equal(2, found(""), "empty");
                Equal(1, found("basic wall"), "element name");
                Equal(1, found("supply"), "system");
                Equal(1, found("Clash2"), "clash name");
                Equal(1, found("31"), "element id");
                Equal(2, found("21"), "shared element");
                Equal(0, found("3"), "ids are exact");
                Equal(2, found("steel"), "only the test name matches");
                Equal(0, found("nothing"), "none");
            });

            Add("test scan: counts and clash names in slices, element ids only when asked, a failing test does not stop it", () =>
            {
                var store = new FakeClashStore { Units = "Meters" };
                var model = SampleModel();
                ClashTestEntry first = store.Test("a", "A"), broken = store.Test("x", "X"), last = store.Test("b", "B");
                FakeClash c = store.Add(first, "r1");
                c.Details.Item1 = model.RootList[0].Kids[0].Kids[0];
                store.Add(first, "r2", "Approved").Details.Item1 = c.Details.Item1;
                store.Clashes.Remove("x");
                var scan = new TestScan<Node>(store, store.TestList, model);
                int slices = 0;
                while (!scan.Finished) { scan.Read(() => false); slices++; }
                True(slices > 3, "in pieces");
                TestInfo a = scan.Tests["a"];
                Equal("2 1", a.Total + " " + a.Open, "counts");
                Equal("Clash r1,Clash r2", string.Join(",", a.ClashNames), "names");
                Equal("316065", string.Join(",", a.ElementIds), "id of the element above the item");
                True(scan.Tests["x"].Failed && scan.Tests["b"].Total == 0, "the others are read");
                var quick = new TestScan<Node>(store, store.TestList, null);
                quick.Read(() => true);
                Equal(0, quick.Tests["a"].ElementIds.Count, "no ids unless asked");
            });

            Add("run all: the queue, one test per step, progress, failures named and the rest go on", () =>
            {
                var tests = new List<ClashTestEntry> { Entry("a", "A"), Entry("b", "B", "New"), Entry("c", "C", "Old") };
                Equal("abc", string.Join("", ClashRunAll.Queue(tests, false).Select(t => t.Id)), "all");
                Equal("bc", string.Join("", ClashRunAll.Queue(tests, true).Select(t => t.Id)), "new and changed");
                Equal("3 tests, 2 new or changed.", ClashRunAll.Question(tests), "question");
                var ran = new List<string>();
                ClashRunAll run = Runner(tests, ran, "b");
                Equal("Running 1 of 3: A", run.Progress, "before");
                True(run.Step() == null, "ran");
                Equal("Running 2 of 3: B", run.Progress, "second");
                True(run.Step() != null, "the problem is handed back");
                run.Step();
                True(run.Finished && !run.Stopped, "done");
                Equal("ac", string.Join("", ran), "ran");
                Equal("Ran 2 of 3 tests. 1 could not be run.", run.Summary, "summary");
                AuditEntry entry = run.Audit("doc", "u", true);
                Equal("run_clash_test applied Ran 2 of 3 tests. 1 could not be run. Failed: B", entry.Tool + " " + entry.Status + " " + entry.Summary, "one entry");
                var many = Runner(Enumerable.Range(0, 7).Select(i => Entry("f", "T" + i)).ToList(), ran, "f");
                while (!many.Finished) { many.Step(); }
                Equal("T0\nT1\nT2\nT3\nT4\nand 2 more", many.FailedList, "a short list");
                Equal("nothing_to_change", many.Audit("doc", "u", false).Status, "nothing ran");
            });

            Add("run all: stop ends after the present test; running is refused when changes are off", () =>
            {
                var ran = new List<string>();
                ClashRunAll run = Runner(new List<ClashTestEntry> { Entry("a", "A"), Entry("b", "B") }, ran);
                run.Step();
                run.Stop();
                True(run.Finished && run.Stopped && run.Next == null, "stopped");
                run.Step();
                Equal("a", string.Join("", ran), "nothing more");
                Equal("Ran 1 of 2 tests, stopped.", run.Summary, "summary");
                True(ClashRunAll.Denied(McpSettings.AllOn(null)) == null, "allowed");
                True(ClashRunAll.Denied(McpSettings.Closed("off", null)) != null, "off");
            });

            Add("run all: each test is one undo step, closed also when it fails", () =>
            {
                var host = new FakeTransactions();
                ClashRunAll.InOneStep(new TransactionUndoScope(host), () => { host.Changed = true; });
                ClashRunAll.InOneStep(new TransactionUndoScope(host), () => { host.Changed = true; });
                Equal(2, host.Undo.Count, "one step each");
                Throws<InvalidOperationException>(() => ClashRunAll.InOneStep(new TransactionUndoScope(host), () => { host.Changed = true; throw new InvalidOperationException("half"); }));
                Equal(2, host.Undo.Count, "what a failed run changed is taken back");
                Equal("Exception", Throws<Exception>(() => ClashRunAll.InOneStep(new TransactionUndoScope(host), () => { throw new Exception("nothing"); })).GetType().Name, "the run's own problem, not the undo's");
                True(host.Undo.Peek().StartsWith("BIMRadar: Run all clash tests"), "named");
            });

            Add("matrix tolerance: set by hand is kept; a type change takes the normal value; only new clearance tests ask", () =>
                Revision(x =>
                {
                    x.Run();
                    // Test 1 is clearance without a distance, test 2 hard without one; both changed by hand.
                    x.Store.Tests[1].Settings.Tolerance = 0.075;
                    x.Store.Tests[2].Settings.Tolerance = 0.003;
                    x.Forget();
                    x.Request.HardMm = null;
                    x.Request.ClearanceMm = null;
                    Equal("0 0 0 4 0", x.Numbers(x.Plan()), "nothing differs and nothing is asked");
                    x.Matrix.Tests[1].Mm = 60;
                    x.Run();
                    Equal(0.06, x.Store.Tests[1].Settings.Tolerance, "the matrix wins");
                    x.Matrix.Tests[2].Type = MatrixTestType.Clearance;
                    var op = new MatrixTestsOp<Node>(x.Request, x.Sets, x.Rules);
                    True(op.MissingIn(x.Store).StartsWith("Some clearance tests have no distance"), "a type change needs the normal value");
                    x.Request.ClearanceMm = 40;
                    Plan plan = x.Plan();
                    Equal("0 1 0 3 0", x.Numbers(plan), "one change");
                    True(MatrixTestsOp<Node>.Changes(plan).Summary.Contains("type 1"), "shown as a type change");
                    x.Run();
                    Equal("Clearance 0.04", x.Store.Tests[2].Settings.Type + " " + x.Store.Tests[2].Settings.Tolerance.ToString(System.Globalization.CultureInfo.InvariantCulture), "normal value");
                }));

            Add("matrix tolerance: the confirmation says who gets the normal value and who keeps theirs", () =>
                Revision(x =>
                {
                    x.Request.ClearanceMm = null;
                    True(MatrixTestsOp<Node>.Missing(x.Request) != null, "a new clearance test asks");
                    x.Request.ClearanceMm = 10;
                    True(MatrixTestsOp<Node>.Effect(x.Plan()).Contains("3 tests have no distance in the matrix: new ones get 10 mm."), "new");
                    x.Run();
                    x.Matrix.Tests[0].Mm = 30;
                    True(MatrixTestsOp<Node>.Effect(x.Plan()).Contains("3 tests have no distance in the matrix: existing ones keep theirs."), "kept");
                    foreach (MatrixTest t in x.Matrix.Tests) { t.Mm = 30; }
                    True(!MatrixTestsOp<Node>.Effect(x.Plan()).Contains("no distance"), "not relevant");
                }));
        }
    }
}
