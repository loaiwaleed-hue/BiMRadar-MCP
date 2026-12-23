using System.Drawing;
using System.Windows.Forms;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>One question, one text box, OK and Cancel.</summary>
    internal static class TextPrompt
    {
        /// <summary>The text typed, or null when cancelled.</summary>
        internal static string Ask(string title, string question, int maxLength)
        {
            using (var form = new Form())
            {
                float scale;
                using (Graphics g = form.CreateGraphics()) { scale = g.DpiX / 96f; }
                form.Text = title;
                form.Font = PanelTheme.Body;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ClientSize = new Size((int)(360 * scale), (int)(124 * scale));
                var label = new Label { Text = question, AutoSize = false };
                label.SetBounds((int)(12 * scale), (int)(12 * scale), (int)(336 * scale), (int)(36 * scale));
                var box = new TextBox { MaxLength = maxLength };
                box.SetBounds((int)(12 * scale), (int)(52 * scale), (int)(336 * scale), (int)(26 * scale));
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
                ok.SetBounds((int)(180 * scale), (int)(86 * scale), (int)(80 * scale), (int)(28 * scale));
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
                cancel.SetBounds((int)(268 * scale), (int)(86 * scale), (int)(80 * scale), (int)(28 * scale));
                form.Controls.Add(label);
                form.Controls.Add(box);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                return form.ShowDialog() == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
