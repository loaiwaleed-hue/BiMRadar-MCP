using System;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// What a click on the Routines dropdown does, for both delivery routes: the add-in's slot command classes call these, and so does the pyRevit-route dropdown.
    /// Everything here runs on Revit's API thread and never needs the MCP listener, Claude or any network.
    /// </summary>
    internal static class RoutineLauncher
    {
        /// <summary>Runs the routine the dropdown shows in row <paramref name="slot"/> right now (looked up at click time, so a stale row never runs a different routine than its label says without the confirm box naming it).</summary>
        internal static Result RunSlot(UIApplication uiapp, int slot)
        {
            try
            {
                RoutineMenu menu = RoutinesRibbon.CurrentMenu;
                MenuSlot s = menu.At(slot);
                if (s == null || !s.IsRunnable)
                {
                    RoutineRunFlow.Info("This item is empty", "The routine list changed after the ribbon was drawn. Open Manage… and press Refresh.");
                    RoutinesRibbon.RefreshNow();
                    return Result.Succeeded;
                }
                if (s.IsWorkflow) { WorkflowRunFlow.Run(uiapp, s.Store, s.Id); }
                else { RoutineRunFlow.Run(uiapp, s.Store, s.Id); }
            }
            catch (Exception ex)
            {
                Logger.Error("routines", "Routine slot " + slot + " failed: " + ex);
                RoutineRunFlow.Info("The routine could not be started", ex.GetType().Name + ": " + ex.Message);
            }
            return Result.Succeeded;
        }

        /// <summary>Opens the Manage window (modal) and brings the dropdown up to date afterwards.</summary>
        internal static Result OpenManage(UIApplication uiapp)
        {
            try
            {
                ManageWindow.ShowModal(uiapp);
            }
            catch (Exception ex)
            {
                Logger.Error("routines", "Manage window failed: " + ex);
                RoutineRunFlow.Info("Manage could not be opened", ex.GetType().Name + ": " + ex.Message);
            }
            return Result.Succeeded;
        }
    }
}
