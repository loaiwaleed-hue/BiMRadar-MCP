using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;
using TaskDialogIcon = Autodesk.Revit.UI.TaskDialogIcon;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using TaskDialogCommandLinkId = Autodesk.Revit.UI.TaskDialogCommandLinkId;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// What a click on a workflow does (dropdown or Manage), with no AI: check every step -> ask the "ask me at start"
    /// values once -> one confirm box when a step changes the model or has risky calls -> run with Cancel between steps ->
    /// result box. Must be called on Revit's API thread.
    /// </summary>
    internal static class WorkflowRunFlow
    {
        private static readonly WorkflowService Service = new WorkflowService();
        private static readonly RoutineDefaults Defaults = new RoutineDefaults(RoutineDefaults.DefaultPath());
        private const string Title = "BIMRadar Workflows";

        internal static void Run(UIApplication uiapp, string store, string id)
        {
            RecipeEntry entry;
            try { entry = Service.Get(id, store); }
            catch (RecipeException ex) { RoutineRunFlow.Info("Workflow not found", ex.Message); return; }
            if (entry == null || entry.Definition == null)
            {
                RoutineRunFlow.Info("Workflow cannot run", entry == null
                    ? "The workflow '" + id + "' is no longer in the " + store + " store. Open Manage… and press Refresh."
                    : "'" + id + "' is damaged: " + entry.Error);
                return;
            }
            Run(uiapp, entry.Definition, entry.Store, false, IntPtr.Zero);
        }

        /// <param name="recipe">The saved workflow, or for a test run the one being edited.</param>
        internal static void Run(UIApplication uiapp, RecipeDefinition recipe, string store, bool testRun, IntPtr owner)
        {
            if (uiapp.ActiveUIDocument == null)
            {
                RoutineRunFlow.Info("No project open", "Open a Revit project first; a workflow runs on the active model.");
                return;
            }
            if (owner == IntPtr.Zero) { owner = RoutineRunFlow.OwnerHandle(uiapp); }

            WorkflowPlan plan = Service.Prepare(recipe);
            if (!plan.Ok)
            {
                RoutineRunFlow.Info("\"" + recipe.Name + "\" cannot run", "Nothing was run.\n\n" + string.Join("\n", plan.Problems.ToArray()));
                return;
            }

            // 1. ask once
            Dictionary<string, object> answers = null;
            if (plan.Questions.Count > 0)
            {
                string key = "workflow:" + RoutineMenu.KeyOf(store, recipe.Id ?? "new");
                var ask = new RoutineEntry
                {
                    Store = store, Id = recipe.Id,
                    Definition = new RoutineDefinition
                    {
                        Id = recipe.Id, Name = recipe.Name, Description = recipe.Description, ModifiesModel = plan.ModifiesModel && !testRun,
                        Parameters = plan.Questions
                    }
                };
                var dialog = new ParameterDialog(owner, ask, Defaults.Load(key, plan.Questions), () => RoutineRunFlow.SelectedIds(uiapp));
                if (dialog.ShowDialog() != true) { return; }
                answers = dialog.Given;
                string problem = Defaults.Save(key, plan.Questions, dialog.Typed);
                if (problem != null) { Logger.Error("routines", "Remembering the answers of " + key + ": " + problem); }
            }

            // 2. one confirm box
            string risks = Risks(plan);
            if ((plan.ModifiesModel && !testRun) || risks.Length > 0)
            {
                if (!Confirm(plan, testRun, risks)) { return; }
            }

            // 3. run
            WorkflowService.WorkflowRun run;
            try { run = Service.Start(plan, answers, uiapp, testRun, RoutineRunSource.Ribbon, risks.Length > 0); }
            catch (WorkflowException ex) { RoutineRunFlow.Info("\"" + recipe.Name + "\" did not run", ex.Message); return; }

            try { new WorkflowProgressWindow(owner, run).ShowDialog(); }
            catch (Exception ex) { Logger.Error("routines", "Workflow window failed: " + ex); }
            finally { if (!run.Done) { run.Abort(); } }   // never leave the group open

            var outputs = new StepOutputs(StepOutputs.DefaultPath());
            foreach (WorkflowStepReport s in run.Report.Steps)
            {
                WorkflowStepPlan sp = plan.Steps[s.Number - 1];
                if (s.Status == WorkflowStepReport.Ran && sp.Routine != null)
                {
                    outputs.Remember(RoutineMenu.KeyOf(sp.Routine.Store, sp.Routine.Id), s.Data);
                }
            }
            Show(run.Report);
        }

        private static string Risks(WorkflowPlan plan)
        {
            var sb = new StringBuilder();
            foreach (WorkflowStepPlan s in plan.Steps)
            {
                if (s.Routine == null) { continue; }
                IList<DangerFinding> findings = DangerScan.Scan(s.Routine.Definition.Code);
                if (findings.Count > 0) { sb.Append(sb.Length > 0 ? "\n" : "").Append(s.Title).Append(":\n").Append(DangerScan.Describe(findings)); }
            }
            return sb.ToString();
        }

        private static bool Confirm(WorkflowPlan plan, bool testRun, string risks)
        {
            var td = new TaskDialog(Title);
            td.MainInstruction = testRun ? "Test run \"" + plan.Recipe.Name + "\"?"
                : plan.ModifiesModel ? "Run \"" + plan.Recipe.Name + "\" and change the model?" : "Run \"" + plan.Recipe.Name + "\"?";
            var sb = new StringBuilder();
            sb.Append(testRun
                ? "A test run executes every step and then rolls all changes back. Files a step writes are real."
                : plan.ModifiesModel
                    ? "The whole workflow is one undo step \"" + plan.UndoName + "\": one Ctrl+Z reverts all of it. If a step fails, nothing is kept."
                    : "These routines are read-only; the model is not changed.");
            sb.Append("\n\nSteps:");
            foreach (WorkflowStepPlan s in plan.Steps)
            {
                sb.Append("\n  ").Append(s.Number).Append(". ").Append(s.Name);
                if (!s.Enabled) { sb.Append(" (off)"); }
                else if (s.Routine.Definition.ModifiesModel) { sb.Append(" (changes the model)"); }
            }
            if (risks.Length > 0)
            {
                sb.Append("\n\nWARNING: the code does things that reach outside Revit or that BIMRadar cannot undo (this scan is best-effort, not a sandbox):\n").Append(risks);
                td.MainIcon = TaskDialogIcon.TaskDialogIconWarning;
            }
            td.MainContent = sb.ToString();
            td.CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel;
            td.DefaultButton = TaskDialogResult.Cancel;
            return td.Show() == TaskDialogResult.Ok;
        }

        private static void Show(WorkflowReport report)
        {
            WorkflowResultSummary r = WorkflowResultText.Summarize(report);
            var td = new TaskDialog(Title);
            td.MainInstruction = r.Headline;
            td.MainIcon = report.Status == WorkflowReport.Ok ? TaskDialogIcon.TaskDialogIconNone : TaskDialogIcon.TaskDialogIconWarning;
            td.MainContent = r.Body;
            if (r.FullOutput.Length > 0)
            {
                td.ExpandedContent = "Output:\n" + (r.FullOutput.Length > RoutineResultText.DefaultOutputChars
                    ? r.FullOutput.Substring(0, RoutineResultText.DefaultOutputChars) + "\n… (use Copy output)"
                    : r.FullOutput);
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Copy output to the clipboard");
            }
            td.CommonButtons = TaskDialogCommonButtons.Close;
            td.DefaultButton = TaskDialogResult.Close;
            if (td.Show() == TaskDialogResult.CommandLink1)
            {
                try { Clipboard.SetText(r.FullOutput); }
                catch (Exception ex) { RoutineRunFlow.Info("Copy failed", "The output could not be copied: " + ex.Message); }
            }
        }
    }

    /// <summary>
    /// "Step 2 of 4" with a Cancel button. Modal, so Revit stays blocked while the group is open. Each step is posted at
    /// Background priority: the label is painted and a click on Cancel is handled between two steps.
    /// </summary>
    internal sealed class WorkflowProgressWindow : Window
    {
        private readonly WorkflowService.WorkflowRun _run;
        private readonly TextBlock _text = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 40 };
        private readonly Button _cancel = UiTheme.MakeButton("Cancel", false, 84);

        internal WorkflowProgressWindow(IntPtr owner, WorkflowService.WorkflowRun run)
        {
            _run = run;
            UiTheme.StyleWindow(this, owner, run.Report.Name);
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(_text);
            _cancel.HorizontalAlignment = HorizontalAlignment.Right;
            _cancel.ToolTip = "Stops after the running step and rolls everything back";
            _cancel.Click += (s, e) => Cancel();
            root.Children.Add(_cancel);
            Content = root;
            Loaded += (s, e) => Advance();
            Closing += (s, e) =>
            {
                if (!_run.Done) { Cancel(); e.Cancel = true; }
            };
        }

        private void Cancel()
        {
            _run.Cancel();
            _cancel.IsEnabled = false;
            _text.Text = "Cancelling: everything will be rolled back…";
        }

        private void Advance()
        {
            var next = _run.NextStep;
            if (next != null && _cancel.IsEnabled) { _text.Text = "Step " + next.Number + " of " + _run.Report.Steps.Count + ": " + next.Name; }
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                try { _run.RunNext(); }
                catch (Exception ex)
                {
                    // An exception that leaves a dispatcher callback would take Revit down.
                    Logger.Error("routines", "Workflow step failed unexpectedly: " + ex);
                    try { _run.Abort(); } catch (Exception again) { Logger.Error("routines", "Rolling the workflow back failed: " + again.Message); }
                    Close();
                    return;
                }
                if (_run.Done) { Close(); }
                else { Advance(); }
            }));
        }
    }
}
