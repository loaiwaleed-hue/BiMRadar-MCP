using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.RoutineUi;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Shared.Pins;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Revit.PinUi
{
    /// <summary>Saving and removing a pin, with the ribbon redraw and the audit line. A person's own actions, so no settings switch is asked.</summary>
    internal static class PinActions
    {
        /// <summary>Null when saved; <paramref name="note"/> says when the button will only show after a restart.</summary>
        internal static string Put(UIApplication uiapp, Pin pin, out string note)
        {
            note = null;
            Pin saved;
            string problem = PinsRibbon.Store.Put(pin, PinsRibbon.Session.UsedSlots, out saved);   // an edit keeps its own slot
            if (problem != null) { return problem; }
            note = PinsRibbon.Apply(uiapp);
            Audit(uiapp, "pin", saved);
            return null;
        }

        /// <summary>Null when done.</summary>
        internal static string Remove(UIApplication uiapp, Pin pin)
        {
            string problem = PinsRibbon.Store.Remove(pin.Key);
            if (problem != null) { return problem; }
            PinsRibbon.Apply(uiapp);
            Audit(uiapp, "unpin", pin);
            return null;
        }

        private static void Audit(UIApplication uiapp, string action, Pin pin)
        {
            try
            {
                var args = new Dictionary<string, object>
                {
                    { "action", action }, { "source", "ribbon" }, { "kind", pin.Kind }, { "routine_id", pin.Id }, { "store", pin.Store }
                };
                string model = uiapp.ActiveUIDocument != null ? uiapp.ActiveUIDocument.Document.Title : "(no document)";
                SafetyService.Audit(model, "manage_routines", args, false, "saved", action + " " + pin.Kind + " " + pin.Store + "/" + pin.Id, null);
            }
            catch (Exception ex) { Logger.Error("pins", "Audit of " + action + " failed: " + ex.Message); }
        }
    }

    /// <summary>What a click on a pinned button does, for both routes: the same run flow as the dropdown. API thread; no AI, no listener.</summary>
    internal static class PinLauncher
    {
        private static readonly RoutineService Routines = new RoutineService();
        private static readonly WorkflowService Workflows = new WorkflowService();

        internal static Result Run(UIApplication uiapp, int slot)
        {
            try
            {
                Pin pin = PinsRibbon.Session.TargetOf(slot);
                if (pin == null)
                {
                    RoutineRunFlow.Info("This button was unpinned", "It disappears when Revit is restarted.");
                    return Result.Succeeded;
                }
                if (pin.Kind == Pin.Workflow) { RunWorkflow(uiapp, pin); }
                else { RunRoutine(uiapp, pin); }
            }
            catch (Exception ex)
            {
                Logger.Error("pins", "Pinned button " + slot + " failed: " + ex);
                RoutineRunFlow.Info("The button could not be started", ex.GetType().Name + ": " + ex.Message);
            }
            return Result.Succeeded;
        }

        private static void RunRoutine(UIApplication uiapp, Pin pin)
        {
            RoutineEntry entry = null;
            string why = null;
            try { entry = Routines.Get(pin.Id, pin.Store); }
            catch (RoutineException ex) { why = ex.Message; }
            if (entry == null) { Gone(uiapp, pin, "The routine behind \"" + pin.Name + "\" was not found", why); return; }
            if (!entry.IsValid) { Gone(uiapp, pin, "The routine behind \"" + pin.Name + "\" is damaged", entry.Error); return; }
            RoutineRunFlow.Run(uiapp, entry, IntPtr.Zero);
        }

        private static void RunWorkflow(UIApplication uiapp, Pin pin)
        {
            RecipeEntry entry = null;
            string why = null;
            try { entry = Workflows.Get(pin.Id, pin.Store); }
            catch (RecipeException ex) { why = ex.Message; }
            if (entry == null) { Gone(uiapp, pin, "The workflow behind \"" + pin.Name + "\" was not found", why); return; }
            if (entry.Definition == null) { Gone(uiapp, pin, "The workflow behind \"" + pin.Name + "\" is damaged", entry.Error); return; }
            if (!StepData.IsWorkflow(entry.Definition)) { Gone(uiapp, pin, "\"" + pin.Name + "\" cannot run here", "It now has steps that only Claude can run."); return; }
            WorkflowRunFlow.Run(uiapp, entry.Definition, entry.Store, false, IntPtr.Zero);
        }

        private static void Gone(UIApplication uiapp, Pin pin, string heading, string why)
        {
            var td = new TaskDialog("BIMRadar");
            td.MainInstruction = heading;
            td.MainContent = "Nothing was run." + (string.IsNullOrEmpty(why) ? "" : "\n\n" + why)
                + (pin.Store == RoutineStore.Team ? "\n\nIt is a team item: check that the team folder can be reached." : "");
            td.MainIcon = TaskDialogIcon.TaskDialogIconWarning;
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Unpin this button");
            td.CommonButtons = TaskDialogCommonButtons.Close;
            td.DefaultButton = TaskDialogResult.Close;
            if (td.Show() != TaskDialogResult.CommandLink1) { return; }
            string problem = PinActions.Remove(uiapp, pin);
            if (problem != null) { RoutineRunFlow.Info("Not unpinned", problem); }
        }
    }
}
