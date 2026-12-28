using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The answers from Revit that wait: what each would do, and what to do with it. Sets the lines' choices on OK.</summary>
    internal sealed class RepliesWindow : Form
    {
        private const string Apply = "Apply", Anyway = "Apply anyway", Keep = "Keep waiting", Drop = "Drop";

        private readonly IList<AnswerLine> _lines;
        private readonly DataGridView _grid = new DataGridView
        {
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
            EditMode = DataGridViewEditMode.EditOnEnter, BackgroundColor = SystemColors.Window, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells
        };

        internal RepliesWindow(float scale, IList<AnswerLine> lines)
        {
            _lines = lines;
            Func<int, int> px = v => (int)Math.Round(v * scale);
            Text = "Answers from Revit";
            Font = PanelTheme.Body;
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(px(940), px(460));

            _grid.SetBounds(px(10), px(10), px(920), px(400));
            _grid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            string[] headers = { "Test", "Clash", "Change", "By", "When", "Note" };
            int[] widths = { 140, 90, 160, 80, 90, 230 };
            for (int i = 0; i < headers.Length; i++)
            {
                var column = new DataGridViewTextBoxColumn { HeaderText = headers[i], Width = px(widths[i]), ReadOnly = true };
                column.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                _grid.Columns.Add(column);
            }
            _grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Do", Width = px(110), FlatStyle = FlatStyle.Flat });
            foreach (AnswerLine line in lines)
            {
                int i = _grid.Rows.Add(line.Answer.Test, line.What, line.Answer.Kind == ClashAnswer.CommentKind ? "comment '" + line.Answer.Value + "'" : line.Answer.Change,
                    line.Answer.User, line.Answer.TimeUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.InvariantCulture), line.Note);
                var choice = (DataGridViewComboBoxCell)_grid.Rows[i].Cells[headers.Length];
                if (line.Problem == AnswerProblem.None) { choice.Items.AddRange(Apply, Keep, Drop); choice.Value = Apply; }
                else if (line.Problem == AnswerProblem.Changed) { choice.Items.AddRange(Keep, Anyway, Drop); choice.Value = Keep; }
                else { choice.Items.AddRange(Keep, Drop); choice.Value = Keep; }
            }

            var ok = new Button { Text = "Do it" };
            ok.SetBounds(px(730), px(420), px(95), px(30));
            ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            ok.Click += (s, e) => Guard(Take);
            var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
            close.SetBounds(px(835), px(420), px(95), px(30));
            close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            CancelButton = close;
            Controls.AddRange(new Control[] { _grid, ok, close });
        }

        private void Take()
        {
            _grid.EndEdit();
            for (int i = 0; i < _lines.Count; i++)
            {
                string chosen = _grid.Rows[i].Cells[_grid.Columns.Count - 1].Value as string;
                _lines[i].Choice = chosen == Drop ? AnswerChoice.Drop : chosen == Apply || chosen == Anyway ? AnswerChoice.Apply : AnswerChoice.Keep;
            }
            DialogResult = DialogResult.OK;
        }

        /// <summary>No exception may reach the host from a window event.</summary>
        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Answers window: " + ex);
                MessageBox.Show(this, ex.Message, "Answers from Revit");
            }
        }
    }
}
