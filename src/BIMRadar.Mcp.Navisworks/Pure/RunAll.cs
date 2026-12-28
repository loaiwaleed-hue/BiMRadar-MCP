using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// "Run all" of the Clashes panel: the tests to run, one per <see cref="Step"/>, so that the caller can give
    /// Navisworks the main thread back between them. A test that fails is noted and the others go on.
    /// </summary>
    public sealed class ClashRunAll
    {
        public const string ActionTitle = "Run all clash tests";
        private const int NamesShown = 5;

        private readonly IList<ClashTestEntry> _queue;
        private readonly Action<ClashTestEntry> _run;
        private int _next;

        public readonly List<string> Failed = new List<string>();
        public bool Stopped { get; private set; }

        public ClashRunAll(IList<ClashTestEntry> queue, Action<ClashTestEntry> run)
        {
            _queue = queue;
            _run = run;
        }

        /// <summary>Never run, or changed since it was run.</summary>
        public static bool NeedsRun(ClashTestEntry test)
        {
            return string.Equals(test.Status, "New", StringComparison.OrdinalIgnoreCase)
                || string.Equals(test.Status, "Old", StringComparison.OrdinalIgnoreCase);
        }

        public static List<ClashTestEntry> Queue(IList<ClashTestEntry> tests, bool onlyNewAndChanged)
        {
            return tests.Where(t => !onlyNewAndChanged || NeedsRun(t)).ToList();
        }

        /// <summary>The line above the two buttons.</summary>
        public static string Question(IList<ClashTestEntry> tests)
        {
            return Count(tests.Count) + ", " + Number(tests.Count(NeedsRun)) + " new or changed.";
        }

        /// <summary>Null when running tests is allowed; else why not.</summary>
        public static string Denied(McpSettings settings) { return PermissionGate.Check("run_clash_test", PermissionLevel.Write, settings); }

        /// <summary>One test in one undo step; nothing stays open between two tests.</summary>
        public static void InOneStep(IUndoScope scope, Action action)
        {
            scope.BeginGroup(WriteRunner<object>.UndoPrefix + ActionTitle);
            try { action(); }
            catch (Exception)
            {
                // Closes the transaction. It throws when nothing had changed, which is not the news here.
                try { scope.RollbackGroup(); }
                catch (Exception) { }
                throw;
            }
            scope.Assimilate();
        }

        public int Total { get { return _queue.Count; } }
        public int Done { get { return _next; } }
        public int Ran { get { return _next - Failed.Count; } }
        public bool Finished { get { return Stopped || _next >= _queue.Count; } }

        /// <summary>The test the next <see cref="Step"/> runs, or null.</summary>
        public ClashTestEntry Next { get { return Finished ? null : _queue[_next]; } }

        /// <summary>"Running 12 of 681: name".</summary>
        public string Progress
        {
            get { return Finished ? "" : "Running " + Number(_next + 1) + " of " + Number(Total) + ": " + Next.Name; }
        }

        /// <summary>Runs one test. Returns what went wrong, or null.</summary>
        public Exception Step()
        {
            ClashTestEntry test = Next;
            if (test == null) { return null; }
            Exception problem = null;
            try { _run(test); }
            catch (Exception ex)
            {
                problem = ex;
                Failed.Add(test.Name);
            }
            _next++;
            return problem;
        }

        /// <summary>No further test is started.</summary>
        public void Stop() { if (_next < _queue.Count) { Stopped = true; } }

        /// <summary>"Ran 12 of 681 tests, stopped. 2 could not be run."</summary>
        public string Summary
        {
            get
            {
                return "Ran " + Number(Ran) + " of " + Count(Total) + (Stopped ? ", stopped." : ".")
                    + (Failed.Count == 0 ? "" : " " + Number(Failed.Count) + " could not be run.");
            }
        }

        /// <summary>The names of the failed tests, a few of them.</summary>
        public string FailedList
        {
            get
            {
                return string.Join("\n", Failed.Take(NamesShown).ToArray())
                    + (Failed.Count > NamesShown ? "\nand " + Number(Failed.Count - NamesShown) + " more" : "");
            }
        }

        /// <summary>One line of the audit log for the whole run.</summary>
        public AuditEntry Audit(string model, string user, bool onlyNewAndChanged)
        {
            return new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = user, Model = model, Tool = "run_clash_test", DryRun = false,
                Arguments = new Dictionary<string, object> { { "all", true }, { "only_new_and_changed", onlyNewAndChanged } },
                Status = Ran > 0 ? "applied" : "nothing_to_change",
                Summary = Summary + (Failed.Count == 0 ? "" : " Failed: " + FailedList.Replace("\n", ", ")),
                UndoName = WriteRunner<object>.UndoPrefix + ActionTitle
            };
        }

        private static string Count(int tests) { return Number(tests) + (tests == 1 ? " test" : " tests"); }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
    }
}
