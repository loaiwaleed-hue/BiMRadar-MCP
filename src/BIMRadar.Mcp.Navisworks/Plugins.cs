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

    [Plugin("BIMRadar.Mcp.Start", "BIMR", DisplayName = "BIMRadar MCP Start", ToolTip = "Start the BIMRadar MCP listener")]
    [AddInPlugin(AddInLocation.AddIn)]
    public sealed class StartCommand : AddInPlugin
    {
        public override int Execute(params string[] parameters)
        {
            MessageBox.Show(Host.Start(), "BIMRadar MCP");
            return 0;
        }
    }

    [Plugin("BIMRadar.Mcp.Stop", "BIMR", DisplayName = "BIMRadar MCP Stop", ToolTip = "Stop the BIMRadar MCP listener")]
    [AddInPlugin(AddInLocation.AddIn)]
    public sealed class StopCommand : AddInPlugin
    {
        public override int Execute(params string[] parameters)
        {
            MessageBox.Show(Host.Stop(), "BIMRadar MCP");
            return 0;
        }
    }

    [Plugin("BIMRadar.Mcp.Status", "BIMR", DisplayName = "BIMRadar MCP Status", ToolTip = "Show the BIMRadar MCP listener status")]
    [AddInPlugin(AddInLocation.AddIn)]
    public sealed class StatusCommand : AddInPlugin
    {
        public override int Execute(params string[] parameters)
        {
            MessageBox.Show(Host.Status(), "BIMRadar MCP");
            return 0;
        }
    }
}
