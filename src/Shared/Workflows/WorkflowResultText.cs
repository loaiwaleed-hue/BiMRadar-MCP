using System.Collections.Generic;
using System.Text;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>The plain words of the result box after a workflow run or test run.</summary>
    public sealed class WorkflowResultSummary
    {
        public string Headline = "";
        public string Body = "";
        /// <summary>Everything the routines printed, per step.</summary>
        public string FullOutput = "";
    }

    public static class WorkflowResultText
    {
        public static WorkflowResultSummary Summarize(WorkflowReport r)
        {
            var s = new WorkflowResultSummary();
            bool ok = r.Status == WorkflowReport.Ok;
            string what = r.TestRun ? "Test run of \"" + r.Name + "\"" : "\"" + r.Name + "\"";
            s.Headline = ok ? what + " finished" : r.Status == WorkflowReport.Cancelled ? what + " was cancelled" : what + " failed";

            var body = new StringBuilder();
            var output = new StringBuilder();
            if (!ok) { body.Append(r.Error).Append("\n\n"); }
            foreach (WorkflowStepReport step in r.Steps)
            {
                body.Append(step.Number).Append(". ").Append(step.Name).Append(": ");
                if (step.Status == WorkflowStepReport.Ran)
                {
                    RoutineResultSummary one = RoutineResultText.Summarize(step.Name, true, null, step.Data, 0);
                    if (!step.ModifiesModel) { body.Append("done (read-only)"); }
                    else
                    {
                        body.Append(r.TestRun ? "would have " : ok ? "done, " : "ran, then rolled back: ");
                        body.Append(one.Counts.Length > 0 ? one.Counts : "no changes");
                    }
                    if (one.Value.Length > 0) { body.Append("; result ").Append(one.Value.Length > 120 ? one.Value.Substring(0, 120) + "…" : one.Value); }
                    if (one.FullOutput.Length > 0) { output.Append("--- ").Append(step.Number).Append(". ").Append(step.Name).Append(" ---\n").Append(one.FullOutput.TrimEnd()).Append('\n'); }
                }
                else
                {
                    body.Append(step.Status);
                    if (step.Reason.Length > 0 && step.Status == WorkflowStepReport.Skipped) { body.Append(" (").Append(step.Reason).Append(')'); }
                }
                body.Append('\n');
            }
            body.Append('\n');
            if (r.RollbackProblem != null)
            {
                body.Append("ROLLBACK PROBLEM (").Append(r.RollbackProblem).Append("): check the model and the Undo list entry '").Append(r.UndoName).Append("'.");
            }
            else if (r.TestRun) { body.Append("Test run: every change was rolled back, the model is as before."); }
            else if (!ok) { body.Append("Every step was rolled back: the model is as before."); }
            else if (r.UndoCreated) { body.Append("One undo step: Ctrl+Z reverts the whole workflow."); }
            else { body.Append("No step changed the model, so there is nothing to undo."); }
            s.Body = body.ToString();
            s.FullOutput = output.ToString();
            return s;
        }
    }
}
