using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>What running one step gave.</summary>
    public sealed class WorkflowStepOutcome
    {
        /// <summary>The routine result (value, output, changes).</summary>
        public Dictionary<string, object> Data;
        /// <summary>Non-null: the step failed.</summary>
        public string Error;
        /// <summary>Line of the routine's code, 0 when unknown.</summary>
        public int Line;
        public string LineText;
    }

    /// <summary>The application side of a workflow run. One outer undo group holds every step.</summary>
    public interface IWorkflowHost
    {
        void Begin(string undoName);
        WorkflowStepOutcome RunStep(WorkflowStepPlan step, Dictionary<string, object> values);
        /// <summary>Merges the group into one undo entry. False when no step changed anything, so there is no entry.</summary>
        bool Commit();
        void Rollback();
    }

    public sealed class WorkflowStepReport
    {
        public const string Ran = "ran";
        public const string Failed = "failed";
        public const string Skipped = "skipped";
        public const string NotRun = "not run";

        public int Number;
        public string Name;
        public string Status = NotRun;
        public string Reason = "";
        public bool ModifiesModel;
        /// <summary>Line of the failed routine's code, 0 when unknown.</summary>
        public int Line;
        public Dictionary<string, object> Data;
    }

    public sealed class WorkflowReport
    {
        public const string Ok = "ok";
        public const string Failed = "failed";
        public const string Cancelled = "cancelled";

        public string Name;
        public string UndoName;
        public bool TestRun;
        public string Status = Ok;
        /// <summary>The failed step (1-based), 0 when none.</summary>
        public int FailedStep;
        public string Error = "";
        public bool UndoCreated;
        public string RollbackProblem;
        public readonly List<WorkflowStepReport> Steps = new List<WorkflowStepReport>();
    }

    /// <summary>A workflow that may not start; the message says why. Nothing was run.</summary>
    public sealed class WorkflowException : Exception
    {
        public WorkflowException(string message) : base(message) { }
    }

    /// <summary>
    /// Runs a plan one step at a time, so a window can offer Cancel between steps. All steps sit in one group: a
    /// failure or a cancel rolls all of them back, a test run is rolled back at the end.
    /// </summary>
    public sealed class WorkflowExecution
    {
        private readonly WorkflowPlan _plan;
        private readonly IWorkflowHost _host;
        private readonly Dictionary<string, object> _answers;
        private readonly object[] _results;
        private readonly bool[] _skipped;
        private int _next;
        private bool _begun;
        private bool _cancel;

        public readonly WorkflowReport Report = new WorkflowReport();
        public bool Done { get; private set; }

        /// <summary>Checks the answers against every step that can be checked, before anything runs.</summary>
        public WorkflowExecution(WorkflowPlan plan, IDictionary<string, object> answers, bool testRun, IWorkflowHost host)
        {
            if (!plan.Ok) { throw new WorkflowException("Nothing was run.\n" + string.Join("\n", plan.Problems.ToArray())); }
            _plan = plan;
            _host = host;
            _results = new object[plan.Steps.Count];
            _skipped = new bool[plan.Steps.Count];

            var given = new Dictionary<string, object>();
            if (answers != null) { foreach (var kv in answers) { given[kv.Key] = kv.Value; } }
            var used = new RecipeDefinition { Parameters = plan.Questions };
            BindResult bound = RecipeRunner.Bind(used, given);
            if (!bound.Ok) { throw new WorkflowException("Nothing was run: " + string.Join("; ", bound.Errors.ToArray())); }
            _answers = bound.Values;
            CheckAnswers();

            Report.Name = plan.Recipe.Name;
            Report.UndoName = plan.UndoName;
            Report.TestRun = testRun;
            foreach (WorkflowStepPlan s in plan.Steps)
            {
                Report.Steps.Add(new WorkflowStepReport
                {
                    Number = s.Number, Name = s.Name,
                    ModifiesModel = s.Routine != null && s.Routine.Definition.ModifiesModel
                });
            }
        }

        private void CheckAnswers()
        {
            var problems = new List<string>();
            foreach (WorkflowStepPlan s in _plan.Steps)
            {
                if (!s.Enabled) { continue; }
                foreach (RoutineParameter p in s.Routine.Definition.Parameters)
                {
                    object raw;
                    if (!s.Step.Arguments.TryGetValue(p.Name, out raw)) { continue; }
                    if (Placeholders.All(raw).Exists(r => r.Step > 0)) { continue; }
                    try
                    {
                        Dictionary<string, object> one = Placeholders.Resolve(new Dictionary<string, object> { { p.Name, raw } },
                            (RecipeReference r, out object v) => _answers.TryGetValue(r.Parameter, out v));
                        BindResult b = ParameterBinder.Bind(new[] { p }, one);
                        if (!b.Ok) { problems.Add(s.Title + ": " + string.Join("; ", b.Errors.ToArray())); }
                    }
                    catch (UnresolvedException ex) { problems.Add(s.Title + ": " + ex.Message); }
                }
            }
            if (problems.Count > 0) { throw new WorkflowException("Nothing was run.\n" + string.Join("\n", problems.ToArray())); }
        }

        /// <summary>The step <see cref="RunNext"/> will run; null when only the end is left.</summary>
        public WorkflowStepPlan NextStep { get { return !Done && _next < _plan.Steps.Count ? _plan.Steps[_next] : null; } }

        /// <summary>Takes effect before the next step.</summary>
        public void Cancel() { _cancel = true; }

        public WorkflowReport RunAll()
        {
            while (!Done) { RunNext(); }
            return Report;
        }

        /// <summary>Runs one step, or finishes when there is none left. Never throws.</summary>
        public void RunNext()
        {
            if (Done) { return; }
            if (_cancel) { End(WorkflowReport.Cancelled, "Cancelled between steps."); return; }
            if (!_begun)
            {
                try { _host.Begin(Report.UndoName); _begun = true; }
                catch (Exception ex) { End(WorkflowReport.Failed, ex.Message); return; }
            }
            if (_next >= _plan.Steps.Count) { Finish(); return; }

            int i = _next++;
            WorkflowStepPlan s = _plan.Steps[i];
            WorkflowStepReport row = Report.Steps[i];
            if (!s.Enabled) { Skip(i, "switched off"); }
            else
            {
                // Anything unexpected must still end the run, or the group would stay open.
                try { Run(i, s, row); }
                catch (Exception ex) { Fail(s, row, ex.Message, 0, null); }
            }
            // The end is its own call, so a Cancel pressed during the last step is still in time.
        }

        private void Skip(int i, string why)
        {
            _skipped[i] = true;
            Report.Steps[i].Status = WorkflowStepReport.Skipped;
            Report.Steps[i].Reason = why;
        }

        private void Run(int i, WorkflowStepPlan s, WorkflowStepReport row)
        {
            Dictionary<string, object> arguments;
            bool empty = false;
            try
            {
                arguments = Placeholders.Resolve(s.Step.Arguments, (RecipeReference r, out object value) =>
                {
                    if (r.Step == 0) { return _answers.TryGetValue(r.Parameter, out value); }
                    if (_skipped[r.Step - 1]) { throw new UnresolvedException(r, "step " + r.Step + " was skipped"); }
                    if (!Placeholders.TryFollow(_results[r.Step - 1], r.Path, out value))
                    {
                        throw new UnresolvedException(r, "step " + r.Step + " returned no value '" + ResultName(r) + "'");
                    }
                    var list = value as List<object>;
                    if (list != null && list.Count == 0) { empty = true; }
                    return true;
                });
            }
            catch (UnresolvedException ex)
            {
                if (ex.Reference.Step > 0 && _skipped[ex.Reference.Step - 1]) { Skip(i, ex.Message); }
                else { Fail(s, row, ex.Message, 0, null); }
                return;
            }
            if (empty && s.Step.SkipIfEmpty) { Skip(i, "a list from an earlier step is empty"); return; }

            BindResult bound = ParameterBinder.Bind(s.Routine.Definition.Parameters, arguments);
            if (!bound.Ok) { Fail(s, row, string.Join("; ", bound.Errors.ToArray()), 0, null); return; }

            WorkflowStepOutcome outcome;
            try
            {
                outcome = _host.RunStep(s, bound.Values);
                row.Data = StepData.Lift(outcome.Data);
                // As parsed JSON, so that paths into the result behave the same whoever produced it.
                _results[i] = row.Data == null ? null : Json.Parse(Json.Serialize(row.Data));
            }
            catch (Exception ex) { Fail(s, row, ex.Message, 0, null); return; }
            if (outcome.Error != null) { Fail(s, row, outcome.Error, outcome.Line, outcome.LineText); return; }
            row.Status = WorkflowStepReport.Ran;
        }

        private static string ResultName(RecipeReference r)
        {
            string t = r.Text;
            int at = t.IndexOf(".result", StringComparison.Ordinal);
            t = at < 0 ? t : t.Substring(at + ".result".Length).TrimStart('.');
            if (t == "value") { return "(whole result)"; }
            return t.StartsWith("value.", StringComparison.Ordinal) ? t.Substring(6) : t;
        }

        private void Fail(WorkflowStepPlan s, WorkflowStepReport row, string error, int line, string lineText)
        {
            row.Status = WorkflowStepReport.Failed;
            string where = line > 0 ? " (line " + line + (string.IsNullOrEmpty(lineText) ? "" : ": " + lineText.Trim()) + ")" : "";
            row.Reason = error + where;
            row.Line = line;
            Report.FailedStep = s.Number;
            End(WorkflowReport.Failed, s.Title + " failed: " + row.Reason);
        }

        private void Finish()
        {
            if (Report.TestRun) { End(WorkflowReport.Ok, ""); return; }
            try { Report.UndoCreated = _host.Commit(); Done = true; }
            catch (Exception ex) { End(WorkflowReport.Failed, "The changes could not be kept: " + ex.Message); }
        }

        /// <summary>Ends the run with everything rolled back.</summary>
        private void End(string status, string error)
        {
            Done = true;
            Report.Status = status;
            Report.Error = error;
            if (!_begun) { return; }
            try { _host.Rollback(); }
            catch (Exception ex) { Report.RollbackProblem = ex.Message; }
        }

        /// <summary>For a window that has to stop now (it is being torn down): rolls back unless already finished.</summary>
        public void Abort()
        {
            if (!Done) { End(WorkflowReport.Cancelled, "Stopped."); }
        }
    }
}
