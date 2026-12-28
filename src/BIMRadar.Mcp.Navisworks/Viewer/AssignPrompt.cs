using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>Who to assign to: pick or type a name; an empty box clears.</summary>
    internal static class AssignPrompt
    {
        /// <summary>
        /// The name, or null when cancelled. <paramref name="remove"/> takes a name off the list and returns a problem
        /// or null; what was removed here is added to <paramref name="removed"/>.
        /// </summary>
        internal static string Ask(string question, string value, IList<string> names, IList<string> removable,
            Func<string, string> remove, ICollection<string> removed)
        {
            var saved = new HashSet<string>(removable, StringComparer.OrdinalIgnoreCase);
            using (var form = new Form())
            {
                float scale;
                using (Graphics g = form.CreateGraphics()) { scale = g.DpiX / 96f; }
                Func<int, int> px = v => (int)Math.Round(v * scale);
                form.Text = "Assign";
                form.Font = PanelTheme.Body;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ClientSize = new Size(px(360), px(148));
                var label = new Label { Text = question, AutoSize = false };
                label.SetBounds(px(12), px(12), px(336), px(36));
                var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, MaxLength = AssignNameList.MaxName };
                foreach (string name in names) { box.Items.Add(name); }
                box.Text = value;
                box.SetBounds(px(12), px(52), px(336), px(26));
                var note = new Label { Text = "Leave empty to clear.", AutoSize = false, AutoEllipsis = true };
                note.SetBounds(px(12), px(82), px(336), px(20));
                var drop = new Button { Text = "Remove from list", Enabled = saved.Contains(value.Trim()) };
                drop.SetBounds(px(12), px(110), px(130), px(28));
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
                ok.SetBounds(px(180), px(110), px(80), px(28));
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
                cancel.SetBounds(px(268), px(110), px(80), px(28));
                box.TextChanged += (s, e) => drop.Enabled = saved.Contains(box.Text.Trim());
                drop.Click += (s, e) =>
                {
                    string name = box.Text.Trim();
                    try
                    {
                        string problem = remove(name);
                        if (problem != null) { note.Text = problem; return; }
                        saved.Remove(name);
                        removed.Add(name);
                        for (int i = box.Items.Count - 1; i >= 0; i--)
                        {
                            if (string.Equals((string)box.Items[i], name, StringComparison.OrdinalIgnoreCase)) { box.Items.RemoveAt(i); }
                        }
                        // The text stays: emptying it would turn OK into "clear the assignment".
                        box.Text = name;
                        drop.Enabled = false;
                        note.Text = "Removed from the list.";
                    }
                    catch (Exception ex)
                    {
                        Logger.Error("nw", "Removing a name: " + ex);
                        note.Text = ex.Message;
                    }
                };
                form.Controls.AddRange(new Control[] { label, box, note, drop, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                return form.ShowDialog() == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
