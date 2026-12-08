using System;
using System.Linq;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Commands;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>Creates the BIMRadar tab / MCP panel / Status button, reusing anything another loader made.</summary>
    internal static class RibbonBuilder
    {
        internal const string TabName = "BIMRadar";
        internal const string PanelName = "MCP";
        internal const string StatusButtonName = "BIMRadar.Mcp.Status";

        internal static void EnsureMcpPanel(UIControlledApplication app, string dllPath)
        {
            // Tab: CreateRibbonTab throws ArgumentException when a tab with that name already exists
            // (another BIMRadar tool, or the pyRevit route). That is fine: reuse it.
            try
            {
                app.CreateRibbonTab(TabName);
                Logger.Info(Host.RouteAddin, "Ribbon tab '" + TabName + "' created.");
            }
            catch (Exception ex)
            {
                Logger.Info(Host.RouteAddin, "Ribbon tab '" + TabName + "' already exists (" + ex.GetType().Name + "); reusing it.");
            }

            RibbonPanel panel = null;
            try
            {
                panel = app.GetRibbonPanels(TabName).FirstOrDefault(p => p.Name == PanelName || p.Title == PanelName);
            }
            catch (Exception ex)
            {
                Logger.Error(Host.RouteAddin, "GetRibbonPanels failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            if (panel == null)
            {
                panel = app.CreateRibbonPanel(TabName, PanelName);
                Logger.Info(Host.RouteAddin, "Ribbon panel '" + PanelName + "' created.");
            }
            else
            {
                Logger.Info(Host.RouteAddin, "Ribbon panel '" + PanelName + "' already exists; reusing it.");
            }

            bool hasStatus = panel.GetItems().Any(i => i.Name == StatusButtonName || i.ItemText == "Status");
            if (hasStatus)
            {
                Logger.Info(Host.RouteAddin, "Status button already present; not adding a duplicate.");
                return;
            }

            var data = new PushButtonData(StatusButtonName, "Status", dllPath, typeof(StatusCommand).FullName);
            data.ToolTip = "Shows how BIMRadar MCP was loaded and whether its ExternalEvent works.";
            panel.AddItem(data);
            Logger.Info(Host.RouteAddin, "Status button added.");
        }
    }
}
