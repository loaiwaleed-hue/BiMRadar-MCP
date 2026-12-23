using System;
using System.Windows.Forms;
using Autodesk.Navisworks.Api.Plugins;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>Loaded by Navisworks at start-up: starts the listener, stops it on unload.</summary>
    [Plugin("BIMRadar.Mcp.AutoStart", "BIMR", DisplayName = "BIMRadar MCP")]
    public sealed class AutoStartPlugin : EventWatcherPlugin
    {
        public override void OnLoaded()
        {
            try { Host.Start(); }
            catch (Exception ex) { Logger.Error("nw", "Auto-start failed: " + ex); }
        }

        public override void OnUnloading()
        {
            try { Host.Stop(); }
            catch (Exception ex) { Logger.Error("nw", "Unload failed: " + ex); }
        }
    }

    /// <summary>
    /// The BIMRadar ribbon tab: the Clashes button (shows and hides the panel), and panel MCP with Start, Stop and Status. The layout is Ribbon\BIMRadar.Mcp.xaml; its tab and
    /// button ids must match the ids below (docs/decisions/N1f-ribbon.md). Icon paths are relative to this DLL's folder.
    /// CanExecuteCommand is not overridden: the three buttons are always available (docs/verification/N1f.md).
    /// </summary>
    [Plugin("BIMRadar.Mcp.Ribbon", "BIMR", DisplayName = "BIMRadar MCP")]
    [RibbonLayout("BIMRadar.Mcp.xaml")]
    [RibbonTab(TabId, DisplayName = "BIMRadar")]
    [Command(ClashesId, DisplayName = "Clashes", Icon = @"Images\clashes16.png", LargeIcon = @"Images\clashes32.png",
        ToolTip = "Show or hide the Clashes panel")]
    [Command(StartId, DisplayName = "Start", Icon = @"Images\start16.png", LargeIcon = @"Images\start32.png",
        ToolTip = "Start the BIMRadar MCP listener")]
    [Command(StopId, DisplayName = "Stop", Icon = @"Images\stop16.png", LargeIcon = @"Images\stop32.png",
        ToolTip = "Stop the BIMRadar MCP listener")]
    [Command(StatusId, DisplayName = "Status", Icon = @"Images\status16.png", LargeIcon = @"Images\status32.png",
        ToolTip = "Show the BIMRadar MCP listener status")]
    public sealed class RibbonCommands : CommandHandlerPlugin
    {
        private const string TabId = "ID_BIMRadarTab";
        private const string ClashesId = "ID_BIMRadarClashes";
        private const string StartId = "ID_BIMRadarStart";
        private const string StopId = "ID_BIMRadarStop";
        private const string StatusId = "ID_BIMRadarStatus";

        public override int ExecuteCommand(string commandId, params string[] parameters)
        {
            try
            {
                string message;
                switch (commandId)
                {
                    case ClashesId: Viewer.ClashPanePlugin.Toggle(); return 0;
                    case StartId: message = Host.Start(); break;
                    case StopId: message = Host.Stop(); break;
                    case StatusId: message = Host.Status(); break;
                    default: return 0;
                }
                MessageBox.Show(message, "BIMRadar MCP");
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Ribbon command " + commandId + " failed: " + ex);
                MessageBox.Show("BIMRadar MCP: " + ex.Message, "BIMRadar MCP");
            }
            return 0;
        }
    }
}
