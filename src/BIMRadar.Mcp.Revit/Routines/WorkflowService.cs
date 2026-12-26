using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Revit.Routines
{
    /// <summary>
    /// Runs workflows (recipes made only of routine steps) inside Revit, with no AI, no server and no listener. The whole
    /// workflow is one TransactionGroup "BIMRadar: &lt;name&gt;": one Ctrl+Z, and a failing step rolls every step back.
    /// List only reads files; Prepare and Start must be called on Revit's API thread.
    /// </summary>
    public sealed class WorkflowService
    {
        private readonly RoutineService _routines = new RoutineService();

        /// <summary>Re-reads settings.json, so a changed team folder is picked up.</summary>
        internal RecipeCatalog Catalog { get { return RecipeCatalog.FromSettings(SafetyService.Settings(), null, null); } }

        /// <summary>Every recipe of both stores, damaged ones included. Never throws.</summary>
        public IList<RecipeEntry> List()
        {
            try { return Catalog.List(); }
            catch (Exception) { return new List<RecipeEntry>(); }
        }

        public RecipeEntry Get(string id, string store) { return Catalog.Find(id, store); }

        /// <summary>
        /// Reads the routines as they are now, checks every switched-on step and compiles its code, so that anything wrong
        /// is reported before anything runs. The run uses exactly the code read here.
        /// </summary>
        public WorkflowPlan Prepare(RecipeDefinition recipe)
        {
            WorkflowPlan plan = WorkflowPlanner.Prepare(recipe, _routines.Get);
            foreach (WorkflowStepPlan s in plan.Steps)
            {
                if (s.Routine == null) { continue; }
                try
                {
                    CompileResult c = ScriptEngine.Compile(s.Routine.Definition.Code);
                    if (!c.Success)
                    {
                        plan.Problems.Add(s.Title + ": the routine does not compile: " + (c.Errors.Count > 0 ? c.Errors[0].ToString() : ""));
                    }
                }
                catch (InvalidOperationException ex) { plan.Problems.Add(s.Title + ": the compiler is not available: " + ex.Message); }
            }
            return plan;
        }

        /// <summary>
        /// A run that is advanced one step at a time. testRun=true runs every step and rolls all of them back. With
        /// source=Ribbon the settings gates are not asked (a person's own action); the caller has then shown the confirm box,
        /// including the risky calls. Throws <see cref="WorkflowException"/> when nothing may run.
        /// </summary>
        public WorkflowRun Start(WorkflowPlan plan, IDictionary<string, object> answers, UIApplication uiapp, bool testRun,
            RoutineRunSource source, bool acknowledgeRisks)
        {
            if (uiapp == null || uiapp.ActiveUIDocument == null) { throw new WorkflowException("Open a Revit project first."); }
            Document doc = uiapp.ActiveUIDocument.Document;
            if (doc.IsReadOnly && plan.ModifiesModel && !testRun) { throw new WorkflowException("The document is read-only, so it cannot be changed."); }
            if (doc.IsModifiable) { throw new WorkflowException("A transaction is already open on the document."); }
            var host = new RevitWorkflowHost(uiapp, doc, plan, testRun, source, acknowledgeRisks);
            return new WorkflowRun(new WorkflowExecution(plan, answers, testRun, host), plan, doc.Title, source);
        }

        private static string SourceText(RoutineRunSource source)
        {
            return source == RoutineRunSource.Ribbon ? WorkflowGates.Ribbon : source == RoutineRunSource.Mcp ? WorkflowGates.Mcp : "api";
        }

        /// <summary>One workflow run and its single audit line.</summary>
        public sealed class WorkflowRun
        {
            private readonly WorkflowExecution _execution;
            private readonly WorkflowPlan _plan;
            private readonly string _model;
            private readonly RoutineRunSource _source;
            private bool _audited;

            internal WorkflowRun(WorkflowExecution execution, WorkflowPlan plan, string model, RoutineRunSource source)
            {
                _execution = execution;
                _plan = plan;
                _model = model;
                _source = source;
            }

            public bool Done { get { return _execution.Done; } }
            public WorkflowStepPlan NextStep { get { return _execution.NextStep; } }
            public WorkflowReport Report { get { return _execution.Report; } }
            public void Cancel() { _execution.Cancel(); }

            public void RunNext()
            {
                _execution.RunNext();
                Finished();
            }

            /// <summary>Rolls back a run that has to stop now.</summary>
            public void Abort()
            {
                _execution.Abort();
                Finished();
            }

            public WorkflowReport RunAll()
            {
                while (!Done) { RunNext(); }
                return Report;
            }

            private void Finished()
            {
                if (!Done || _audited) { return; }
                _audited = true;
                WorkflowReport r = Report;
                var args = new Dictionary<string, object>
                {
                    { "workflow_id", _plan.Recipe.Id },
                    { "steps", _plan.Steps.Count },
                    { "source", SourceText(_source) }
                };
                string status = r.Status != WorkflowReport.Ok ? "rolled_back" : r.TestRun ? "preview" : "applied";
                string summary = r.Status + (r.FailedStep > 0 ? " at step " + r.FailedStep : "") + (r.RollbackProblem != null ? ", rollback problem" : "");
                SafetyService.Audit(_model, "run_workflow", args, r.TestRun, status, summary, r.UndoCreated ? r.UndoName : null);
            }
        }

        /// <summary>The Revit side: the outer group through the same undo helper as everything else.</summary>
        private sealed class RevitWorkflowHost : IWorkflowHost
        {
            private readonly UIApplication _app;
            private readonly Document _doc;
            private readonly WorkflowPlan _plan;
            private readonly bool _testRun;
            private readonly RoutineRunSource _source;
            private readonly bool _acknowledge;
            private RevitUndoScope _group;
            private bool _committed;

            internal RevitWorkflowHost(UIApplication app, Document doc, WorkflowPlan plan, bool testRun, RoutineRunSource source, bool acknowledge)
            {
                _app = app;
                _doc = doc;
                _plan = plan;
                _testRun = testRun;
                _source = source;
                _acknowledge = acknowledge;
            }

            public void Begin(string undoName)
            {
                if (_doc.IsReadOnly) { return; }   // nothing can be written, so there is nothing to group
                var group = new RevitUndoScope(_doc);
                group.BeginGroup(_testRun ? undoName + " (test run)" : undoName);
                _group = group;
            }

            public WorkflowStepOutcome RunStep(WorkflowStepPlan step, Dictionary<string, object> values)
            {
                // The active document must still be the one the group was opened on.
                if (_app.ActiveUIDocument == null || !_app.ActiveUIDocument.Document.Equals(_doc))
                {
                    return new WorkflowStepOutcome { Error = "The active document changed during the workflow." };
                }
                RoutineDefinition def = step.Routine.Definition;
                string origin = SourceText(_source);
                var req = new RunCode.RunRequest
                {
                    Source = def.Code,
                    Modifies = def.ModifiesModel,
                    DryRun = _testRun,
                    Acknowledge = _acknowledge,
                    Parameters = values,
                    ToolName = "run_routine",
                    UndoAction = def.Name,
                    AuditExtra = new Dictionary<string, object>
                    {
                        { "routine_id", def.Id },
                        { "routine_store", step.Routine.Store },
                        { "workflow_id", _plan.Recipe.Id },
                        { "workflow_step", step.Number },
                        { "origin", origin },
                        { "source", origin }
                    },
                    SkipSettingsGates = WorkflowGates.SkipsSettingsGates(origin)
                };
                Dictionary<string, object> data = RunCode.RunInGroup(_app, req, true);
                object v;
                if (data.TryGetValue("committed", out v) && v is bool && (bool)v) { _committed = true; }
                var outcome = new WorkflowStepOutcome { Data = data };
                if (data.TryGetValue("ok", out v) && v is bool && (bool)v) { return outcome; }

                var error = data.TryGetValue("error", out v) ? v as Dictionary<string, object> : null;
                if (error != null)
                {
                    outcome.Error = error["type"] + ": " + error["message"];
                    outcome.Line = error.TryGetValue("line", out v) && v is int ? (int)v : 0;
                    outcome.LineText = error.TryGetValue("lineText", out v) ? v as string : null;
                }
                else
                {
                    outcome.Error = data.TryGetValue("commitProblem", out v) ? "Revit refused the changes: " + v : "The routine did not complete.";
                }
                return outcome;
            }

            public bool Commit()
            {
                RevitUndoScope g = _group;
                if (g == null) { return false; }
                if (!_committed) { _group = null; g.RollbackGroup(); return false; }   // no empty undo entry
                g.Assimilate();   // on failure _group stays set, so the run can still roll it back
                _group = null;
                return true;
            }

            public void Rollback()
            {
                RevitUndoScope g = _group;
                _group = null;
                if (g != null) { g.RollbackGroup(); }
            }
        }
    }
}
