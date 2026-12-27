using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The elements of the clash matrix that find nothing, with the tests each one affects.</summary>
    internal sealed class MatrixNotFoundWindow : Form
    {
        private const string Caption = "Not found";

        private readonly MatrixNotFound _found;
        private readonly string _matrixFile;
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, ShowItemToolTips = true };
        private readonly TextBox _reason = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private readonly ListBox _tests = new ListBox { HorizontalScrollbar = true, IntegralHeight = false };

        internal MatrixNotFoundWindow(float scale, MatrixNotFound found, string matrixFile)
        {
            _found = found;
            _matrixFile = matrixFile;
            Func<int, int> px = v => (int)Math.Round(v * scale);
            Text = Caption;
            Font = PanelTheme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(px(880), px(600));

            var totals = new Label { Text = found.Totals, AutoEllipsis = true };
            totals.SetBounds(px(10), px(10), px(860), px(36));
            _list.SetBounds(px(10), px(50), px(860), px(270));
            _list.Columns.Add("Matrix element", px(240));
            _list.Columns.Add("Why nothing is found", px(520));
            _list.Columns.Add("Tests", px(70), HorizontalAlignment.Right);
            foreach (MatrixNotFoundLine line in found.Lines)
            {
                _list.Items.Add(new ListViewItem(new[] { line.Element, line.Reason, line.Tests.Count.ToString(CultureInfo.InvariantCulture) }) { ToolTipText = line.Reason });
            }
            _reason.SetBounds(px(10), px(328), px(860), px(50));
            _tests.SetBounds(px(10), px(386), px(860), px(164));
            _list.SelectedIndexChanged += (s, e) => Guard(ShowSelected);

            var save = new Button { Text = "Save to Excel\u2026" };
            save.SetBounds(px(10), px(560), px(130), px(30));
            save.Click += (s, e) => Guard(Save);
            var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
            close.SetBounds(px(775), px(560), px(95), px(30));
            CancelButton = close;
            Controls.AddRange(new Control[] { totals, _list, _reason, _tests, save, close });
        }

        private void ShowSelected()
        {
            _tests.Items.Clear();
            _reason.Text = "";
            if (_list.SelectedIndices.Count == 0) { return; }
            MatrixNotFoundLine line = _found.Lines[_list.SelectedIndices[0]];
            _reason.Text = line.Reason;
            _tests.Items.AddRange(line.Tests.Select(t => (object)t.Name).ToArray());
        }

        private void Save()
        {
            // The dialog itself asks before a file is replaced.
            using (var dialog = new SaveFileDialog { Title = "Save to Excel", Filter = "Excel (*.xlsx)|*.xlsx", DefaultExt = "xlsx", FileName = "Not found.xlsx", OverwritePrompt = true })
            {
                if (_matrixFile != null && Directory.Exists(Path.GetDirectoryName(_matrixFile))) { dialog.InitialDirectory = Path.GetDirectoryName(_matrixFile); }
                if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
                // Made in memory first, so that a failure leaves no half file.
                using (var memory = new MemoryStream())
                {
                    XlsxWriter.Write(memory, Caption, _found.Rows(), 1);
                    File.WriteAllBytes(dialog.FileName, memory.ToArray());
                }
            }
        }

        /// <summary>No exception may reach the host from a window event.</summary>
        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Not found window: " + ex);
                MessageBox.Show(this, ex.Message, Caption);
            }
        }
    }
}
