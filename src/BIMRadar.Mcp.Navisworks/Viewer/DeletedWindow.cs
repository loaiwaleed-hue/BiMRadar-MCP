using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The deleted elements of the history, to be checked: name, id, file, when, and how many clashes they ended.</summary>
    internal sealed class DeletedWindow : Form
    {
        internal DeletedWindow(IList<DeletedElement> elements, int solved)
        {
            Text = "Deleted elements";
            Width = 760;
            Height = 420;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            BackColor = PanelTheme.Back;
            ForeColor = PanelTheme.Text;
            Font = PanelTheme.Body;

            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BackColor = PanelTheme.Card, ForeColor = PanelTheme.Text, BorderStyle = BorderStyle.None };
            list.Columns.Add("Element", 250);
            list.Columns.Add("Id", 90);
            list.Columns.Add("File", 200);
            list.Columns.Add("Clashes solved", 100);
            list.Columns.Add("Found on", 90);
            foreach (DeletedElement d in elements)
            {
                list.Items.Add(new ListViewItem(new[] { d.Name ?? "(name not known)", d.Id ?? "not recorded", d.File ?? "",
                    d.Clashes.ToString(CultureInfo.InvariantCulture), d.Found.ToString("d MMM yyyy", CultureInfo.InvariantCulture) }));
            }

            var note = new Label
            {
                Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 8, 8, 0), ForeColor = PanelTheme.Muted,
                Text = (elements.Count == 0 ? "No deleted element recorded yet. The list fills when you make a report after clashes changed."
                    : "Their clashes count as solved. Check that each deletion was right.") + " Solved with both elements still there: " + solved.ToString(CultureInfo.InvariantCulture) + "."
            };
            var copy = new Button { Text = "Copy ids", Dock = DockStyle.Bottom, Height = 30, FlatStyle = FlatStyle.Flat, Enabled = elements.Any(d => d.Id != null) };
            copy.Click += (s, e) =>
            {
                try
                {
                    var chosen = list.SelectedItems.Count > 0 ? list.SelectedItems.Cast<ListViewItem>() : list.Items.Cast<ListViewItem>();
                    Clipboard.SetText(string.Join(";", chosen.Select(i => i.SubItems[1].Text).Where(t => t != "not recorded").Distinct().ToArray()));
                }
                catch (Exception ex) { Logger.Error("nw", "Copy ids: " + ex); } // the clipboard can be held by another program
            };
            Controls.Add(list);
            Controls.Add(note);
            Controls.Add(copy);
        }
    }
}
