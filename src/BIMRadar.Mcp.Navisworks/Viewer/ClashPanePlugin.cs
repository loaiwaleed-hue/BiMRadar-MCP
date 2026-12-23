using System.Reflection;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using Autodesk.Navisworks.Api.Plugins;
using Application = Autodesk.Navisworks.Api.Application; // WinForms has an Application too

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The dockable Clashes panel (docs/decisions/N3-clash-viewer.md). Loads in Simulate too.</summary>
    [Plugin(PluginName, DeveloperId, DisplayName = "BIMRadar Clashes", ToolTip = "Clash results as a short list of problems")]
    [DockPanePlugin(340, 640, FixedSize = false)]
    public sealed class ClashPanePlugin : DockPanePlugin
    {
        private const string PluginName = "BIMRadar.Mcp.Clashes";
        private const string DeveloperId = "BIMR";

        public override Control CreateControlPane()
        {
            var panel = new ClashPanel(this) { Dock = DockStyle.Fill };
            panel.CreateControl();
            return panel;
        }

        public override void DestroyControlPane(Control pane)
        {
            var panel = pane as ClashPanel;
            if (panel != null) { panel.Shutdown(); }
            pane.Dispose();
        }

        /// <summary>
        /// Shows or hides the panel (the ribbon button). The host members are called by name: their exact
        /// signatures are not verified (docs/verification/N3.md).
        /// </summary>
        internal static void Toggle()
        {
            object plugins = typeof(Application).GetProperty("Plugins", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
            object record = LooseCall.Invoke(plugins, "FindPlugin", PluginName + "." + DeveloperId);
            if (record == null) { throw new System.InvalidOperationException("Navisworks did not register the Clashes panel."); }
            if (LooseCall.Get(record, "LoadedPlugin") == null) { LooseCall.Invoke(record, "LoadPlugin"); }
            object pane = LooseCall.Get(record, "LoadedPlugin");
            LooseCall.Set(pane, "Visible", !(bool)LooseCall.Get(pane, "Visible"));
        }
    }
}
