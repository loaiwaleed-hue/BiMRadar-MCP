using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        /// <summary>A scripted Navisworks with four tests; a run turns one new clash into a solved one.</summary>
        private sealed class RunNavis
        {
            public readonly List<string> Ran = new List<string>();
            public readonly List<string> Status = new List<string> { "New", "Ok", "Old", "Ok" };
            public bool ApplyEnabled = true;
            public int PageSize = 3, Slept, BusyPolls;
            public Func<string, RpcException> OnRun = id => null;

            public object Handle(string tool, Dictionary<string, object> args)
            {
                if (tool == "get_document_info")
                {
                    if (BusyPolls > 0) { BusyPolls--; throw new RpcException(ErrorCodes.Busy, "busy"); }
                    return D("path", "C:\\j\\all.nwf", "title", "all.nwf");
                }
                if (tool == "list_clash_tests")
                {
                    int from = Convert.ToInt32(args["offset"]);
                    var page = D("tests", Enumerable.Range(from, Math.Min(PageSize, Status.Count - from)).Select(i => (object)D("id", "t" + i, "name", "Test " + i,
                        "status", Status[i], "resultsByStatus", Ran.Contains("t" + i) ? D("Active", 2L, "Resolved", 1L) : D("New", 1L, "Active", 2L))).ToList());
                    if (from + PageSize < Status.Count) { page["nextOffset"] = (long)(from + PageSize); }
                    return page;
                }
                if ((bool)args["dry_run"]) { return D("applyEnabled", ApplyEnabled); }
                var id = (string)args["test"];
                RpcException problem = OnRun(id);
                if (problem == null || problem.Code == ErrorCodes.Timeout) { Ran.Add(id); }
                if (problem != null) { throw problem; }
                return D("applied", true);
            }

            public string Run(ClashRunChoice choice, Func<bool> stop = null, List<string> said = null)
            {
                var h = new Harness();
                FakeRevit session = h.AddNavisworks(7, "all.nwf");
                session.ToolNames = new List<string> { "get_document_info", "list_clash_tests", "run_clash_test" };
                session.Handler = Handle;
                string why;
                HostClient client = new AnswerSender(h.Navisworks, () => true).Find(null, out why);
                return new ClashRunner(client, ms => Slept += ms).Run(choice, (text, done, total) => { if (said != null) { said.Add(done + "/" + total + " " + text); } }, stop ?? (() => false));
            }
        }

        private static void RegisterClashRunner()
        {
            Add("run clashes: one test, the changed ones or all, each once, with what came out", () =>
            {
                var n = new RunNavis();
                Equal("Ran 1 of 1 test. 2 open clashes, 0 new, 1 solved since the last run.", n.Run(new ClashRunChoice { TestId = "T1" }), "one");
                Equal("t1", string.Join(",", n.Ran), "only that one");
                n = new RunNavis();
                var said = new List<string>();
                n.Run(new ClashRunChoice { OnlyChanged = true }, null, said);
                Equal("t0,t2", string.Join(",", n.Ran), "new and old");
                Equal("0/2 Running 1 of 2: Test 0|1/2 Running 2 of 2: Test 2", string.Join("|", said.Take(2)), "progress");
                n = new RunNavis();
                n.Run(new ClashRunChoice());
                Equal("t0,t1,t2,t3", string.Join(",", n.Ran), "all, over two pages");
            });

            Add("run clashes: nothing to run and changes switched off are said, and nothing is run", () =>
            {
                var n = new RunNavis { ApplyEnabled = false };
                True(n.Run(new ClashRunChoice()).Contains(Switches.Writes), "switch");
                n.Status[0] = n.Status[2] = "Ok";
                Equal("No test is new or changed. Nothing was run.", n.Run(new ClashRunChoice { OnlyChanged = true }), "none");
                True(n.Run(new ClashRunChoice { TestId = "gone" }).Contains("no longer"), "gone");
                n.Status.Clear();
                True(n.Run(new ClashRunChoice()).StartsWith("Navisworks has no clash tests", StringComparison.Ordinal), "no tests");
                Equal(0, n.Ran.Count, "nothing ran");
            });

            Add("run clashes: Stop ends between two tests; a test that fails does not end the run", () =>
            {
                var n = new RunNavis();
                string text = n.Run(new ClashRunChoice(), () => n.Ran.Count == 2);
                True(text.StartsWith("Ran 2 of 4 tests. Stopped. 4 open clashes", StringComparison.Ordinal), text);
                n = new RunNavis { OnRun = id => id == "t1" ? new RpcException(ErrorCodes.ToolFailed, "no items") : null };
                text = n.Run(new ClashRunChoice());
                True(text.StartsWith("Ran 3 of 4 tests.", StringComparison.Ordinal) && text.Contains("Test 1: no items"), text);
            });

            Add("run clashes: a test longer than the request is waited for and never sent again", () =>
            {
                var n = new RunNavis { BusyPolls = 0 };
                n.OnRun = id =>
                {
                    if (id != "t1") { return null; }
                    n.BusyPolls = 5;
                    return new RpcException(ErrorCodes.Timeout, "slow");
                };
                string text = n.Run(new ClashRunChoice());
                Equal("t0,t1,t2,t3", string.Join(",", n.Ran), "each once");
                True(text.StartsWith("Ran 4 of 4 tests.", StringComparison.Ordinal) && n.Slept == 18000, text + n.Slept);
            });

            Add("run clashes: a dialog in the way is waited for, then the rest is left", () =>
            {
                int tries = 0;
                var n = new RunNavis { OnRun = id => tries++ == 0 ? new RpcException(ErrorCodes.Busy, "busy") : null, BusyPolls = 0 };
                n.Run(new ClashRunChoice { TestId = "t0" });
                Equal("t0", string.Join(",", n.Ran), "run after the dialog");
                n = new RunNavis { OnRun = id => new RpcException(ErrorCodes.Busy, "busy") };
                string text = n.Run(new ClashRunChoice());
                True(text.StartsWith("Ran 0 of 4 tests. Navisworks is busy", StringComparison.Ordinal) && n.Ran.Count == 0, text);
            });

            Add("run clashes: the window is found by its file; without a file only a single window will do", () =>
            {
                var h = new Harness();
                string why;
                var finder = new AnswerSender(h.Navisworks, () => false);
                True(finder.Find(null, out why) == null && why == "Navisworks is not open.", why);
                var empty = new Harness();
                empty.AddNavisworks(5, "").Handler = (tool, args) => { throw new RpcException(ErrorCodes.NoDocument, "No model is open."); };
                finder = new AnswerSender(empty.Navisworks, () => true);
                True(finder.Find(null, out why) == null && why == "No model is open in Navisworks.", why);
                Equal(5, finder.Find(null, out why, true).Attached.Pid, "an empty window can get the model");
                True(finder.Find("C:\\j\\all.nwf", out why, true) == null && why.Contains("'all.nwf'"), why);
                finder = new AnswerSender(h.Navisworks, () => false);
                foreach (int pid in new[] { 7, 9 })
                {
                    int p = pid;
                    h.AddNavisworks(p, "all.nwf").Handler = (tool, args) => D("path", p == 7 ? "C:\\j\\all.nwf" : "C:\\k\\all.nwf", "title", "all.nwf");
                }
                True(finder.Find(null, out why) == null && why.StartsWith("Several", StringComparison.Ordinal), why);
                Equal(9, finder.Find("C:\\k\\all.nwf", out why).Attached.Pid, "by file");
            });
        }
    }
}
