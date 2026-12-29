using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem; // the namespace has a Color of its own

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The Overview page of the Clashes pane: all tests at once. It reads on the Navisworks main thread in small
    /// pieces and keeps the counts until <see cref="Discard"/>.
    /// </summary>
    internal sealed class OverviewPage : UserControl
    {
        private const int SliceMs = 50;
        private const int RedrawMs = 700;

        private readonly OverviewView _view = new OverviewView();
        private readonly Label _status = new Label();
        private readonly Button _cancel;
        private readonly TotalsView _totals = new TotalsView();
        private readonly Label _hint = new Label();
        private readonly Button _disciplines, _deleted;
        private List<DeletedElement> _gone = new List<DeletedElement>();
        private int _solved;
        private readonly MatrixView _matrix = new MatrixView();
        private readonly TextBox _filter = new TextBox();
        private readonly CheckBox _outstanding = new CheckBox();
        private readonly List<Button> _chips = new List<Button>();
        private readonly Label _picked = new Label();
        private readonly Button _clear;
        private readonly TestListView _list = new TestListView();
        private readonly ToolTip _tip = new ToolTip();
        private readonly Timer _load = new Timer { Interval = 15 };
        private readonly Stopwatch _drawn = new Stopwatch();

        private OverviewReader<ModelItem> _reader;
        private Func<bool> _current;
        private string _problem;
        private string _rulesProblem;
        private string _disciplinesProblem;
        private bool _stale = true;
        private bool _stopped;
        private bool _clearing;
        private int _rulesSeen;

        internal event Action<string> TestChosen;
        internal event Action DisciplinesClicked;

        internal OverviewPage()
        {
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true; // only for a very low panel
            BackColor = PanelTheme.Back;
            ForeColor = PanelTheme.Text;
            Font = PanelTheme.Body;
            _status.ForeColor = PanelTheme.Muted;
            _status.AutoEllipsis = true;
            _hint.ForeColor = PanelTheme.Muted;
            _hint.AutoEllipsis = true;
            _picked.ForeColor = PanelTheme.Warning;
            _picked.AutoEllipsis = true;
            _filter.BackColor = PanelTheme.Card;
            _filter.ForeColor = PanelTheme.Text;
            _outstanding.Text = "Outstanding only";
            _cancel = Flat("Cancel");
            _disciplines = Flat("Disciplines");
            _clear = Flat("Clear");
            _deleted = Flat("Deleted elements");
            _clear.BackColor = PanelTheme.Accent;
            _tip.SetToolTip(_filter, "Type part of a test name");
            Controls.AddRange(new Control[] { _status, _cancel, _totals, _hint, _deleted, _disciplines, _matrix, _filter, _outstanding,
                _picked, _clear, _list });

            _cancel.Click += (s, e) => Safe(Cancel);
            _disciplines.Click += (s, e) => Safe(() => { if (DisciplinesClicked != null) { DisciplinesClicked(); } });
            _deleted.Click += (s, e) => Safe(() => { using (var window = new DeletedWindow(_gone, _solved)) { window.ShowDialog(FindForm()); } });
            _filter.TextChanged += (s, e) => Safe(() => { if (!_clearing) { _view.Text = _filter.Text; Draw(); } });
            _outstanding.CheckedChanged += (s, e) => Safe(() => { _view.OutstandingOnly = _outstanding.Checked; Draw(); });
            _clear.Click += (s, e) => Safe(ClearFilters);
            _matrix.Clicked += (row, column) => Safe(() => { _view.Click(row, column); Draw(); });
            _list.Chosen += id => Safe(() => { if (TestChosen != null) { TestChosen(id); } });
            _load.Tick += (s, e) => Safe(ReadSome);
        }

        private static Button Flat(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = PanelTheme.Card, ForeColor = PanelTheme.Text };
            b.FlatAppearance.BorderColor = PanelTheme.Line;
            return b;
        }

        /// <summary>No exception may reach the host from a panel event.</summary>
        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clashes overview: " + ex);
                _load.Stop();
                _reader = null;
                _stale = true;
                _problem = "Something went wrong: " + ex.Message + " Press Refresh.";
                try { Draw(); }
                catch (Exception again) { Logger.Error("nw", "Clashes overview: " + again); }
            }
        }

        /// <summary>The filter of the clicked cell or heading, for the cards of a test.</summary>
        internal DisciplinePick Pick { get { return _view.Pick; } }

        internal DisciplineMap Disciplines { get { return _view.Disciplines; } }

        internal string PickText { get { return _view.PickText; } }

        internal void ClearPick()
        {
            _view.Pick = null;
            Draw();
        }

        /// <summary>Another document: nothing of the old one may stay, the filters included.</summary>
        internal void Reset()
        {
            Discard();
            _view.Data = new OverviewData();
            _view.Disciplines = new DisciplineMap();
            ClearFilters();
        }

        /// <summary>The counts are out of date: read again when the page is shown next.</summary>
        internal void Discard()
        {
            _load.Stop();
            _reader = null;
            _stale = true;
        }

        /// <summary>Another page is in front; reading goes on when this one comes back.</summary>
        internal void Pause() { _load.Stop(); }

        /// <summary>True when the rules were saved since the counts were read.</summary>
        internal bool RulesChanged { get { return !_stale && _rulesSeen != ClashRulesStore.Changes; } }

        /// <param name="current">False as soon as another document is open.</param>
        internal void Open(Document doc, Func<bool> current)
        {
            Safe(() =>
            {
                _current = current;
                if (RulesChanged) { Discard(); }
                if (!_stale)
                {
                    if (_reader != null) { _load.Start(); }
                    Draw();
                    return;
                }
                IClashStore<ModelItem> store = ClashLoader.Store(doc);
                if (store == null) { return; }
                _stale = false;
                _stopped = false;
                _problem = null;
                _rulesSeen = ClashRulesStore.Changes;
                ClashRulesFile rules = NavisRules.For(doc).Load();
                _rulesProblem = rules.Problem;
                LoadDisciplines(doc);
                List<HistoryEvent> ended = NavisHistory.Create().Ended(FeedSaver.Name(doc));
                _gone = DeletedElement.From(ended);
                _solved = ended.Count(x => !x.Deleted);
                _deleted.Text = "Deleted elements (" + _gone.Count + ")";
                _reader = new OverviewReader<ModelItem>(store, new NavisModel(doc), new NavisSetStore(doc), rules.Rules);
                _view.Data = _reader.Data;
                _drawn.Restart();
                Draw();
                _load.Start();
            });
        }

        internal void LoadDisciplines(Document doc)
        {
            DisciplineFile file = NavisRules.DisciplinesFor(doc).Load();
            _view.Disciplines = file.Map;
            _disciplinesProblem = file.Problem;
            _tip.SetToolTip(_disciplines, file.Path ?? "");
        }

        internal void Redraw() { Safe(Draw); }

        private void ReadSome()
        {
            if (_reader == null) { _load.Stop(); return; }
            if (_current != null && !_current()) { Discard(); return; }
            var watch = Stopwatch.StartNew();
            _reader.Read(() => watch.ElapsedMilliseconds < SliceMs);
            if (_reader.Finished)
            {
                _load.Stop();
                _reader = null;
                Draw();
            }
            else if (_drawn.ElapsedMilliseconds >= RedrawMs)
            {
                _drawn.Restart();
                Draw();
            }
            else { _status.Text = Progress(); }
        }

        private string Progress()
        {
            return "Reading test " + (_reader.TestsDone + 1) + " of " + _reader.TestCount + ", " + OverviewText.Exact(_reader.ClashesRead) + " clashes";
        }

        /// <summary>What was read stays visible, and is said to be only a part.</summary>
        private void Cancel()
        {
            _load.Stop();
            _reader = null;
            _stopped = true;
            Draw();
        }

        private void ClearFilters()
        {
            _view.Clear();
            _clearing = true;
            _filter.Text = "";
            _clearing = false;
            Draw();
        }

        private void Chip(int index)
        {
            if (!_view.Chips.Remove(index)) { _view.Chips.Add(index); }
            Draw();
        }

        private void MakeChips()
        {
            IList<ClashPriority> priorities = _view.Data.Priorities;
            bool same = _chips.Count == priorities.Count;
            for (int i = 0; same && i < priorities.Count; i++) { same = _chips[i].Text == priorities[i].Name; }
            if (!same)
            {
                foreach (Button old in _chips)
                {
                    Controls.Remove(old);
                    old.Dispose();
                }
                _chips.Clear();
                for (int i = 0; i < priorities.Count; i++)
                {
                    int index = i;
                    Button chip = Flat(priorities[i].Name);
                    chip.Click += (s, e) => Safe(() => Chip(index));
                    _chips.Add(chip);
                    Controls.Add(chip);
                }
            }
            for (int i = 0; i < _chips.Count; i++)
            {
                bool on = _view.Chips.Contains(i);
                _chips[i].BackColor = on ? PanelTheme.Of(priorities[i].Color) : PanelTheme.Card;
                _chips[i].ForeColor = on ? PanelTheme.On(_chips[i].BackColor) : PanelTheme.Text;
            }
        }

        private void Draw()
        {
            _view.Update();
            MakeChips();
            _status.Text = _problem ?? (_reader != null ? Progress()
                : _stopped ? "Stopped: only a part is counted. Press Refresh."
                : _view.Data.Problem ?? _rulesProblem ?? _disciplinesProblem ?? "");
            _tip.SetToolTip(_status, _status.Text);
            _cancel.Visible = _reader != null;
            _hint.Text = _view.DisciplinesMissing ? "Set disciplines to group the models" : "";
            _picked.Text = _view.PickText == null ? "" : "Showing: " + _view.PickText;
            _totals.Set(_view);
            Arrange();
            _matrix.Set(_view);
            _list.Set(_view);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_list != null) { Arrange(); }
        }

        private void Arrange()
        {
            float scale;
            using (Graphics g = CreateGraphics()) { scale = g.DpiX / 96f; }
            Func<int, int> px = v => (int)Math.Round(v * scale);
            int pad = px(8), full = Width, width = Math.Max(px(200), full - 2 * pad), button = px(30);
            int y = AutoScrollPosition.Y, top = y;

            bool status = _status.Text.Length > 0;
            _status.Visible = status;
            if (status)
            {
                _status.SetBounds(pad, y + px(6), width - (_reader != null ? px(78) : 0), px(20));
                _cancel.SetBounds(pad + width - px(72), y, px(72), button);
                y += button + px(4);
            }
            _totals.SetBounds(0, y, full, _totals.Needed);
            y += _totals.Needed + pad;
            _hint.SetBounds(pad + px(154), y + px(6), Math.Max(0, width - px(254)), px(20));
            _deleted.SetBounds(pad, y, px(150), button);
            _disciplines.SetBounds(pad + width - px(96), y, px(96), button);
            y += button + px(4);

            bool clear = _view.Filtered;
            int chips = 0, x = pad, chipRows = 0;
            var places = new List<Rectangle>();
            using (Graphics g = CreateGraphics())
            {
                foreach (Button chip in _chips)
                {
                    int w = Math.Min(width, TextRenderer.MeasureText(chip.Text, Font).Width + px(20));
                    if (x > pad && x + w > pad + width) { x = pad; chipRows++; }
                    places.Add(new Rectangle(x, chipRows * (button + px(2)), w, button));
                    x += w + px(4);
                }
            }
            if (_chips.Count > 0) { chips = (chipRows + 1) * (button + px(2)); }
            int below = button + px(4) + chips + (clear ? button + px(4) : 0) + px(130);
            int room = top + Height - y - below;
            int matrix = Math.Max(px(94), Math.Min(_matrix.Needed(full), room));
            _matrix.SetBounds(0, y, full, matrix);
            y += matrix + pad;

            _outstanding.SetBounds(pad + width - px(120), y, px(120), button);
            _filter.SetBounds(pad, y + px(3), Math.Max(px(60), width - px(128)), button);
            y += button + px(4);
            for (int i = 0; i < _chips.Count; i++)
            {
                _chips[i].SetBounds(places[i].X, y + places[i].Y, places[i].Width, places[i].Height);
            }
            y += chips;
            _picked.Visible = clear;
            _clear.Visible = clear;
            if (clear)
            {
                _picked.SetBounds(pad, y + px(6), Math.Max(0, width - px(80)), px(20));
                _clear.SetBounds(pad + width - px(72), y, px(72), button);
                y += button + px(4);
            }
            int list = Math.Max(px(130), top + Height - y);
            _list.SetBounds(0, y, full, list);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _load.Stop();
                _load.Dispose();
                _tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
