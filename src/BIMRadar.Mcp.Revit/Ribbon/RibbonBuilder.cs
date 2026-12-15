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
        internal const string StartButtonName = "BIMRadar.Mcp.Start";
        internal const string StopButtonName = "BIMRadar.Mcp.Stop";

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

            // Order: Start, Stop, Status. Each button is only added when the panel does not have one yet.
            AddButton(panel, StartButtonName, "Start", typeof(StartCommand), dllPath,
                "Starts the BIMRadar MCP listener (pipe + discovery file).", "plug32.png", "plug16.png");
            AddButton(panel, StopButtonName, "Stop", typeof(StopCommand), dllPath,
                "Stops the BIMRadar MCP listener and removes its discovery file.", "stop32.png", "stop16.png");
            AddButton(panel, StatusButtonName, "Status", typeof(StatusCommand), dllPath,
                "Shows how BIMRadar MCP was loaded, the pipe name and request counters.", "plug32.png", "plug16.png");

            // The single Routines dropdown (T10): created last so it sits after Start, Stop and Status. It works without the listener, so it is not tied to the buttons above.
            RoutinesRibbon.AttachAddin(app, panel, dllPath);
        }

        private static void AddButton(RibbonPanel panel, string id, string text, Type command, string dllPath,
            string tooltip, string largeIcon, string smallIcon)
        {
            bool exists = panel.GetItems().Any(i => i.Name == id || i.ItemText == text);
            if (exists)
            {
                Logger.Info(Host.RouteAddin, text + " button already present; not adding a duplicate.");
                return;
            }

            var data = new PushButtonData(id, text, dllPath, command.FullName);
            data.ToolTip = tooltip;
            var large = LoadIcon(largeIcon);
            var small = LoadIcon(smallIcon);
            if (large != null) { data.LargeImage = large; }
            if (small != null) { data.Image = small; }
            panel.AddItem(data);
            Logger.Info(Host.RouteAddin, text + " button added.");
        }

        /// <summary>Loads an embedded PNG as a frozen BitmapImage; returns null (and logs) if it cannot be read.</summary>
        internal static BitmapImage LoadIcon(string fileName)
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
