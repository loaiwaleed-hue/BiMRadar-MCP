using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using ModelItem = Autodesk.Navisworks.Api.ModelItem; // the namespace has a Color of its own

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    internal enum CardAction { Status, Assign, Comment, ShowInRevit }

    /// <summary>
    /// The list of cards, drawn by hand so that only the visible rows cost anything, however many there are.
    /// </summary>
    internal sealed class CardList : Control
    {
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        private readonly PanelList<ModelItem> _list;
        private readonly VScrollBar _scroll = new VScrollBar();
        private readonly ToolTip _tip = new ToolTip();
        private readonly RowStack _rows = new RowStack();
        private readonly Dictionary<CardAction, Rectangle> _buttons = new Dictionary<CardAction, Rectangle>();
        // Heights of closed cards, so that opening one does not measure thousands again.
        private readonly Dictionary<PanelGroup<ModelItem>, int> _closed = new Dictionary<PanelGroup<ModelItem>, int>();
        private int _closedWidth;
        private string _tipKey;
        private string _message;
        private string _revitKey;
        private string _revitNote;
        private bool _looking;

        internal event Action<PanelGroup<ModelItem>> CardClicked;
        internal event Action<CardAction, Point> ActionClicked;
        internal event Action<int> StepRequested;
        internal event Action ShowAllRequested;

        internal CardList(PanelList<ModelItem> list)
        {
            _list = list;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = PanelTheme.Back;
            TabStop = true;
            _scroll.Dock = DockStyle.Right;
            _scroll.Visible = false;
            _scroll.ValueChanged += (s, e) => Invalidate();
            Controls.Add(_scroll);
        }

        /// <summary>Shown instead of the cards (empty state, Simulate); null to show the cards.</summary>
        internal string Message
        {
            get { return _message; }
            set { _message = value; Rebuild(); }
        }

        /// <summary>What "Show in Revit" says on the card <paramref name="key"/>; looking = the button is waiting.</summary>
        internal void SetRevit(string key, string note, bool looking)
        {
            _revitKey = key;
            _revitNote = note;
            _looking = looking;
            Rebuild();
        }

        /// <summary>Call after the list changed (new groups are new objects, so stale heights are not reused).</summary>
        internal void Rebuild()
        {
            if (_closed.Count > 50000) { _closed.Clear(); }
            var heights = new List<int>();
            int width = CardWidth;
            if (width != _closedWidth)
            {
                _closed.Clear();
                _closedWidth = width;
            }
            if (_message == null)
            {
                foreach (PanelRow<ModelItem> row in _list.Rows)
                {
                    heights.Add(row.Group == null ? Px(32) : CardHeight(row.Group, width) + Px(8));
                }
            }
            _rows.Set(heights);
            bool needed = _rows.Height > Height && Height > 0;
            _scroll.Visible = needed;
            _scroll.Minimum = 0;
            _scroll.LargeChange = Math.Max(1, Height);
            _scroll.SmallChange = Px(40);
            _scroll.Maximum = needed ? _rows.Height - 1 : 0;
            _scroll.Value = needed ? _rows.Clamp(_scroll.Value, Height) : 0;
            Invalidate();
        }

        private int CardHeight(PanelGroup<ModelItem> group, int width)
        {
            bool open = group.Key == _list.OpenKey;
            int height;
            if (!open && _closed.TryGetValue(group, out height)) { return height; }
            height = Card(group, null, new Rectangle(0, 0, width, 0));
            if (!open) { _closed[group] = height; }
            return height;
        }

        internal void ShowOpenCard()
        {
            int row = _list.OpenRow;
            if (row >= 0 && _scroll.Visible) { _scroll.Value = _rows.ScrollToShow(row, _scroll.Value, Height); }
            Invalidate();
        }

        private int Px(int at96)
        {
            using (Graphics g = CreateGraphics()) { return (int)Math.Round(at96 * g.DpiX / 96f); }
        }

        private int CardWidth { get { return Math.Max(Px(200), Width - Px(16) - SystemInformation.VerticalScrollBarWidth); } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Rebuild();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            _buttons.Clear();
            if (_message != null)
            {
                TextRenderer.DrawText(g, _message, PanelTheme.Body, new Rectangle(Px(20), Px(32), Width - Px(40), Height - Px(32)),
                    PanelTheme.Muted, Wrap | TextFormatFlags.HorizontalCenter);
                return;
            }
            int scroll = _scroll.Visible ? _scroll.Value : 0;
            int row = _rows.RowAt(scroll);
            if (row < 0) { return; }
            for (; row < _rows.Count && _rows.Top(row) - scroll < Height; row++)
            {
                var at = new Rectangle(Px(8), _rows.Top(row) - scroll, CardWidth, _rows.HeightOf(row) - Px(8));
                PanelGroup<ModelItem> group = _list.Rows[row].Group;
                if (group == null)
                {
                    TextRenderer.DrawText(g, _list.NoRuleText, PanelTheme.Bold, at, PanelTheme.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                    continue;
                }
                using (var back = new SolidBrush(PanelTheme.Card)) { g.FillRectangle(back, at); }
                if (group.Key == _list.OpenKey)
                {
                    using (var pen = new Pen(PanelTheme.Accent, Px(2))) { g.DrawRectangle(pen, at); }
                }
                Card(group, g, at);
            }
        }

        /// <summary>One card: measures when <paramref name="g"/> is null, draws otherwise. Returns its height.</summary>
        private int Card(PanelGroup<ModelItem> group, Graphics g, Rectangle at)
        {
            int pad = Px(12), x = at.Left + pad, width = at.Width - 2 * pad, y = at.Top + pad;

            if (group.Priority != null)
            {
                if (g != null) { Badge(g, group.Priority, new Point(x, y)); }
                y += Px(22);
            }
            y += Block(g, group.Title, PanelTheme.Title, PanelTheme.Text, x, y, width, 2) + Px(4);
            y += Block(g, group.Subtitle, PanelTheme.Body, PanelTheme.Muted, x, y, width, 2);

            if (group.Key == _list.OpenKey)
            {
                y += Px(10);
                y += SideLine(g, PanelTheme.Side1, group.Names(true, 4), x, y, width) + Px(4);
                y += SideLine(g, PanelTheme.Side2, group.Names(false, 4), x, y, width) + Px(10);
                y += Block(g, "Deepest overlap: " + group.DepthText, PanelTheme.Body, PanelTheme.Text, x, y, width, 2) + Px(2);
                y += Block(g, "Status: " + group.StatusText, PanelTheme.Body, PanelTheme.Text, x, y, width, 2) + Px(2);
                y += Block(g, "Assigned to: " + group.AssignedText, PanelTheme.Body, PanelTheme.Text, x, y, width, 2);
                if (group.Responsible != null)
                {
                    y += Px(2) + Block(g, "Responsible: " + group.Responsible, PanelTheme.Body, PanelTheme.Text, x, y + Px(2), width, 2);
                }
                y += Px(10);

                int gap = Px(6), each = (width - 2 * gap) / 3, height = Px(30);
                DrawButton(g, CardAction.Status, "Status \u25BE", new Rectangle(x, y, each, height));
                DrawButton(g, CardAction.Assign, "Assign", new Rectangle(x + each + gap, y, each, height));
                DrawButton(g, CardAction.Comment, "Comment", new Rectangle(x + 2 * (each + gap), y, each, height));
                y += height + gap;
                DrawButton(g, CardAction.ShowInRevit, _looking ? "Looking in Revit\u2026" : "Show in Revit", new Rectangle(x, y, width, height));
                y += height;
                if (_revitNote != null && _revitKey == group.Key)
                {
                    y += Px(8);
                    y += Block(g, _revitNote, PanelTheme.Body, PanelTheme.Text, x, y, width, 16);
                }
            }
            return y + pad - at.Top;
        }

        private int Block(Graphics g, string text, Font font, Color color, int x, int y, int width, int maxLines)
        {
            int line = TextRenderer.MeasureText("Ag", font).Height;
            int height = Math.Min(line * maxLines, TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), Wrap).Height);
            if (g != null) { TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, height), color, Wrap); }
            return height;
        }

        private int SideLine(Graphics g, Color color, string names, int x, int y, int width)
        {
            if (g != null)
            {
                using (var brush = new SolidBrush(color)) { g.FillRectangle(brush, x, y + Px(3), Px(10), Px(10)); }
            }
            return Block(g, names, PanelTheme.Body, PanelTheme.Text, x + Px(16), y, width - Px(16), 3);
        }

        private void Badge(Graphics g, ClashPriority priority, Point at)
        {
            Color back = PanelTheme.Of(priority.Color);
            var box = new Rectangle(at.X, at.Y, TextRenderer.MeasureText(priority.Name, PanelTheme.Bold).Width + Px(10), Px(18));
            using (var brush = new SolidBrush(back)) { g.FillRectangle(brush, box); }
            TextRenderer.DrawText(g, priority.Name, PanelTheme.Bold, box, PanelTheme.On(back),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        private void DrawButton(Graphics g, CardAction action, string text, Rectangle box)
        {
            if (g == null) { return; }
            _buttons[action] = box;
            using (var pen = new Pen(PanelTheme.Line)) { g.DrawRectangle(pen, box); }
            TextRenderer.DrawText(g, text, PanelTheme.Body, box, PanelTheme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        private int RowUnder(Point point) { return _message != null ? -1 : _rows.RowAt(point.Y + (_scroll.Visible ? _scroll.Value : 0)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) { return; }
            int row = RowUnder(e.Location);
            if (row < 0 || row >= _list.Rows.Count) { return; }
            PanelGroup<ModelItem> group = _list.Rows[row].Group;
            if (group == null) { return; } // the "No rule" heading
            if (group.Key == _list.OpenKey)
            {
                foreach (var button in _buttons)
                {
                    if (!button.Value.Contains(e.Location)) { continue; }
                    if (ActionClicked != null) { ActionClicked(button.Key, new Point(button.Value.Left, button.Value.Bottom)); }
                    return;
                }
            }
            if (CardClicked != null) { CardClicked(group); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row = RowUnder(e.Location);
            PanelGroup<ModelItem> group = row < 0 || row >= _list.Rows.Count ? null : _list.Rows[row].Group;
            string key = group == null ? null : group.Key;
            if (key == _tipKey) { return; }
            _tipKey = key;
            _tip.SetToolTip(this, group == null ? "" : group.Reason ?? "");
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_scroll.Visible) { _scroll.Value = _rows.Clamp(_scroll.Value - e.Delta / 2, Height); }
        }

        // Arrow keys would otherwise move the focus to another control.
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right
                || keyData == Keys.Escape || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Right) { Step(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Left) { Step(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && ShowAllRequested != null) { ShowAllRequested(); e.Handled = true; }
        }

        private void Step(int direction) { if (StepRequested != null) { StepRequested(direction); } }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
