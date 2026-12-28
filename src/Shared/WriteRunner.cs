using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>A model-changing tool, independent of Revit types (TCtx is whatever the host passes, e.g. UIApplication).</summary>
    public interface IWriteOp<TCtx>
    {
        string Name { get; }
        PermissionLevel Level { get; }
        bool Irreversible { get; }
        /// <summary>Short action text for the undo entry, e.g. "Set parameters" -> "BIMRadar: Set parameters".</summary>
        string ActionTitle { get; }

        /// <summary>Validates arguments and computes the plan. Must not change the model and must not open a transaction.</summary>
        Plan BuildPlan(TCtx ctx, Dictionary<string, object> arguments);

        /// <summary>Executes the plan. Called inside an open step; returns a small result summary.</summary>
        Dictionary<string, object> Apply(TCtx ctx, Plan plan);
    }

    /// <summary>The undo machinery (Revit: TransactionGroup + Transaction). Calls come in a strict order, see WriteRunner.</summary>
    public interface IUndoScope
    {
        void BeginGroup(string name);
        void BeginStep(string name);
        void CommitStep();
        void RollbackStep();
        /// <summary>Collapses the group into ONE undo entry named after the group.</summary>
        void Assimilate();
        void RollbackGroup();

        /// <summary>Revit warnings removed (no dialog) while the steps committed. Valid after the steps ran.</summary>
        IList<FailureNote> Warnings { get; }
        /// <summary>Revit errors that forced a rollback.</summary>
        IList<FailureNote> Errors { get; }
    }

    /// <summary>
    /// Optional on an <see cref="IWriteOp{TCtx}"/>: the op says itself whether to ask, so that a question is put only when
    /// something can really be lost. An op without it is asked about when it is Irreversible.
    /// </summary>
    public interface IAsksBeforeLoss
    {
        /// <summary>What can be lost, in words for the user; null = do not ask.</summary>
        string LossQuestion(Plan plan);
    }

    public interface IConfirm
    {
        /// <summary>Asks the user (on Revit's thread). False = declined.</summary>
        bool Confirm(string title, string message);
    }

    /// <summary>One requested call: a write tool plus its arguments (without dry_run).</summary>
    public sealed class WriteStep<TCtx>
    {
        public IWriteOp<TCtx> Op;
        public Dictionary<string, object> Arguments;
    }

    /// <summary>
    /// The one path every model change takes: gate check, plan, preview or apply inside one named, assimilated
    /// group (one Ctrl+Z), full rollback on any failure, confirmation for irreversible tools (or as the op says, see IAsksBeforeLoss), audit log.
    /// </summary>
    public sealed class WriteRunner<TCtx>
    {
        public const string UndoPrefix = "BIMRadar: ";

        private readonly Func<McpSettings> _settings;
        private readonly IAuditSink _audit;
        private readonly IConfirm _confirm;
        private readonly Func<string> _user;
        private readonly string _host;

        /// <param name="hostName">Application named in the messages.</param>
        public WriteRunner(Func<McpSettings> settings, IAuditSink audit, IConfirm confirm, Func<string> user, string hostName = "Revit")
        {
            _host = hostName;
            _settings = settings;
            _audit = audit;
            _confirm = confirm;
            _user = user;
        }

        /// <summary>Parses dry_run (default TRUE). Anything but a boolean is rejected so a typo can never apply a change.</summary>
        public static bool ParseDryRun(Dictionary<string, object> args)
        {
            object v;
            if (args == null || !args.TryGetValue("dry_run", out v) || v == null) { return true; }
            if (v is bool) { return (bool)v; }
            throw new RpcException(ErrorCodes.InvalidParams, "'dry_run' must be true or false.");
        }

        /// <summary>Copy of the arguments without dry_run.</summary>
        public static Dictionary<string, object> WithoutDryRun(Dictionary<string, object> args)
        {
            var copy = new Dictionary<string, object>(StringComparer.Ordinal);
            if (args != null) { foreach (var kv in args) { if (kv.Key != "dry_run") { copy[kv.Key] = kv.Value; } } }
            return copy;
        }

        /// <param name="toolName">Name the AI called (for the audit log), e.g. "batch".</param>
        /// <param name="undoAction">Text after "BIMRadar: ".</param>
        public Dictionary<string, object> Execute(TCtx ctx, IUndoScope scope, string modelTitle, string toolName,
            Dictionary<string, object> rawArguments, string undoAction, IList<WriteStep<TCtx>> steps)
        {
            bool dryRun = ParseDryRun(rawArguments);
            string undoName = UndoPrefix + undoAction;

            // 1. Gates (settings re-read now). A preview never changes the model, so it is allowed even when the gate is off;
            //    only applying (dry_run=false) is refused, before any planning or model access.
            McpSettings settings = _settings();
            string applyBlockedBy = null;
            foreach (WriteStep<TCtx> step in steps)
            {
                string denied = PermissionGate.Check(step.Op.Name, step.Op.Level, settings);
                if (denied == null) { continue; }
                if (!dryRun)
                {
                    Log(modelTitle, toolName, rawArguments, false, "denied", denied, null);
                    throw new RpcException(ErrorCodes.Disabled, denied);
                }
                if (applyBlockedBy == null) { applyBlockedBy = denied; }
            }

            // 2. Plans for every step, computed before anything changes. A bad argument anywhere stops the whole call.
            var plans = new List<Plan>();
            try
            {
                foreach (WriteStep<TCtx> step in steps) { plans.Add(step.Op.BuildPlan(ctx, step.Arguments)); }
            }
            catch (Exception ex)
            {
                Log(modelTitle, toolName, rawArguments, dryRun, "refused", ex.Message, null);
                throw;
            }

            int changes = 0, errors = 0;
            foreach (Plan p in plans) { changes += p.ChangeCount; errors += p.ErrorCount; }

            // 3. Preview: same plan objects that apply would run.
            if (dryRun)
            {
                var preview = BuildResult(true, toolName, undoName, steps, plans, null);
                preview["canApply"] = errors == 0;
                preview["applyEnabled"] = applyBlockedBy == null;
                preview["note"] = errors == 0
                    ? "Preview only: nothing was changed. Call again with dry_run=false to apply (one undo step '" + undoName + "')."
                    : "Preview only: nothing was changed. " + errors + " problem(s) block applying; fix or remove those elements first.";
                if (applyBlockedBy != null && errors == 0)
                {
                    preview["note"] = "Preview only: nothing was changed. Applying is currently disabled: " + applyBlockedBy;
                }
                else if (applyBlockedBy != null)
                {
                    preview["note"] = preview["note"] + " Applying is also disabled: " + applyBlockedBy;
                }
                AddAuditWarning(preview, Log(modelTitle, toolName, rawArguments, true, "preview",
                    changes + " change(s), " + errors + " problem(s)", null));
                return preview;
            }

            // 4. Apply path
            if (errors > 0)
            {
                string msg = "Nothing was changed: " + errors + " problem(s) in the plan. Run with dry_run=true to see them. First: " + FirstError(plans);
                Log(modelTitle, toolName, rawArguments, false, "refused", msg, null);
                throw new RpcException(ErrorCodes.ToolFailed, msg);
            }
            if (changes == 0)
            {
                var none = BuildResult(false, toolName, undoName, steps, plans, null);
                none["applied"] = false;
                none["note"] = "Nothing to change (the values are already as requested). No undo step was created.";
                AddAuditWarning(none, Log(modelTitle, toolName, rawArguments, false, "nothing_to_change", "0 changes", null));
                return none;
            }

            for (int i = 0; i < steps.Count; i++)
            {
                IWriteOp<TCtx> op = steps[i].Op;
                var own = op as IAsksBeforeLoss;
                string question = own != null ? own.LossQuestion(plans[i])
                    : op.Irreversible ? "'" + op.Name + "' cannot be undone with Ctrl+Z.\n\n" + undoAction : null;
                if (question == null) { continue; }
                bool ok = _confirm.Confirm("BIMRadar: confirm irreversible action", question + "\n\nContinue?");
                if (!ok)
                {
                    string msg = "Cancelled by the user in " + _host + "; nothing was changed.";
                    Log(modelTitle, toolName, rawArguments, false, "cancelled", msg, undoName);
                    throw new RpcException(ErrorCodes.ToolFailed, msg);
                }
                break; // one confirmation per call
            }

            var results = new List<object>();
            bool stepOpen = false;
            int stepIndex = 0;
            scope.BeginGroup(undoName);
            try
            {
                for (stepIndex = 0; stepIndex < steps.Count; stepIndex++)
                {
                    if (plans[stepIndex].ChangeCount == 0) { results.Add(new Dictionary<string, object> { { "skipped", "nothing to change" } }); continue; }
                    scope.BeginStep(undoName);
                    stepOpen = true;
                    results.Add(steps[stepIndex].Op.Apply(ctx, plans[stepIndex]));
                    scope.CommitStep();
                    stepOpen = false;
                }
                scope.Assimilate();
            }
            catch (Exception ex)
            {
                string rollbackProblem = null;
                try { if (stepOpen) { scope.RollbackStep(); } } catch (Exception rex) { rollbackProblem = rex.Message; }
                try { scope.RollbackGroup(); } catch (Exception rex) { rollbackProblem = rex.Message; }

                string why = ex is RpcException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
                if (scope.Errors != null && scope.Errors.Count > 0)
                {
                    why += " " + _host + " reported: " + FailureCollector.JoinTexts(scope.Errors) + ".";
                }
                string msg = "Failed in step " + (stepIndex + 1) + " of " + steps.Count + " ('" + steps[Math.Min(stepIndex, steps.Count - 1)].Op.Name + "'): " + why + ". "
                    + (rollbackProblem == null
                        ? "Rolled back: all changes of this call (" + changes + " planned change(s), " + stepIndex + " step(s) had completed) were undone. The model is as before."
                        : "ROLLBACK PROBLEM (" + rollbackProblem + "): check the model and use Ctrl+Z / Undo list entry '" + undoName + "' if present.");
                Log(modelTitle, toolName, rawArguments, false, "rolled_back", msg, undoName);
                throw new RpcException(ErrorCodes.ToolFailed, msg);
            }

            var done = BuildResult(false, toolName, undoName, steps, plans, results);
            done["applied"] = true;
            done["note"] = "Applied as one undo step '" + undoName + "': one Ctrl+Z in " + _host + " reverts it completely.";
            IList<FailureNote> revitWarnings = scope.Warnings ?? new List<FailureNote>();
            if (revitWarnings.Count > 0)
            {
                done["revitWarnings"] = FailureCollector.ToObjects(revitWarnings);
                done["note"] = done["note"] + " " + _host + " raised " + revitWarnings.Count + " warning(s) while applying; they were dismissed without a dialog and are listed in revitWarnings.";
            }
            AddAuditWarning(done, Log(modelTitle, toolName, rawArguments, false, "applied",
                changes + " change(s)" + (revitWarnings.Count > 0 ? ", " + revitWarnings.Count + " " + _host + " warning(s)" : ""), undoName, revitWarnings));
            return done;
        }

        private Dictionary<string, object> BuildResult(bool dryRun, string toolName, string undoName,
            IList<WriteStep<TCtx>> steps, IList<Plan> plans, IList<object> results)
        {
            var d = new Dictionary<string, object>();
            d["dryRun"] = dryRun;
            d["tool"] = toolName;
            d["undoName"] = undoName;
            if (steps.Count == 1 && toolName == steps[0].Op.Name)
            {
                foreach (var kv in plans[0].ToPreview()) { d[kv.Key] = kv.Value; }
                if (results != null && results.Count == 1) { d["result"] = results[0]; }
            }
            else
            {
                var list = new List<object>();
                for (int i = 0; i < steps.Count; i++)
                {
                    var s = new Dictionary<string, object>();
                    s["step"] = i + 1;
                    s["tool"] = steps[i].Op.Name;
                    foreach (var kv in plans[i].ToPreview()) { s[kv.Key] = kv.Value; }
                    if (results != null && i < results.Count) { s["result"] = results[i]; }
                    list.Add(s);
                }
                d["steps"] = list;
            }
            return d;
        }

        private static string FirstError(IList<Plan> plans)
        {
            foreach (Plan p in plans) { foreach (PlanItem i in p.Items) { if (i.Error != null) { return i.Error; } } }
            return "";
        }

        private static void AddAuditWarning(Dictionary<string, object> result, string problem)
        {
            if (problem != null) { result["auditWarning"] = problem; }
        }

        private string Log(string model, string tool, Dictionary<string, object> args, bool dryRun, string status, string summary, string undoName, IList<FailureNote> warnings = null)
        {
            string user;
            try { user = _user(); } catch (Exception) { user = "unknown"; }
            return _audit.Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = user, Model = model, Tool = tool,
                Arguments = args ?? new Dictionary<string, object>(), DryRun = dryRun,
                Status = status, Summary = summary, UndoName = undoName,
                RevitWarnings = warnings
            });
        }
    }
}
