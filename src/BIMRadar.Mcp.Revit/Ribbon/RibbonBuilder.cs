using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Commands;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>Creates the BIMRadar tab / MCP panel with its buttons (Start, Stop, and Status above Settings), reusing anything another loader made.</summary>
    internal static class RibbonBuilder
    {
        internal const string TabName = "BIMRadar";
        internal const string PanelName = "MCP";
        internal const string StatusButtonName = "BIMRadar.Mcp.Status";
        internal const string StartButtonName = "BIMRadar.Mcp.Start";
        internal const string StopButtonName = "BIMRadar.Mcp.Stop";
        internal const string SettingsButtonName = "BIMRadar.Mcp.Settings";
        internal const string ClashesButtonName = "BIMRadar.Mcp.Clashes";
        internal const string CompareButtonName = "BIMRadar.Mcp.Compare";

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

            // Order: Start, Stop, then Status above Settings (two small buttons in one column). Each button is only added when the panel does not have one yet.
            AddButton(panel, StartButtonName, "Start", typeof(StartCommand), dllPath,
                "Starts the BIMRadar MCP listener (pipe + discovery file).", "plug32.png", "plug16.png");
            AddButton(panel, StopButtonName, "Stop", typeof(StopCommand), dllPath,
                "Stops the BIMRadar MCP listener and removes its discovery file.", "stop32.png", "stop16.png");
            AddStatusAndSettings(panel, dllPath);

            AddButton(panel, ClashesButtonName, "Clashes", typeof(ClashesCommand), dllPath,
                "The open clashes of this model as cards, saved by the Clashes panel in Navisworks. Click one to see it in a clear 3D view.", "clashes32.png", "clashes16.png");

            AddButton(panel, CompareButtonName, "Compare", typeof(CompareCommand), dllPath,
                "What was added, changed and deleted since an older copy or a saved snapshot, coloured in a 3D view.", "clashes32.png", "clashes16.png");

            // The single Routines dropdown (T10): created last so it sits after the buttons above. It works without the listener, so it is not tied to the buttons above.
            RoutinesRibbon.AttachAddin(app, panel, dllPath);
            // The person's pinned buttons (T13), in their own panels after MCP.
            PinsRibbon.AttachAddin(app, dllPath);
        }

        private static void AddStatusAndSettings(RibbonPanel panel, string dllPath)
        {
            const string statusTip = "Shows how BIMRadar MCP was loaded, the pipe name and request counters.";
            const string settingsTip = "Turn on or off what Claude may do (change the model, delete, run code, overwrite export files) and set the team routines folder.";

            // A stack needs both buttons to be new; if one of them is already there, the other is added on its own.
            if (!HasButton(panel, StatusButtonName, "Status") && !HasButton(panel, SettingsButtonName, "Settings"))
            {
                PushButtonData status = ButtonData(StatusButtonName, "Status", typeof(StatusCommand), dllPath, statusTip, "plug32.png", "plug16.png");
                PushButtonData settings = ButtonData(SettingsButtonName, "Settings", typeof(SettingsCommand), dllPath, settingsTip, "settings32.png", "settings16.png");
                panel.AddStackedItems(status, settings);
                Logger.Info(Host.RouteAddin, "Status and Settings buttons added.");
                return;
            }
            AddButton(panel, StatusButtonName, "Status", typeof(StatusCommand), dllPath, statusTip, "plug32.png", "plug16.png");
            AddButton(panel, SettingsButtonName, "Settings", typeof(SettingsCommand), dllPath, settingsTip, "settings32.png", "settings16.png");
        }

        private static bool HasButton(RibbonPanel panel, string id, string text)
        {
            return panel.GetItems().Any(i => i.Name == id || i.ItemText == text);
        }

        private static void AddButton(RibbonPanel panel, string id, string text, Type command, string dllPath,
            string tooltip, string largeIcon, string smallIcon)
        {
            if (HasButton(panel, id, text))
            {
                Logger.Info(Host.RouteAddin, text + " button already present; not adding a duplicate.");
                return;
            }

            panel.AddItem(ButtonData(id, text, command, dllPath, tooltip, largeIcon, smallIcon));
            Logger.Info(Host.RouteAddin, text + " button added.");
        }

        private static PushButtonData ButtonData(string id, string text, Type command, string dllPath,
            string tooltip, string largeIcon, string smallIcon)
        {
            var data = new PushButtonData(id, text, dllPath, command.FullName);
            data.ToolTip = tooltip;
            var large = LoadIcon(largeIcon);
            var small = LoadIcon(smallIcon);
            if (large != null) { data.LargeImage = large; }
            if (small != null) { data.Image = small; }
            return data;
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
