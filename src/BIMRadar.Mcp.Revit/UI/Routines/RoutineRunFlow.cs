using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// What happens when a person picks a routine from the dropdown (or presses Run in Manage), with no AI and no MCP listener involved:
    /// parameter dialog (only when the routine has parameters) -> confirm box (when it changes the model, or when the best-effort scan found risky calls)
    /// -> <see cref="RoutineService.Run(string, IDictionary{string, object}, UIApplication, RoutineRunOptions)"/> with Source=Ribbon -> result dialog.
    /// Must be called on Revit's API thread (a ribbon command or an ExternalEvent handler).
    /// </summary>
    internal static class RoutineRunFlow
    {
        private static readonly RoutineService Service = new RoutineService();
        private static readonly RoutineDefaults Defaults = new RoutineDefaults(RoutineDefaults.DefaultPath());
        private const string Title = "BIMRadar Routines";

        internal static void Run(UIApplication uiapp, string store, string id)
        {
            Run(uiapp, store, id, IntPtr.Zero);
        }

        /// <param name="owner">Window the dialogs belong to (Manage passes its own handle); zero = Revit's main window.</param>
        internal static void Run(UIApplication uiapp, string store, string id, IntPtr owner)
        {
            RoutineEntry entry;
            try { entry = Service.Get(id, store); }
            catch (RoutineException ex) { Info("Routine not found", ex.Message); return; }
            if (entry == null) { Info("Routine not found", "The routine '" + id + "' is no longer in the " + store + " store. Open Manage… and press Refresh."); return; }
            Run(uiapp, entry, owner);
        }

        internal static void Run(UIApplication uiapp, RoutineEntry entry, IntPtr owner)
        {
            if (entry == null || !entry.IsValid)
            {
                Info("Routine cannot run", entry == null ? "No routine." : "'" + entry.Id + "' is damaged: " + entry.Error);
                return;
            }
            if (uiapp.ActiveUIDocument == null)
            {
                Info("No project open", "Open a Revit project first; a routine runs on the active model.");
                return;
            }

            RoutineDefinition def = entry.Definition;
            if (owner == IntPtr.Zero) { owner = OwnerHandle(uiapp); }
            string key = RoutineMenu.KeyOf(entry.Store, entry.Id);

            // 1. parameters
            Dictionary<string, object> values = null;
            if (def.Parameters.Count > 0)
            {
                Dictionary<string, object> saved = Defaults.Load(key, def.Parameters);
                var dialog = new ParameterDialog(owner, entry, saved, () => SelectedIds(uiapp));
                if (dialog.ShowDialog() != true) { return; }
                values = dialog.Given;
                string problem = Defaults.Save(key, def.Parameters, dialog.Typed);
                if (problem != null) { Logger.Error("routines", "Remembering the values of " + key + ": " + problem); }
            }

            // 2. confirm: a model-changing routine always asks; a risky one asks even when it is read-only
            IList<DangerFinding> findings = DangerScan.Scan(def.Code);
            if (def.ModifiesModel || findings.Count > 0)
            {
                if (!Confirm(def, entry.Store, values, findings)) { return; }
            }

            // 3. run, through the same engine and rules as run_routine, except that the settings gates (which limit what an AI may do) are not asked
            var options = new RoutineRunOptions
            {
                Store = entry.Store,
                DryRun = false,
                AcknowledgeRisks = findings.Count > 0,   // the person has just seen the list in the confirm box
                Source = RoutineRunSource.Ribbon
            };
            RoutineRunResult result;
            Cursor before = Mouse.OverrideCursor;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                result = Service.Run(entry.Id, values, uiapp, options);
            }
            finally { Mouse.OverrideCursor = before; }

            // The workflow builder offers these names for "From step N". Names only, never values.
            if (result.Ok) { new StepOutputs(StepOutputs.DefaultPath()).Remember(key, result.Data); }
            ShowResult(def.Name, result);
        }

        // ------------------------------------------------------------------ confirm

        private static bool Confirm(RoutineDefinition def, string store, Dictionary<string, object> values, IList<DangerFinding> findings)
        {
            var td = new TaskDialog(Title);
            td.MainInstruction = def.ModifiesModel ? "Run \"" + def.Name + "\" and change the model?" : "Run \"" + def.Name + "\"?";
            var sb = new StringBuilder();
            if (def.ModifiesModel)
            {
                sb.Append("This routine changes the model. It is one undo step named \"BIMRadar: ").Append(def.Name).Append("\": one Ctrl+Z reverts all of it.");
            }
            else
            {
                sb.Append("This routine is read-only; it does not change the model.");
            }
            if (values != null && values.Count > 0)
            {
                sb.Append("\n\nValues:");
                foreach (KeyValuePair<string, object> kv in values)
                {
                    string text = Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                    sb.Append("\n  ").Append(kv.Key).Append(" = ").Append(text.Length > 80 ? text.Substring(0, 80) + "…" : text);
                }
            }
            if (findings.Count > 0)
            {
                sb.Append("\n\nWARNING: the code does things that reach outside Revit or that BIMRadar cannot undo (this scan is best-effort, not a sandbox):\n").Append(DangerScan.Describe(findings));
                td.MainIcon = TaskDialogIcon.TaskDialogIconWarning;
            }
            td.MainContent = sb.ToString();
            td.CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel;
            td.DefaultButton = TaskDialogResult.Cancel;
            return td.Show() == TaskDialogResult.Ok;
        }

        // ------------------------------------------------------------------ result

        internal static void ShowResult(string name, RoutineRunResult result)
        {
            RoutineResultSummary r = RoutineResultText.Summarize(name, result.Ok, result.Error, result.Data, RoutineResultText.DefaultOutputChars);
            var td = new TaskDialog(Title);
            td.MainInstruction = r.Headline;
            td.MainIcon = r.Ok ? TaskDialogIcon.TaskDialogIconNone : TaskDialogIcon.TaskDialogIconWarning;

            var content = new StringBuilder();
            if (!r.Ok)
            {
                content.Append(r.Error);
                content.Append("\n\nNothing was changed: a failed routine is rolled back completely.");
            }
            else
            {
                if (r.Counts.Length > 0) { content.Append("Model: ").Append(r.Counts).Append('.'); }
                if (r.Note.Length > 0) { content.Append(content.Length > 0 ? "\n" : "").Append(r.Note); }
                if (r.Value.Length > 0) { content.Append(content.Length > 0 ? "\n\n" : "").Append("Result: ").Append(r.Value); }
            }
            td.MainContent = content.ToString();

            if (r.FullOutput.Length > 0)
            {
                td.ExpandedContent = "Output:\n" + r.Output;
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Copy output to the clipboard");
            }
            td.CommonButtons = TaskDialogCommonButtons.Close;
            td.DefaultButton = TaskDialogResult.Close;
            TaskDialogResult shown = td.Show();
            if (shown == TaskDialogResult.CommandLink1)
            {
                try { Clipboard.SetText(r.FullOutput); }
                catch (Exception ex) { Info("Copy failed", "The output could not be copied: " + ex.Message); }
            }
        }

        // ------------------------------------------------------------------ helpers

        internal static void Info(string heading, string text)
        {
            var td = new TaskDialog(Title);
            td.MainInstruction = heading;
            td.MainContent = text;
            td.CommonButtons = TaskDialogCommonButtons.Close;
            td.Show();
        }

        internal static IntPtr OwnerHandle(UIApplication uiapp)
        {
            try { return uiapp.MainWindowHandle; }
            catch (Exception) { return IntPtr.Zero; }
        }

        internal static IList<long> SelectedIds(UIApplication uiapp)
        {
            var list = new List<long>();
            UIDocument uidoc = uiapp.ActiveUIDocument;
            if (uidoc == null) { return list; }
            foreach (ElementId id in uidoc.Selection.GetElementIds()) { list.Add(ElementResolver.ValueOf(id)); }
            list.Sort();
            return list;
        }
    }
}
