using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Which tests 'Run clashes' in Revit runs.</summary>
    internal sealed class ClashRunChoice
    {
        /// <summary>One test; null for several.</summary>
        internal string TestId;
        /// <summary>Of several: only those never run, or changed since they were run.</summary>
        internal bool OnlyChanged;
    }

    /// <summary>
    /// Runs clash tests in an attached Navisworks over the local pipe, one call per test, so that Navisworks stays
    /// usable and Stop works between two tests. Blocking; runs off Revit's main thread. No test is sent twice unless
    /// it surely did not start.
    /// </summary>
    internal sealed class ClashRunner
    {
        private const string ListTool = "list_clash_tests", RunTool = "run_clash_test";
        private const int PollMs = 3000;
        internal const int LongestTestMinutes = 60, BusyMinutes = 2;

        private sealed class Test
        {
            internal string Id, Name, Status;
            internal int Open, New, Resolved;
        }

        private readonly HostClient _navisworks;
        private readonly Action<int> _sleep;

        /// <param name="navisworks">Attached to the window with the right document.</param>
        /// <param name="sleep">Waits the given milliseconds; injectable for tests.</param>
        internal ClashRunner(HostClient navisworks, Action<int> sleep)
        {
            _navisworks = navisworks;
            _sleep = sleep;
        }

        /// <param name="progress">What to show, tests done, tests in total.</param>
        /// <param name="stop">True once the user pressed Stop: no further test is started.</param>
        /// <returns>What to tell the user.</returns>
        internal string Run(ClashRunChoice choice, Action<string, int, int> progress, Func<bool> stop)
        {
            if (!_navisworks.HasTool(ListTool) || !_navisworks.HasTool(RunTool))
            {
                return "BIMRadar in this Navisworks cannot run clash tests (Navisworks Manage is needed).";
            }
            var ran = new List<Test>();
            var failed = new List<string>();
            List<Test> before, queue;
            string ended = null;
            try
            {
                before = List();
                queue = before.Where(t => choice.TestId != null ? string.Equals(t.Id, choice.TestId, StringComparison.OrdinalIgnoreCase)
                    : !choice.OnlyChanged || Same(t.Status, "New") || Same(t.Status, "Old")).ToList();
                if (before.Count == 0) { return "Navisworks has no clash tests yet, so nothing was run. Create them there with Clashes > Matrix, then run again."; }
                if (queue.Count == 0)
                {
                    return choice.TestId != null ? "This test is no longer in Navisworks. Nothing was run." : "No test is new or changed. Nothing was run.";
                }
                object enabled;
                if (Call(RunTool, Arguments(queue[0], true)).TryGetValue("applyEnabled", out enabled) && false.Equals(enabled))
                {
                    return "Navisworks does not allow changes. Turn on '" + Switches.Writes + "' in BIMRadar > MCP Settings there and try again. Nothing was run.";
                }
            }
            catch (ServerToolException ex) { return "Nothing was run: " + Plain(ex); }

            for (int i = 0; i < queue.Count && ended == null; i++)
            {
                if (stop()) { ended = "Stopped."; break; }
                Test test = queue[i];
                string line = "Running " + Number(i + 1) + " of " + Number(queue.Count) + ": " + test.Name;
                progress(line, i, queue.Count);
                try
                {
                    if (RunOne(test, line, i, queue.Count, progress)) { ran.Add(test); }
                    else { ended = "Navisworks is still busy with '" + test.Name + "'. Look there; the tests after it were not started."; }
                }
                catch (ServerToolException ex)
                {
                    if (ex.OutcomeUnknown) { ended = "The connection to Navisworks was lost during '" + test.Name + "'. Look there; the tests after it were not started."; }
                    else if (ex.Kind == CallFailure.Busy) { ended = "Navisworks is busy or a dialog is open there. Close it and run the rest again."; }
                    else if (ex.Kind != CallFailure.Other) { ended = Plain(ex); }
                    else { failed.Add(test.Name + ": " + Plain(ex)); }
                }
            }

            string counts = "";
            if (ran.Count > 0)
            {
                progress("Reading the results\u2026", queue.Count, queue.Count);
                try { counts = " " + Counts(before, List(), ran); }
                catch (ServerToolException) { counts = " The results could not be read; look at Navisworks."; }
            }
            return "Ran " + Number(ran.Count) + " of " + Number(queue.Count) + (queue.Count == 1 ? " test." : " tests.") + (ended == null ? "" : " " + ended) + counts
                + (failed.Count == 0 ? "" : "\nCould not be run:\n" + string.Join("\n", failed.Take(5)) + (failed.Count > 5 ? "\nand " + Number(failed.Count - 5) + " more" : ""));
        }

        /// <summary>True when the test was run; false when Navisworks did not get free again.</summary>
        private bool RunOne(Test test, string line, int done, int total, Action<string, int, int> progress)
        {
            try
            {
                Call(RunTool, Arguments(test, false));
                return true;
            }
            catch (ServerToolException ex)
            {
                if (ex.Kind != CallFailure.Busy) { throw; }
                if (!ex.OutcomeUnknown)
                {
                    // It did not start: a dialog or another command is in the way.
                    progress(line + "\nNavisworks is busy or a dialog is open there\u2026", done, total);
                    if (!UntilFree(BusyMinutes)) { throw; }
                    Call(RunTool, Arguments(test, false));
                    return true;
                }
            }
            // A big test outlasts the request and goes on in Navisworks: wait for it, never send it again.
            progress(line + "\nThis is a big test, still running\u2026", done, total);
            return UntilFree(LongestTestMinutes);
        }

        private bool UntilFree(int minutes)
        {
            for (int waited = 0; waited < minutes * 60000; waited += PollMs)
            {
                _sleep(PollMs);
                try
                {
                    Call("get_document_info", new Dictionary<string, object>());
                    return true;
                }
                catch (ServerToolException ex)
                {
                    if (ex.Kind != CallFailure.Busy) { throw; }
                }
            }
            return false;
        }

        private static Dictionary<string, object> Arguments(Test test, bool dryRun)
        {
            return new Dictionary<string, object> { { "test", test.Id }, { "dry_run", dryRun } };
        }

        private List<Test> List()
        {
            var tests = new List<Test>();
            long offset = 0;
            while (true)
            {
                Dictionary<string, object> page = Call(ListTool, new Dictionary<string, object> { { "limit", 500L }, { "offset", offset } });
                object v;
                var items = page.TryGetValue("tests", out v) ? v as List<object> : null;
                foreach (Dictionary<string, object> d in (items ?? new List<object>()).OfType<Dictionary<string, object>>())
                {
                    var counts = d.TryGetValue("resultsByStatus", out v) ? v as Dictionary<string, object> : null;
                    tests.Add(new Test
                    {
                        Id = Text(d, "id"), Name = Text(d, "name"), Status = Text(d, "status"), New = Count(counts, "New"),
                        Open = Count(counts, "New") + Count(counts, "Active") + Count(counts, "Reviewed"), Resolved = Count(counts, "Resolved")
                    });
                }
                if (!page.TryGetValue("nextOffset", out v) || v == null) { return tests; }
                long next = Convert.ToInt64(v, CultureInfo.InvariantCulture);
                if (next <= offset) { return tests; }
                offset = next;
            }
        }

        /// <summary>"35 open clashes, 4 of them new, 10 more resolved than before."</summary>
        private static string Counts(List<Test> before, List<Test> after, List<Test> ran)
        {
            var ids = new HashSet<string>(ran.Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
            int open = after.Where(t => ids.Contains(t.Id)).Sum(t => t.Open), fresh = after.Where(t => ids.Contains(t.Id)).Sum(t => t.New);
            int resolved = after.Where(t => ids.Contains(t.Id)).Sum(t => t.Resolved) - before.Where(t => ids.Contains(t.Id)).Sum(t => t.Resolved);
            return Number(open) + (open == 1 ? " open clash" : " open clashes") + ", " + Number(fresh) + " new"
                + (resolved > 0 ? ", " + Number(resolved) + " solved since the last run." : ".");
        }

        private Dictionary<string, object> Call(string tool, Dictionary<string, object> arguments)
        {
            return _navisworks.Call(tool, arguments) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        private static int Count(Dictionary<string, object> d, string key)
        {
            object v;
            return d == null || !d.TryGetValue(key, out v) || v == null ? 0 : Convert.ToInt32(v, CultureInfo.InvariantCulture);
        }

        private static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }

        private static string Plain(ServerToolException ex)
        {
            if (ex.Kind == CallFailure.Busy) { return "Navisworks is busy or a dialog is open there."; }
            if (ex.Kind == CallFailure.Stopped) { return "BIMRadar is stopped in Navisworks. Press Start on the BIMRadar tab there."; }
            return AnswerSender.Plain(ex);
        }
    }
}
