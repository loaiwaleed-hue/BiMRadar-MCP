using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>A control drawn by hand on the panel's colours.</summary>
    internal abstract class DrawnControl : Control
    {
        protected const TextFormatFlags OneLine = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
            | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;

        protected DrawnControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            BackColor = PanelTheme.Back;
        }

        internal float Zoom
        {
            get { using (Graphics g = CreateGraphics()) { return g.DpiX / 96f; } }
        }

        protected int Px(int at96) { return (int)Math.Round(at96 * Zoom); }

        protected static void Fill(Graphics g, Color color, Rectangle box)
        {
            using (var brush = new SolidBrush(color)) { g.FillRectangle(brush, box); }
        }
    }

    /// <summary>Total, Open and Closed of all tests; below them the same per priority, when the project has any.</summary>
    internal sealed class TotalsView : DrawnControl
    {
        private OverviewView _view = new OverviewView();

        internal void Set(OverviewView view)
        {
            _view = view;
            Invalidate();
        }

        /// <summary>The height the content needs.</summary>
        internal int Needed
        {
            get { return Px(56) + (_view.ByPriority.Count == 0 ? 0 : Px(6) + _view.ByPriority.Count * Px(18)); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int pad = Px(8), width = Math.Max(Px(200), Width - 2 * pad), name = Math.Max(Px(70), width / 4), cell = (width - name) / 3;
            OverviewTotal all = _view.All;
            var titles = new[] { "Total", "Open", "Closed" };
            var numbers = new[] { all.Total, all.Open, all.Closed };
            var below = new[] { "all tests", OverviewText.Percent(all.Open, all.Total), OverviewText.Percent(all.Closed, all.Total) };
            for (int i = 0; i < 3; i++)
            {
                // Without priorities the three tiles use the whole width.
                int each = _view.ByPriority.Count == 0 ? width / 3 : cell;
                int x = pad + (_view.ByPriority.Count == 0 ? 0 : name) + i * each;
                Fill(g, PanelTheme.Card, new Rectangle(x, 0, each - Px(4), Px(56)));
                Centred(g, titles[i], PanelTheme.Body, PanelTheme.Muted, new Rectangle(x, Px(2), each - Px(4), Px(16)));
                Centred(g, OverviewText.Exact(numbers[i]), PanelTheme.Title, i == 1 ? PanelTheme.Accent : PanelTheme.Text,
                    new Rectangle(x, Px(19), each - Px(4), Px(19)));
                Centred(g, below[i], PanelTheme.Body, PanelTheme.Muted, new Rectangle(x, Px(38), each - Px(4), Px(16)));
            }
            int y = Px(62);
            foreach (OverviewTotal line in _view.ByPriority)
            {
                Fill(g, PanelTheme.Of(line.Color), new Rectangle(pad, y + Px(4), Px(9), Px(9)));
                TextRenderer.DrawText(g, line.Name, PanelTheme.Body, new Rectangle(pad + Px(13), y, name - Px(15), Px(18)), PanelTheme.Text, OneLine);
                Centred(g, OverviewText.Exact(line.Total), PanelTheme.Body, PanelTheme.Text, new Rectangle(pad + name, y, cell - Px(4), Px(18)));
                Centred(g, OverviewText.Exact(line.Open), PanelTheme.Body, PanelTheme.Text, new Rectangle(pad + name + cell, y, cell - Px(4), Px(18)));
                Centred(g, OverviewText.Exact(line.Closed), PanelTheme.Body, PanelTheme.Text, new Rectangle(pad + name + 2 * cell, y, cell - Px(4), Px(18)));
                y += Px(18);
            }
        }

        private static void Centred(Graphics g, string text, Font font, Color color, Rectangle box)
        {
            TextRenderer.DrawText(g, text, font, box, color, OneLine | TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>Discipline against discipline. Headings stay; the cells scroll when the panel is too small.</summary>
    internal sealed class MatrixView : DrawnControl
    {
        private static readonly Color Light = Color.FromArgb(0xE8, 0xF0, 0xFA);
        private static readonly Color Dark = Color.FromArgb(0x0A, 0x28, 0x66);

        private readonly HScrollBar _across = new HScrollBar();
        private readonly VScrollBar _down = new VScrollBar();
        private readonly ToolTip _tip = new ToolTip();
        private OverviewView _view = new OverviewView();
        private MatrixLayout _layout = new MatrixLayout(0, 0, 0, 1f);
        private int _tipRow = -2, _tipColumn = -2;

        /// <summary>Row, column; -1 is a heading.</summary>
        internal event Action<int, int> Clicked;

        internal MatrixView()
        {
            _across.Visible = false;
            _down.Visible = false;
            _across.ValueChanged += (s, e) => Invalidate();
            _down.ValueChanged += (s, e) => Invalidate();
            Controls.Add(_across);
            Controls.Add(_down);
        }

        internal void Set(OverviewView view)
        {
            _view = view;
            _tipRow = _tipColumn = -2;
            Arrange();
        }

        /// <summary>The height that shows everything at this width.</summary>
        internal int Needed(int width)
        {
            var layout = new MatrixLayout(_view.Columns.Count, width - Px(16), int.MaxValue / 2, Zoom);
            return layout.Height + (layout.MaxScrollX > 0 ? SystemInformation.HorizontalScrollBarHeight : 0);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange();
        }

        private void Arrange()
        {
            if (_across == null) { return; }
            int pad = Px(8), width = Math.Max(0, Width - 2 * pad), height = Height;
            int count = _view.Columns.Count;
            // One scroll bar takes room and can make the other one necessary.
            bool down = false, across = false;
            for (int pass = 0; pass < 2; pass++)
            {
                var needs = new MatrixLayout(count, width - (down ? SystemInformation.VerticalScrollBarWidth : 0),
                    height - (across ? SystemInformation.HorizontalScrollBarHeight : 0), Zoom);
                down = needs.MaxScrollY > 0;
                across = needs.MaxScrollX > 0;
            }
            if (down) { width -= SystemInformation.VerticalScrollBarWidth; }
            if (across) { height -= SystemInformation.HorizontalScrollBarHeight; }
            _layout = new MatrixLayout(count, width, height, Zoom);
            _across.SetBounds(pad + _layout.HeadingWidth, height, Math.Max(0, width - _layout.HeadingWidth), SystemInformation.HorizontalScrollBarHeight);
            _down.SetBounds(pad + width, _layout.HeadingHeight, SystemInformation.VerticalScrollBarWidth, Math.Max(0, height - _layout.HeadingHeight));
            Range(_across, _layout.MaxScrollX, width - _layout.HeadingWidth);
            Range(_down, _layout.MaxScrollY, height - _layout.HeadingHeight);
            Invalidate();
        }

        private static void Range(ScrollBar bar, int max, int page)
        {
            bar.Visible = max > 0;
            int large = Math.Max(1, page);
            bar.Minimum = 0;
            bar.LargeChange = large;
            bar.SmallChange = Math.Max(1, large / 8);
            bar.Value = Math.Max(0, Math.Min(bar.Value, max));
            bar.Maximum = Math.Max(0, max) + large - 1;
        }

        private int ScrollX { get { return _across.Visible ? _across.Value : 0; } }
        private int ScrollY { get { return _down.Visible ? _down.Value : 0; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            MatrixLayout m = _layout;
            int pad = Px(8), n = Math.Min(m.Count, _view.Columns.Count);
            if (n == 0) { return; }
            for (int row = 0; row < n; row++)
            {
                int top = m.Top(row, ScrollY);
                if (top + m.CellHeight <= m.HeadingHeight || top >= m.ViewHeight) { continue; }
                for (int column = 0; column < n; column++)
                {
                    int left = m.Left(column, ScrollX);
                    if (left + m.CellWidth <= m.HeadingWidth || left >= m.ViewWidth) { continue; }
                    var box = new Rectangle(pad + left, top, m.CellWidth - 1, m.CellHeight - 1);
                    // As in a clash matrix: each pair once, the upper half stays empty.
                    if (column > row) { Fill(g, Color.FromArgb(40, PanelTheme.Line), box); }
                    else { Cell(g, row, column, box); }
                }
            }
            // The headings go on top of whatever scrolled under them.
            Fill(g, PanelTheme.Back, new Rectangle(0, 0, Width, m.HeadingHeight));
            Fill(g, PanelTheme.Back, new Rectangle(0, 0, pad + m.HeadingWidth, m.ViewHeight));
            for (int i = 0; i < n; i++)
            {
                DisciplineColumn column = _view.Columns[i];
                bool picked = _view.Pick != null && (_view.Pick.A == column.Key || _view.Pick.B == column.Key);
                Color color = picked ? PanelTheme.Warning : PanelTheme.Text;
                int left = m.Left(i, ScrollX), top = m.Top(i, ScrollY);
                if (left >= m.HeadingWidth - m.CellWidth / 2 && left < m.ViewWidth)
                {
                    int from = Math.Max(left, m.HeadingWidth);
                    TextRenderer.DrawText(g, column.Label, PanelTheme.Bold,
                        new Rectangle(pad + from, 0, Math.Max(0, Math.Min(left + m.CellWidth, m.ViewWidth) - from), m.HeadingHeight),
                        color, OneLine | TextFormatFlags.HorizontalCenter);
                }
                if (top >= m.HeadingHeight - m.CellHeight / 2 && top + m.CellHeight / 2 < m.ViewHeight)
                {
                    TextRenderer.DrawText(g, column.Label, PanelTheme.Bold, new Rectangle(pad, top, m.HeadingWidth - Px(4), m.CellHeight),
                        color, OneLine);
                }
            }
        }

        private void Cell(Graphics g, int row, int column, Rectangle box)
        {
            int value = _view.Matrix[row, column];
            double shade = MatrixLayout.Shade(value, _view.MatrixMax);
            Color back = value == 0 ? PanelTheme.Card : Color.FromArgb(Mix(Light.R, Dark.R, shade), Mix(Light.G, Dark.G, shade), Mix(Light.B, Dark.B, shade));
            Fill(g, back, box);
            TextRenderer.DrawText(g, value == 0 ? "\u2013" : OverviewText.Compact(value), PanelTheme.Body, box,
                value == 0 ? PanelTheme.Muted : PanelTheme.On(back), OneLine | TextFormatFlags.HorizontalCenter);
            DisciplinePick pick = _view.Pick;
            if (pick != null && pick.Matches(_view.Columns[row].Key, _view.Columns[column].Key) && value > 0)
            {
                using (var pen = new Pen(PanelTheme.Warning, Px(2))) { g.DrawRectangle(pen, box); }
            }
        }

        private static int Mix(int from, int to, double amount) { return (int)Math.Round(from + (to - from) * amount); }

        private bool Under(Point point, out int row, out int column)
        {
            return _layout.Hit(point.X - Px(8), point.Y, ScrollX, ScrollY, out row, out column)
                && row < _view.Columns.Count && column < _view.Columns.Count && column <= row;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int row, column;
            if (e.Button == MouseButtons.Left && Under(e.Location, out row, out column) && Clicked != null) { Clicked(row, column); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row, column;
            if (!Under(e.Location, out row, out column)) { row = column = -2; }
            if (row == _tipRow && column == _tipColumn) { return; }
            _tipRow = row;
            _tipColumn = column;
            _tip.SetToolTip(this, Tip(row, column));
        }

        private string Tip(int row, int column)
        {
            if (row == -2) { return ""; }
            if (row == -1) { return _view.Columns[column].Full; }
            if (column == -1) { return _view.Columns[row].Full; }
            string pair = _view.Columns[row].Label + " \u00D7 " + _view.Columns[column].Label;
            return pair + ": " + OverviewText.Clashes(_view.Matrix[row, column]) + (_view.OutstandingOnly ? " outstanding" : "");
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBar bar = _down.Visible ? (ScrollBar)_down : _across;
            if (!bar.Visible) { return; }
            int max = bar.Maximum - bar.LargeChange + 1;
            bar.Value = Math.Max(0, Math.Min(max, bar.Value - e.Delta / 2));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _tip.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>One line per test, only the visible ones drawn.</summary>
    internal sealed class TestListView : DrawnControl
    {
        private readonly VScrollBar _scroll = new VScrollBar();
        private readonly ToolTip _tip = new ToolTip();
        private readonly RowStack _rows = new RowStack();
        private OverviewView _view = new OverviewView();
        private int _tipRow = -1;

        internal event Action<string> Chosen;

        internal TestListView()
        {
            _scroll.Visible = false;
            _scroll.ValueChanged += (s, e) => Invalidate();
            Controls.Add(_scroll);
        }

        internal void Set(OverviewView view)
        {
            _view = view;
            _tipRow = -1;
            Arrange();
        }

        private int Head { get { return Px(20); } }
        private int ScrollValue { get { return _scroll.Visible ? _scroll.Value : 0; } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange();
        }

        private void Arrange()
        {
            if (_scroll == null) { return; }
            var heights = new List<int>();
            foreach (OverviewRow row in _view.Rows) { heights.Add(Px(row.Test.Note == null ? 28 : 42)); }
            _rows.Set(heights);
            int viewport = Math.Max(0, Height - Head);
            bool needed = viewport > 0 && _rows.Height > viewport;
            _scroll.Visible = needed;
            _scroll.SetBounds(Width - SystemInformation.VerticalScrollBarWidth, Head, SystemInformation.VerticalScrollBarWidth, viewport);
            _scroll.Minimum = 0;
            _scroll.LargeChange = Math.Max(1, viewport);
            _scroll.SmallChange = Px(28);
            _scroll.Value = needed ? _rows.Clamp(_scroll.Value, viewport) : 0;
            _scroll.Maximum = needed ? _rows.Height - 1 : 0;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int pad = Px(8), right = Width - pad - (_scroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0);
            int number = Px(52), total = Px(52);
            int scroll = ScrollValue;
            for (int i = _rows.RowAt(scroll); i >= 0 && i < _view.Rows.Count && _rows.Top(i) - scroll < Height - Head; i++)
            {
                OverviewRow row = _view.Rows[i];
                var box = new Rectangle(pad, Head + _rows.Top(i) - scroll, right - pad, _rows.HeightOf(i) - Px(2));
                Fill(g, PanelTheme.Card, box);
                int x = box.Left + Px(6), line = Px(26);
                if (row.Badge != null)
                {
                    Color color = PanelTheme.Of(row.Badge.Color);
                    int width = Math.Min(Px(64), TextRenderer.MeasureText(row.Badge.Name, PanelTheme.Bold).Width + Px(4));
                    var badge = new Rectangle(x, box.Top + Px(4), width, Px(18));
                    Fill(g, color, badge);
                    TextRenderer.DrawText(g, row.Badge.Name, PanelTheme.Bold, badge, PanelTheme.On(color), OneLine | TextFormatFlags.HorizontalCenter);
                    x += width + Px(6);
                }
                int end = box.Right - number - total;
                TextRenderer.DrawText(g, row.Test.Name, PanelTheme.Body, new Rectangle(x, box.Top, Math.Max(0, end - x), line), PanelTheme.Text, OneLine);
                TextRenderer.DrawText(g, OverviewText.Compact(row.Outstanding), PanelTheme.Title,
                    new Rectangle(end, box.Top, number, line), PanelTheme.Accent, OneLine | TextFormatFlags.Right);
                TextRenderer.DrawText(g, OverviewText.Compact(row.Total), PanelTheme.Body,
                    new Rectangle(end + number, box.Top, total - Px(6), line), PanelTheme.Muted, OneLine | TextFormatFlags.Right);
                if (row.Test.Note != null)
                {
                    TextRenderer.DrawText(g, row.Test.Note, PanelTheme.Body, new Rectangle(box.Left + Px(6), box.Top + Px(22), box.Width - Px(12), Px(18)),
                        PanelTheme.Warning, OneLine);
                }
            }
            // The column titles, on top of rows scrolled under them.
            Fill(g, PanelTheme.Back, new Rectangle(0, 0, Width, Head));
            TextRenderer.DrawText(g, "Test (" + _view.Rows.Count + ")", PanelTheme.Bold, new Rectangle(pad, 0, Px(90), Head), PanelTheme.Muted, OneLine);
            TextRenderer.DrawText(g, "Open", PanelTheme.Bold, new Rectangle(right - number - total, 0, number, Head), PanelTheme.Muted,
                OneLine | TextFormatFlags.Right);
            TextRenderer.DrawText(g, "Total", PanelTheme.Bold, new Rectangle(right - total, 0, total - Px(6), Head), PanelTheme.Muted,
                OneLine | TextFormatFlags.Right);
        }

        private int RowUnder(Point point) { return point.Y < Head ? -1 : _rows.RowAt(point.Y - Head + ScrollValue); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int row = RowUnder(e.Location);
            if (e.Button == MouseButtons.Left && row >= 0 && row < _view.Rows.Count && Chosen != null) { Chosen(_view.Rows[row].Test.Id); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row = RowUnder(e.Location);
            if (row == _tipRow) { return; }
            _tipRow = row;
            string tip = "";
            if (row >= 0 && row < _view.Rows.Count)
            {
                OverviewRow r = _view.Rows[row];
                tip = r.Test.Name + ": " + OverviewText.Exact(r.Outstanding) + " open of " + OverviewText.Clashes(r.Total)
                    + (r.Test.Error == null ? "" : ". " + r.Test.Error);
            }
            _tip.SetToolTip(this, tip);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_scroll.Visible) { _scroll.Value = _rows.Clamp(_scroll.Value - e.Delta / 2, Height - Head); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
