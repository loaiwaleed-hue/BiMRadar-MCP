using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;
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
            var large = LoadIcon("plug32.png");
            var small = LoadIcon("plug16.png");
            if (large != null) { data.LargeImage = large; }
            if (small != null) { data.Image = small; }
            panel.AddItem(data);
            Logger.Info(Host.RouteAddin, "Status button added.");
        }

        /// <summary>Loads an embedded PNG as a frozen BitmapImage; returns null (and logs) if it cannot be read.</summary>
        private static BitmapImage LoadIcon(string fileName)
        {
            try
            {
                string resource = "BIMRadar.Mcp.Revit.Resources." + fileName;
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
                {
                    if (stream == null)
                    {
                        Logger.Error(Host.RouteAddin, "Icon resource not found: " + resource);
                        return null;
                    }
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad; // read fully so the stream can be disposed
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception ex)
            {
                Logger.Error(Host.RouteAddin, "Icon load failed (" + fileName + "): " + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }
    }
}
