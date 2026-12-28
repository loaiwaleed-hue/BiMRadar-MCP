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

        private readonly ComboBox _category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems, MaxDropDownItems = 20 };
        private readonly Button _use = new Button { Text = "Use" };
        private readonly Timer _wait = new Timer { Interval = 300 };
        private readonly Action<int, string> _choose;
        private readonly Func<int, string> _outcome;
        /// <summary>Lines that got a category and are still being counted.</summary>
        private readonly System.Collections.Generic.HashSet<int> _counting = new System.Collections.Generic.HashSet<int>();

        /// <param name="choose">Gives a matrix element (by number) this category.</param>
        /// <param name="outcome">What that element finds now; null while it is counted.</param>
        internal MatrixNotFoundWindow(float scale, MatrixNotFound found, string matrixFile, System.Collections.Generic.IEnumerable<string> categories,
            Action<int, string> choose, Func<int, string> outcome)
        {
            _choose = choose;
            _outcome = outcome;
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
            var pick = new Label { Text = "Category for the selected element", TextAlign = ContentAlignment.MiddleLeft };
            pick.SetBounds(px(10), px(386), px(210), px(26));
            _category.SetBounds(px(224), px(386), px(380), px(26));
            _category.Items.AddRange(categories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            _use.SetBounds(px(612), px(385), px(80), px(27));
            _use.Click += (s, e) => Guard(UseCategory);
            _category.Enabled = _use.Enabled = false;
            _wait.Tick += (s, e) => Guard(ShowOutcomes);
            _tests.SetBounds(px(10), px(420), px(860), px(130));
            _list.SelectedIndexChanged += (s, e) => Guard(ShowSelected);

            var save = new Button { Text = "Save to Excel\u2026" };
            save.SetBounds(px(10), px(560), px(130), px(30));
            save.Click += (s, e) => Guard(Save);
            var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
            close.SetBounds(px(775), px(560), px(95), px(30));
            CancelButton = close;
            Controls.AddRange(new Control[] { totals, _list, _reason, pick, _category, _use, _tests, save, close });
        }

        private void ShowSelected()
        {
            _tests.Items.Clear();
            _reason.Text = "";
            _category.Enabled = _use.Enabled = _list.SelectedIndices.Count > 0;
            if (_list.SelectedIndices.Count == 0) { return; }
            MatrixNotFoundLine line = _found.Lines[_list.SelectedIndices[0]];
            _reason.Text = _list.SelectedItems[0].SubItems[1].Text;
            _tests.Items.AddRange(line.Tests.Select(t => (object)t.Name).ToArray());
        }

        private void UseCategory()
        {
            if (_list.SelectedIndices.Count == 0) { return; }
            string name = _category.Items.Cast<string>().FirstOrDefault(c => string.Equals(c, _category.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                MessageBox.Show(this, "Choose a category from the list.", Caption);
                return;
            }
            int row = _list.SelectedIndices[0];
            _choose(_found.Lines[row].Index, name);
            _counting.Add(row);
            Say(row, name + " chosen; counting\u2026");
            _wait.Start();
        }

        private void Say(int row, string text)
        {
            _list.Items[row].SubItems[1].Text = _list.Items[row].ToolTipText = text;
            if (_list.SelectedIndices.Count > 0 && _list.SelectedIndices[0] == row) { _reason.Text = text; }
        }

        private void ShowOutcomes()
        {
            foreach (int row in _counting.ToList())
            {
                string text = _outcome(_found.Lines[row].Index);
                if (text == null) { continue; }
                _counting.Remove(row);
                Say(row, text);
            }
            if (_counting.Count == 0) { _wait.Stop(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _wait.Dispose(); }
            base.Dispose(disposing);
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
