using System;
using System.Collections.Generic;
using System.Text;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>What the run_workflow tool needs from Revit; tests fake it.</summary>
    public interface IMcpWorkflowEnvironment
    {
        McpSettings Settings();
        /// <summary>Null when there is no such recipe; may throw <see cref="RecipeException"/>.</summary>
        RecipeEntry Find(string id, string store);
        WorkflowPlan Prepare(RecipeDefinition recipe);
        /// <summary>The risky calls in a step's code, empty when none.</summary>
        string Risks(WorkflowStepPlan step);
        /// <summary>Runs every step in one undo group; may throw <see cref="WorkflowException"/> before anything runs.</summary>
        WorkflowReport Execute(WorkflowPlan plan, Dictionary<string, object> answers, bool testRun, bool acknowledgeRisks);
        /// <summary>One audit line for a call that was refused before anything ran.</summary>
        void Refused(string id, bool dryRun, string status, string summary);
    }

    /// <summary>
    /// run_workflow: a saved workflow for the AI client, through the same one-group run as the ribbon, with the AI's
    /// gates. Everything is checked before anything runs; there is deliberately no way to switch a gate off.
    /// </summary>
    public static class McpWorkflow
    {
        public const string ToolName = "run_workflow";
        private static readonly string[] Allowed = { "id", "store", "parameters", "dry_run", "acknowledge_risks" };

        public static Dictionary<string, object> Run(Dictionary<string, object> args, IMcpWorkflowEnvironment env)
        {
            foreach (string key in args.Keys)
            {
                if (Array.IndexOf(Allowed, key) < 0) { throw Invalid("Unknown argument '" + key + "'. Expected: " + string.Join(", ", Allowed) + "."); }
            }
            string id = Text(args, "id");
            if (id == null) { throw Invalid("'id' is required (from list_recipes)."); }
            string store = Text(args, "store");
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            bool acknowledge = Flag(args, "acknowledge_risks");
            object v;
            Dictionary<string, object> given = null;
            if (args.TryGetValue("parameters", out v) && v != null)
            {
                given = v as Dictionary<string, object>;
                if (given == null) { throw Invalid("'parameters' must be an object (name to value)."); }
            }

            McpSettings settings = env.Settings();
            if (WorkflowGates.MissingSwitch(settings, false, false, dryRun) != null) { throw Deny(env, id, dryRun, settings, "allowRunCode"); }

            RecipeEntry entry;
            WorkflowPlan plan;
            try
            {
                entry = env.Find(id, store);
                if (entry == null) { throw Invalid("There is no recipe '" + id + "'. Use list_recipes."); }
                if (entry.Definition == null) { throw Invalid("Recipe '" + id + "' cannot run: " + entry.Error); }
                if (!StepData.IsWorkflow(entry.Definition))
                {
                    throw Invalid("'" + id + "' has steps that are not routines, so it is not a workflow. Use run_recipe.");
                }
                plan = env.Prepare(entry.Definition);
            }
            catch (RecipeException ex) { throw Invalid(ex.Message); }
            if (!plan.Ok)
            {
                string text = "Nothing was run.\n" + string.Join("\n", plan.Problems.ToArray());
                env.Refused(id, dryRun, "refused", "not runnable: " + plan.Problems.Count + " problem(s)");
                throw new RpcException(ErrorCodes.ToolFailed, text);
            }

            Dictionary<string, object> answers = Answers(plan, given);

            string off = WorkflowGates.MissingSwitch(settings, false, plan.ModifiesModel, dryRun);
            if (off != null) { throw Deny(env, id, dryRun, settings, off); }

            var risks = new StringBuilder();
            foreach (WorkflowStepPlan s in plan.Steps)
            {
                if (s.Routine == null) { continue; }
                string found = env.Risks(s);
                if (!string.IsNullOrEmpty(found)) { risks.Append(s.Title).Append(":\n").Append(found).Append('\n'); }
            }
            if (risks.Length > 0 && !acknowledge)
            {
                env.Refused(id, dryRun, "refused", "risky API calls");
                throw new RpcException(ErrorCodes.ToolFailed, "Not run. The workflow's code does things that reach outside Revit or that BIMRadar cannot undo:\n" + risks
                    + "This check is best-effort and is not a sandbox. Show these lines to the user; only if they agree, call again with acknowledge_risks=true. Nothing was run and nothing was changed.");
            }

            WorkflowReport report;
            try { report = env.Execute(plan, answers, dryRun, acknowledge); }
            catch (WorkflowException ex)
            {
                env.Refused(id, dryRun, "refused", ex.Message);
                throw new RpcException(ErrorCodes.ToolFailed, ex.Message);
            }
            Dictionary<string, object> result = Result(plan, report, answers, settings.AllowWrites || !plan.ModifiesModel);
            result["store"] = entry.Store;
            return result;
        }

        /// <summary>
        /// The "ask at start" values from the caller. Every missing one is named at once, before anything runs. A value for a
        /// parameter that only switched-off steps use is ignored; an unknown name is refused.
        /// </summary>
        private static Dictionary<string, object> Answers(WorkflowPlan plan, Dictionary<string, object> given)
        {
            var asked = new Dictionary<string, object>();
            var problems = new List<string>();
            if (given != null)
            {
                foreach (var kv in given)
                {
                    if (plan.Questions.Exists(q => q.Name == kv.Key)) { asked[kv.Key] = kv.Value; }
                    else if (!plan.Recipe.Parameters.Exists(q => q.Name == kv.Key)) { problems.Add("unknown parameter '" + kv.Key + "'"); }
                }
            }
            var missing = new StringBuilder();
            foreach (RoutineParameter q in plan.Questions)
            {
                object value;
                if (q.Required && q.Default == null && (!asked.TryGetValue(q.Name, out value) || value == null))
                {
                    missing.Append("\n- ").Append(q.Name).Append(" (").Append(RoutineParameter.TypeName(q.Type)).Append(')');
                    if (!string.IsNullOrEmpty(q.Description)) { missing.Append(": ").Append(q.Description); }
                    if (q.Options != null && q.Options.Count > 0) { missing.Append(" [").Append(string.Join(", ", q.Options.ToArray())).Append(']'); }
                }
            }
            BindResult bound = RecipeRunner.Bind(new RecipeDefinition { Parameters = plan.Questions }, asked);
            if (missing.Length == 0) { problems.AddRange(bound.Errors); }
            if (missing.Length > 0 || problems.Count > 0)
            {
                throw Invalid("Nothing was run."
                    + (missing.Length > 0 ? " Give these values in 'parameters' (ask the user when you do not know them):" + missing : "")
                    + (problems.Count > 0 ? " " + string.Join("; ", problems.ToArray()) + "." : ""));
            }
            return asked;
        }

        private static Dictionary<string, object> Result(WorkflowPlan plan, WorkflowReport r, Dictionary<string, object> answers, bool canApply)
        {
            bool ok = r.Status == WorkflowReport.Ok && r.RollbackProblem == null;
            var rows = new List<object>();
            for (int i = 0; i < r.Steps.Count; i++)
            {
                WorkflowStepReport s = r.Steps[i];
                var row = new Dictionary<string, object>
                {
                    { "step", s.Number }, { "routine", plan.Steps[i].Step.Routine }, { "name", s.Name }, { "app", RecipeStep.Revit }
                };
                row["status"] = s.Status == WorkflowStepReport.Ran ? (r.Status == WorkflowReport.Ok ? RecipeRunner.Ok : "rolled_back")
                    : s.Status == WorkflowStepReport.NotRun ? RecipeRunner.NotRun : s.Status;
                if (s.Status == WorkflowStepReport.Failed) { row["error"] = s.Reason; }
                else if (s.Status == WorkflowStepReport.Skipped) { row["reason"] = s.Reason; }
                if (s.Line > 0) { row["line"] = s.Line; }
                if (s.Data != null)
                {
                    var data = new Dictionary<string, object>(s.Data);
                    foreach (string key in new[] { "tool", "ok", "committed", "error" }) { data.Remove(key); }
                    object ms;
                    if (data.TryGetValue("elapsedMs", out ms)) { row["elapsedMs"] = ms; }
                    row["result"] = RecipeRunner.Echo(data);
                }
                rows.Add(row);
            }

            string note;
            if (r.RollbackProblem != null)
            {
                note = "ROLLBACK PROBLEM (" + r.RollbackProblem + "): check the model and the Undo list entry '" + r.UndoName + "'.";
            }
            else if (r.Status != WorkflowReport.Ok) { note = "Every step was rolled back: the model is as before."; }
            else if (r.TestRun)
            {
                note = "Preview: every step ran and ALL changes were rolled back, the model is as before. "
                    + (canApply ? "To apply, call again with dry_run=false: one undo step '" + r.UndoName + "'."
                        : "Applying is disabled: " + Switches.TurnOn("allowWrites") + ".");
            }
            else if (r.UndoCreated) { note = "Applied as ONE undo step '" + r.UndoName + "': one Ctrl+Z reverts the whole workflow."; }
            else { note = "No step changed the model, so there is nothing to undo."; }
            if (r.Status != WorkflowReport.Ok || r.TestRun) { note += " Files that a step writes are not rolled back."; }

            var result = new Dictionary<string, object>
            {
                { "tool", ToolName }, { "recipe", plan.Recipe.Id }, { "dryRun", r.TestRun }, { "ok", ok }, { "singleUndo", true },
                { "parameters", answers }, { "steps", rows }, { "undoCreated", r.UndoCreated }, { "note", note }
            };
            if (r.UndoCreated) { result["undoName"] = r.UndoName; }
            if (!string.IsNullOrEmpty(r.Error)) { result["error"] = r.Error; }
            if (r.FailedStep > 0) { result["failedStep"] = r.FailedStep; }
            return result;
        }

        private static RpcException Deny(IMcpWorkflowEnvironment env, string id, bool dryRun, McpSettings settings, string key)
        {
            string text = "'" + ToolName + "' is disabled. Nothing was run and nothing was changed. "
                + (key == "allowRunCode" ? "A workflow executes C#, so even a preview needs it: " : "Applying a workflow that changes the model needs it: ")
                + Switches.TurnOn(key) + " (changes apply on the next call, no Revit restart needed)."
                + (settings.Problem != null ? " Note: " + settings.Problem + "." : "");
            env.Refused(id, dryRun, "denied", text);
            return new RpcException(ErrorCodes.Disabled, text);
        }

        private static RpcException Invalid(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }

        private static string Text(Dictionary<string, object> args, string name)
        {
            object v;
            if (!args.TryGetValue(name, out v) || v == null) { return null; }
            var s = v as string;
            if (s == null) { throw Invalid("'" + name + "' must be a string."); }
            return s.Trim().Length > 0 ? s.Trim() : null;
        }

        private static bool Flag(Dictionary<string, object> args, string name)
        {
            object v;
            if (!args.TryGetValue(name, out v) || v == null) { return false; }
            if (v is bool) { return (bool)v; }
            throw Invalid("'" + name + "' must be true or false.");
        }
    }
}
