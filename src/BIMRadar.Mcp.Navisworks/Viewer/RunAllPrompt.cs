using System;
using System.Drawing;
using System.Windows.Forms;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>One line and two buttons before "Run all". Closing the window runs nothing.</summary>
    internal static class RunAllPrompt
    {
        /// <summary>Null = nothing to run; true = only the new and changed tests.</summary>
        internal static bool? Ask(string line, bool anyNewOrChanged, bool anyUpToDate)
        {
            using (var form = new Form
            {
                Text = "BIMRadar Clashes", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12), Font = PanelTheme.Body
            })
            {
                var rows = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                var all = new Button { Text = "Run all", AutoSize = true, DialogResult = DialogResult.No };
                var some = new Button { Text = "Only new and changed", AutoSize = true, DialogResult = DialogResult.Yes, Enabled = anyNewOrChanged };
                buttons.Controls.Add(all);
                buttons.Controls.Add(some);
                rows.Controls.Add(new Label { Text = line, AutoSize = true, Margin = new Padding(3, 3, 3, 12) });
                rows.Controls.Add(buttons);
                form.Controls.Add(rows);
                Button preferred = anyNewOrChanged && anyUpToDate ? some : all;
                form.AcceptButton = preferred;
                form.Shown += (s, e) => preferred.Focus();
                form.KeyPreview = true;
                form.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { form.DialogResult = DialogResult.Cancel; } };
                DialogResult answer = form.ShowDialog();
                return answer == DialogResult.Yes ? true : answer == DialogResult.No ? false : (bool?)null;
            }
        }
    }
}
