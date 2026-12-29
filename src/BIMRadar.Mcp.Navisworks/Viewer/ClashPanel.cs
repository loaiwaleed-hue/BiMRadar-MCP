using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api.Plugins;
// Aliases, not the whole namespace: it has its own Application and Color.
using Application = Autodesk.Navisworks.Api.Application;
using Document = Autodesk.Navisworks.Api.Document;
using ModelItem = Autodesk.Navisworks.Api.ModelItem;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The content of the Clashes pane: a switch between the Overview of all tests and the cards of one test (a test
    /// picker, one plain line, the cards). Everything runs on the Navisworks
    /// main thread; results are read in small pieces on a timer so that the window stays usable.
    /// </summary>
    internal sealed partial class ClashPanel : UserControl
    {
        private const int SliceMs = 50;
        private const string NoTests = "There are no clash tests yet.\n\nOpen Clash Detective, add a test and run it. Then press Refresh.\n\nOr press Matrix to create the tests from the clash matrix of your project.";

        private readonly DockPanePlugin _plugin;
        private readonly PanelList<ModelItem> _list = new PanelList<ModelItem>();
        private readonly NavisFocus _focus = new NavisFocus();

        private readonly Label _heading = new Label();
        private readonly ComboBox _tests = new ComboBox();
        private readonly Label _summary = new Label();
        private readonly Label _detail = new Label();
        private readonly Button _refresh;
        private readonly Button _matrix;
        private readonly Button _run;
        private readonly Button _showAll, _reset;
        private readonly Button _cancel;
        private readonly Button _previous;
        private readonly Button _next;
        private readonly Button _rules;
        private readonly Label _rulesLine = new Label();
        private readonly ToolTip _rulesTip = new ToolTip();
        private int _rulesSeen;
        private readonly CardList _cards;
        private readonly Button _overviewTab;
        private readonly Button _cardsTab;
        private readonly Button _report;
        private readonly OverviewPage _overview = new OverviewPage();
        private readonly Label _pickLine = new Label();
        private readonly Button _pickClear;
        private readonly Timer _load = new Timer { Interval = 15 };
        private readonly Timer _watch = new Timer { Interval = 1000 };
        private readonly Timer _follow = new Timer { Interval = 400 };
        private readonly HostSelection _host = new HostSelection();
        private readonly Button _runAll;
        private readonly Button _stop;
        private readonly Label _runLine = new Label();
        private readonly Label _searchLabel = new Label();
        private readonly TextBox _search = new TextBox();
        private readonly Button _searchClear;
        private readonly Label _testsLine = new Label();
        private readonly CheckBox _showEmpty = new CheckBox();
        private readonly Timer _runner = new Timer { Interval = 30 };
        private readonly Timer _count = new Timer { Interval = 15 };

        private ClashRunAll _running;
        private bool _stepping;
        private bool _onlyNew;
        private string _runTitle;
        private TestScan<ModelItem> _scan;
        /// <summary>Counts, clash names and (when a number was searched) element ids by test; null until read.</summary>
        private Dictionary<string, TestInfo> _info;
        private bool _infoHasIds;
        /// <summary>The entry behind each line of the combo.</summary>
        private List<int> _order = new List<int>();
        private string _selectedId;
        private bool _pickFirstOpen;
        /// <summary>The user's choice for tests without clashes; null = by their number.</summary>
        private bool? _emptyShown;
        /// <summary>All cards of the selected test; the list shows those the search leaves.</summary>
        private IList<PanelGroup<ModelItem>> _groups = new List<PanelGroup<ModelItem>>();
        private bool _ruled, _attention;

        private readonly FeedSaver _saver;
        private int _ticks, _runsSeen;
        private PanelReader<ModelItem> _reader;
        private IList<ClashTestEntry> _entries = new List<ClashTestEntry>();
        private string _documentKey;
        private bool _filling;
        private bool _busy;
        private bool _looking;
        private bool _onOverview;
        /// <summary>The Overview | Test cards switch is there: there are tests to show.</summary>
        private bool _hasSwitch;
        private bool _pageChosen;
        /// <summary>The cards of the selected test have to be read (the Overview is in front).</summary>
        private bool _cardsStale;
        /// <summary>Clashes of the selected test that the Overview's filter leaves.</summary>
        private int _filtered;
        /// <summary>The discipline filter the cards were opened with, or null.</summary>
        private DisciplinePick _pick;

        internal ClashPanel(DockPanePlugin plugin)
        {
            _plugin = plugin;
            _saver = new FeedSaver(() => _busy || (_reader != null && !_reader.Finished));
            AutoScaleMode = AutoScaleMode.None; // Arrange() sizes everything from the screen's DPI itself
            BackColor = PanelTheme.Back;
            ForeColor = PanelTheme.Text;
            Font = PanelTheme.Body;

            _heading.Text = "Clashes";
            _heading.Font = PanelTheme.Header;
            _summary.Font = PanelTheme.Title;
            _summary.AutoEllipsis = true;
            _detail.ForeColor = PanelTheme.Muted;
            _detail.AutoEllipsis = true;
            _rulesLine.ForeColor = PanelTheme.Muted;
            _rulesLine.AutoEllipsis = true;
            _rules = Flat("Rules");
            _tests.DropDownStyle = ComboBoxStyle.DropDownList;
            _tests.FlatStyle = FlatStyle.Flat;
            _tests.BackColor = PanelTheme.Card;
            _tests.ForeColor = PanelTheme.Text;
            _refresh = Flat("Refresh");
            _matrix = Flat("Matrix");
            _run = Flat("Run again");
            _showAll = Flat("Show all");
            _reset = Flat("Reset view");
            _cancel = Flat("Cancel");
            _previous = Flat("\u2039 Previous");
            _next = Flat("Next \u203A");
            _showAll.BackColor = PanelTheme.Accent;
            _cancel.Visible = false;
            _cards = new CardList(_list);
            BuildReplies();
            _runAll = Flat("Run all");
            _report = Flat("Report");
            _stop = Flat("Stop");
            _searchClear = Flat("x");
            _runLine.AutoEllipsis = true;
            _runLine.ForeColor = PanelTheme.Muted;
            _searchLabel.Text = "Search";
            _search.BackColor = PanelTheme.Card;
            _search.ForeColor = PanelTheme.Text;
            _testsLine.ForeColor = PanelTheme.Muted;
            _testsLine.AutoEllipsis = true;
            _showEmpty.Text = "Show tests without clashes";
            _rulesTip.SetToolTip(_search, "Test or clash name, element name (cards of this test), or a Revit element id");
            _runLine.Visible = _stop.Visible = _runAll.Visible = _report.Visible = false;
            _overviewTab = Flat("Overview");
            _cardsTab = Flat("Test cards");
            _pickClear = Flat("Clear");
            _pickClear.BackColor = PanelTheme.Accent;
            _pickLine.ForeColor = PanelTheme.Warning;
            _pickLine.AutoEllipsis = true;

            Controls.AddRange(new Control[] { _heading, _matrix, _refresh, _overviewTab, _cardsTab, _tests, _pickLine, _pickClear, _summary, _detail,
                _rulesLine, _rules, _cancel, _run, _showAll, _reset, _cards, _previous, _next, _overview,
                _runAll, _runLine, _stop, _searchLabel, _search, _searchClear, _testsLine, _showEmpty, _report });

            _tests.SelectedIndexChanged += (s, e) => { if (!_filling) { Safe(TestPicked); } };
            _runAll.Click += (s, e) => Safe(StartRunAll);
            _stop.Click += (s, e) => Safe(() => { if (_running != null) { _running.Stop(); _runLine.Text = "Stopping after this test\u2026"; } });
            _search.TextChanged += (s, e) => { if (!_filling) { Safe(SearchChanged); } };
            _searchClear.Click += (s, e) => Safe(() => _search.Text = "");
            _showEmpty.CheckedChanged += (s, e) => { if (!_filling) { Safe(() => { _emptyShown = _showEmpty.Checked; FillTests(); }); } };
            _runner.Tick += (s, e) => Safe(RunSome);
            _count.Tick += (s, e) => Safe(CountSome);
            _overviewTab.Click += (s, e) => Safe(() => SwitchTo(true));
            _cardsTab.Click += (s, e) => Safe(() => SwitchTo(false));
            _report.Click += (s, e) => Safe(OpenReport);
            _pickClear.Click += (s, e) => Safe(ClearPick);
            _overview.TestChosen += id => Safe(() => OpenTest(id));
            _overview.DisciplinesClicked += () => Safe(EditDisciplines);
            _refresh.Click += (s, e) => Safe(() => { _runLine.Visible = false; Reload(); Arrange(); SaveForRevit(true); });
            _matrix.Click += (s, e) => Safe(OpenMatrix);
            _run.Click += (s, e) => Safe(RunAgain);
            _showAll.Click += (s, e) => Safe(ShowAllClashes);
            _reset.Click += (s, e) => Safe(() =>
            {
                ResetView();
                Document doc = Current();
                string problem = doc == null ? null : _focus.WholeModel(doc);
                if (problem != null) { _detail.Text = "The view could not be reset: " + problem; }
            });
            _cancel.Click += (s, e) => Safe(CancelReading);
            _previous.Click += (s, e) => Safe(() => Step(-1));
            _next.Click += (s, e) => Safe(() => Step(1));
            _cards.StepRequested += d => Safe(() => Step(d));
            _cards.ShowAllRequested += () => Safe(ResetView);
            _rules.Click += (s, e) => Safe(EditRules);
            _cards.CardClicked += g => Safe(() => ToggleCard(g));
            _cards.ActionClicked += (a, p) => Safe(() => Act(a, p));
            _load.Tick += (s, e) => Safe(ReadSome);
            _watch.Tick += (s, e) => Safe(Watch);
            _watch.Start();
            _follow.Tick += (s, e) => Safe(Follow);
            _follow.Start();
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
                Logger.Error("nw", "Clashes panel: " + ex);
                _load.Stop();
                _count.Stop();
                _scan = null;
                _reader = null;
                _cancel.Visible = false;
                _summary.Text = "";
                _detail.Text = "Something went wrong: " + ex.Message + " Press Refresh.";
                try
                {
                    if (_running != null) { EndRun(); }
                }
                catch (Exception again) { Logger.Error("nw", "Clashes panel: " + again); }
            }
        }

        // ------------------------------------------------------------------ layout

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange();
        }

        private void Arrange()
        {
            if (_cards == null) { return; } // a resize while the controls are still being made
            float scale;
            using (Graphics g = CreateGraphics()) { scale = g.DpiX / 96f; }
            Func<int, int> px = v => (int)Math.Round(v * scale);
            int pad = px(8), width = Math.Max(px(200), Width - 2 * pad), button = px(30), half = (width - pad) / 2;
            int y = pad;
            _heading.SetBounds(pad, y, width - px(240), button);
            _runAll.SetBounds(pad + width - px(232), y, px(72), button);
            _matrix.SetBounds(pad + width - px(154), y, px(72), button);
            _refresh.SetBounds(pad + width - px(76), y, px(76), button);
            y += button + pad;
            if (_runLine.Visible)
            {
                _runLine.SetBounds(pad, y + px(6), width - (_stop.Visible ? px(80) : 0), px(20));
                _stop.SetBounds(pad + width - px(72), y, px(72), button);
                y += button + px(4);
            }
            y = ArrangeReplies(pad, y, width, px);
            if (_hasSwitch)
            {
                int tab = (width - px(64) - 2 * pad) / 2;
                _overviewTab.SetBounds(pad, y, tab, button);
                _cardsTab.SetBounds(pad + tab + pad, y, tab, button);
                _report.SetBounds(pad + width - px(64), y, px(64), button);
                y += button + pad;
            }
            if (_onOverview)
            {
                _overview.SetBounds(0, y, Width, Math.Max(0, Height - y));
                return;
            }
            _searchLabel.SetBounds(pad, y + px(4), px(56), px(20));
            _search.SetBounds(pad + px(60), y + px(2), width - px(96), button);
            _searchClear.SetBounds(pad + width - px(30), y, px(30), button);
            y += button + px(4);
            _tests.SetBounds(pad, y, width, button);
            y += _tests.Height + px(4);
            _testsLine.SetBounds(pad, y, width, px(20));
            y += px(20);
            if (_showEmpty.Visible)
            {
                _showEmpty.SetBounds(pad, y, width, px(22));
                y += px(22);
            }
            y += px(4);
            if (_pick != null)
            {
                _pickLine.SetBounds(pad, y + px(6), width - px(80), px(20));
                _pickClear.SetBounds(pad + width - px(72), y, px(72), button);
                y += button + pad;
            }
            _summary.SetBounds(pad, y, width, px(24));
            y += px(24);
            _detail.SetBounds(pad, y, width - (_cancel.Visible ? px(80) : 0), px(36));
            _cancel.SetBounds(pad + width - px(72), y, px(72), button);
            y += px(36) + px(4);
            _rulesLine.SetBounds(pad, y, width - px(72), button + px(4));
            _rules.SetBounds(pad + width - px(64), y, px(64), button);
            y += button + px(4) + pad;
            int third = (width - 2 * pad) / 3;
            _run.SetBounds(pad, y, third, button);
            _showAll.SetBounds(pad + third + pad, y, third, button);
            _reset.SetBounds(pad + 2 * (third + pad), y, width - 2 * (third + pad), button);
            y += button + pad;
            int footer = Height - button - pad;
            _cards.SetBounds(0, y, Width, Math.Max(0, footer - y - pad));
            _previous.SetBounds(pad, footer, half, button);
            _next.SetBounds(pad + half + pad, footer, half, button);
        }

        // ------------------------------------------------------------------ document and pane

        private static Document Current()
        {
            Document doc = Application.ActiveDocument;
            return doc == null || doc.IsClear ? null : doc;
        }

        private static string Key(Document doc)
        {
            if (doc == null) { return ""; }
            int models = 0;
            foreach (object model in (System.Collections.IEnumerable)doc.Models) { models++; }
            return doc.FileName + "|" + doc.Title + "|" + models.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Once a second: was the pane closed, or another document opened?</summary>
        private void Watch()
        {
            if (_running != null)
            {
                // Nothing is reloaded while the tests run; a closed pane or another document ends the run.
                if (!_stepping && (!PaneShown() || Key(Current()) != _documentKey)) { EndRun(); }
                return;
            }
            FeedWatch.PanelShown = PaneShown();
            if (!FeedWatch.PanelShown)
            {
                if (_focus.Active) { ResetView(); }
                return;
            }
            if (!_busy && Key(Current()) != _documentKey) { Reload(); return; }
            WatchReplies();
            // A test run in Clash Detective is saved for Revit too, without a click here.
            if (!_busy && ++_ticks % 5 == 0)
            {
                // While Revit has many tests run, one after the other: once, when it is quiet again.
                bool quiet = _runsSeen == ClashEdits.RunChanges;
                _runsSeen = ClashEdits.RunChanges;
                if (quiet && RunSinceRead()) { Reload(); return; }
            }
            if (_rulesSeen != ClashRulesStore.Changes) { RegroupIfRead(); } // saved by a tool
            if (!_busy && _onOverview && _overview.RulesChanged) { ShowPage(); }
        }

        /// <summary>Was a test run, added or removed since the list was read?</summary>
        private bool RunSinceRead()
        {
            Document doc = Current();
            IClashStore<ModelItem> store = doc == null || !NavisworksProduct.IsManage ? null : ClashLoader.Store(doc);
            if (store == null) { return false; }
            IList<ClashTestEntry> now = store.Tests();
            if (now.Count != _entries.Count) { return true; }
            for (int i = 0; i < now.Count; i++)
            {
                if (now[i].Id != _entries[i].Id || now[i].LastRun != _entries[i].LastRun) { return true; }
            }
            return false;
        }

        private void SaveForRevit(bool all)
        {
            Document doc = Current();
            string key = _documentKey;
            if (doc != null && _entries.Count > 0) { _saver.Start(doc, _entries, all, () => Key(Current()) == key); }
        }

        /// <summary>The pane's own state where it can be read: an auto-hidden pane is still open.</summary>
        private bool PaneShown()
        {
            object value;
            string problem;
            return LooseMember.TryRead(_plugin, "Visible", out value, out problem) && value is bool ? (bool)value : Visible;
        }

        /// <summary>The pane is being destroyed: take our colours off.</summary>
        internal void Shutdown()
        {
            FeedWatch.PanelShown = false;
            _runner.Stop();
            _count.Stop();
            _scan = null;
            try { AuditRun(); }
            catch (Exception ex) { Logger.Error("nw", "Clashes panel: " + ex); }
            _running = null;
            _watch.Stop();
            _follow.Stop();
            _load.Stop();
            _saver.Stop();
            _reader = null;
            _overview.Discard();
            _focus.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Shutdown();
                _watch.Dispose();
                _follow.Dispose();
                _load.Dispose();
                _runner.Dispose();
                _count.Dispose();
                _saver.Dispose();
                _rulesTip.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ reading

        private void Reload()
        {
            Document doc = Current();
            string key = Key(doc);
            bool sameDocument = key == _documentKey;
            _documentKey = key;
            Stop();
            _saver.Stop();
            _focus.Clear();
            _overview.Discard();
            if (!sameDocument)
            {
                _list.Clear();
                _selectedId = null;
                _emptyShown = null;
                _info = null;
                _runLine.Visible = false;
                _filling = true;
                try { _search.Text = ""; }
                finally { _filling = false; }
                _pick = null;
                _pageChosen = false;
                _overview.Reset();
            }
            _entries = new List<ClashTestEntry>();
            _count.Stop();
            _scan = null;

            if (!NavisworksProduct.IsManage) { Empty("Clash results need Navisworks Manage.", false); return; }
            if (doc == null) { Empty("Open a model to see its clashes.", true); return; }
            IClashStore<ModelItem> store = ClashLoader.Store(doc);
            if (store == null) { Empty(ClashLoader.Note ?? "Clash results are not available.", true); return; }

            _entries = store.Tests();
            if (!_entries.Any(t => t.Id == _selectedId))
            {
                if (_selectedId == null) { _pickFirstOpen = true; }
                _selectedId = _entries.Count > 0 ? _entries[0].Id : null;
            }
            FillTests();
            if (_entries.Count == 0) { Empty(NoTests, true); return; }
            // A new document opens on the Overview when there is more than one test; later the user's choice stays.
            if (!_pageChosen)
            {
                _onOverview = _entries.Count > 1;
                _pageChosen = true;
            }
            _cardsStale = true;
            ShowPage();
            SaveForRevit(false);
            StartCounting(new PanelSearch(_search.Text).Id.HasValue);
        }

        // ------------------------------------------------------------------ the list of tests and the search

        private bool EmptyShown { get { return _emptyShown ?? _entries.Count <= TestList.ShowAllUpTo; } }

        /// <summary>Fills the combo (order, switch, search) and the line under it.</summary>
        private void FillTests()
        {
            var search = new PanelSearch(_search.Text);
            _order = TestList.Order(_entries, _info, EmptyShown, _selectedId, search);
            _filling = true;
            try
            {
                var names = new object[_order.Count];
                int selected = -1;
                for (int i = 0; i < _order.Count; i++)
                {
                    names[i] = _entries[_order[i]].Name;
                    if (_entries[_order[i]].Id == _selectedId) { selected = i; }
                }
                _tests.BeginUpdate();
                try
                {
                    _tests.Items.Clear();
                    _tests.Items.AddRange(names);
                    _tests.SelectedIndex = selected;
                }
                finally { _tests.EndUpdate(); }
                _showEmpty.Checked = EmptyShown;
            }
            finally { _filling = false; }
            bool any = !_onOverview && TestList.AnyWithoutClashes(_entries, _info);
            if (any != _showEmpty.Visible)
            {
                _showEmpty.Visible = any;
                Arrange();
            }
            TestsLine(search);
        }

        private void TestsLine(PanelSearch search)
        {
            string text;
            if (_scan != null && search.Id.HasValue && !_infoHasIds) { text = "Looking for element " + search.Text + ": test " + (_scan.Done + 1) + " of " + _scan.Total; }
            else if (_info == null)
            {
                text = (_scan == null ? "Clashes not counted." : "Counting: test " + (_scan.Done + 1) + " of " + _scan.Total + ".")
                    + (search.Empty ? "" : " Search finds test names only until then.");
            }
            else if (search.Empty) { text = TestList.Line(_entries, _info); }
            else
            {
                int found = 0;
                foreach (ClashTestEntry t in _entries)
                {
                    TestInfo info;
                    if (search.Matches(t, _info.TryGetValue(t.Id, out info) ? info : null)) { found++; }
                }
                text = found == 1 ? "1 test matches." : found.ToString("N0", CultureInfo.CurrentCulture) + " tests match.";
            }
            _testsLine.Text = text;
            _rulesTip.SetToolTip(_testsLine, text);
        }

        /// <param name="ids">Element ids too, for a search by number.</param>
        private void StartCounting(bool ids)
        {
            _count.Stop();
            _scan = null;
            Document doc = Current();
            IClashStore<ModelItem> store = doc == null ? null : ClashLoader.Store(doc);
            if (store == null || _entries.Count == 0) { return; }
            _scan = new TestScan<ModelItem>(store, _entries, ids ? new NavisModel(doc) : null);
            _infoHasIds = _infoHasIds && _info != null && !ids;
            _count.Start();
            TestsLine(new PanelSearch(_search.Text));
        }

        private void CountSome()
        {
            if (_scan == null) { _count.Stop(); return; }
            if (_busy) { return; }
            if (Key(Current()) != _documentKey) { Reload(); return; }
            var watch = Stopwatch.StartNew();
            _scan.Read(() => watch.ElapsedMilliseconds < SliceMs);
            if (!_scan.Finished) { TestsLine(new PanelSearch(_search.Text)); return; }
            _count.Stop();
            _info = _scan.Tests;
            _infoHasIds = _scan.WithIds;
            _scan = null;
            string first = _pickFirstOpen ? TestList.FirstOpen(_entries, _info) : null;
            _pickFirstOpen = false;
            bool other = first != null && first != _selectedId;
            if (other) { _selectedId = first; }
            FillTests();
            if (!other) { return; }
            _cardsStale = true;
            if (!_onOverview) { StartReading(); }
        }

        private void TestPicked()
        {
            int i = _tests.SelectedIndex;
            if (i < 0 || i >= _order.Count) { return; }
            _selectedId = _entries[_order[i]].Id;
            _pickFirstOpen = false;
            StartReading();
        }

        private void SearchChanged()
        {
            var search = new PanelSearch(_search.Text);
            bool idsComing = _scan != null && _scan.WithIds;
            if (search.Id.HasValue && !idsComing && !(_info != null && _infoHasIds)) { StartCounting(true); }
            FillTests();
            if (_reader == null || !_reader.Finished || _busy) { return; }
            ShowCards();
            _cards.Rebuild();
        }

        /// <summary>The cards of the selected test that the search leaves.</summary>
        private void ShowCards()
        {
            var search = new PanelSearch(_search.Text);
            IList<PanelGroup<ModelItem>> shown = search.Cards(_groups, TestName());
            _list.Set(shown, _ruled, _attention);
            _summary.Text = search.Empty || _groups.Count == 0 ? _list.Summary
                : shown.Count.ToString("N0", CultureInfo.CurrentCulture) + " of " + _groups.Count.ToString("N0", CultureInfo.CurrentCulture) + " groups match";
            _cards.Message = _reader.Total == 0 ? "This test has no results. Press Run again."
                : _groups.Count > 0 && shown.Count == 0 ? "No card of this test matches the search. Pick a test in the list."
                : _filtered == 0 ? "No clashes for this selection." : _list.Rows.Count == 0 ? "Everything here is approved or resolved." : null;
            if (_list.Open == null) { _focus.Clear(); }
        }

        // ------------------------------------------------------------------ Overview | Test cards

        private void SwitchTo(bool overview)
        {
            if (_busy || overview == _onOverview) { return; }
            _onOverview = overview;
            // The switch at the top shows all cards of the test; a filtered list comes from a click in the Overview.
            if (!overview && _pick != null)
            {
                _pick = null;
                RegroupIfRead();
            }
            ShowPage();
        }

        /// <summary>Brings the chosen page to the front and reads what it still needs.</summary>
        private void ShowPage()
        {
            _hasSwitch = true;
            _matrix.Visible = true;
            _overviewTab.Visible = true;
            _cardsTab.Visible = true;
            _report.Visible = true;
            _overviewTab.BackColor = _onOverview ? PanelTheme.Accent : PanelTheme.Card;
            _cardsTab.BackColor = _onOverview ? PanelTheme.Card : PanelTheme.Accent;
            _overview.Visible = _onOverview;
            _runAll.Visible = true;
            foreach (Control c in CardControls()) { c.Visible = !_onOverview; }
            _showEmpty.Visible = !_onOverview && TestList.AnyWithoutClashes(_entries, _info);
            _cancel.Visible = !_onOverview && _reader != null && !_reader.Finished;
            _pickLine.Visible = _pickClear.Visible = !_onOverview && _pick != null;
            Arrange();

            if (_onOverview)
            {
                _load.Stop();
                if (_focus.Active) { ResetView(); }
                Document doc = Current();
                string key = _documentKey;
                if (doc != null) { _overview.Open(doc, () => Key(Current()) == key); }
                return;
            }
            _overview.Pause();
            if (_cardsStale) { StartReading(); }
            else if (_reader != null && !_reader.Finished) { _load.Start(); }
        }

        private Control[] CardControls()
        {
            return new Control[] { _searchLabel, _search, _searchClear, _testsLine, _tests, _summary, _detail, _rulesLine, _rules, _run, _showAll, _reset, _cards, _previous, _next };
        }

        /// <summary>A test clicked in the Overview, with its discipline filter.</summary>
        private void OpenTest(string id)
        {
            if (_busy) { return; }
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Id != id) { continue; }
                _selectedId = id;
                _pickFirstOpen = false;
                FillTests();
                _pick = _overview.Pick;
                _pickLine.Text = _pick == null ? "" : "Only " + _overview.PickText;
                _onOverview = false;
                _cardsStale = true;
                ShowPage();
                return;
            }
            Reload(); // the test is gone
        }

        /// <summary>Search sets and clash tests from the project's clash matrix.</summary>
        private void OpenMatrix()
        {
            Document doc = Current();
            if (doc == null || _busy) { return; }
            _busy = true;
            bool created;
            try
            {
                using (var window = new MatrixWindow(doc))
                {
                    window.ShowDialog();
                    created = window.Made;
                }
            }
            finally { _busy = false; }
            if (created) { Reload(); }
        }

        /// <summary>The clashes as one HTML file, to sort, filter and mail.</summary>
        private void OpenReport()
        {
            Document doc = Current();
            if (doc == null || _busy || _running != null || Key(doc) != _documentKey) { return; }
            _busy = true;
            try
            {
                using (var window = new ReportWindow(doc, SelectedEntry(), () => Key(Current()) == _documentKey))
                {
                    window.ShowDialog();
                    if (window.TookPictures && _focus.Active) { ResetView(); } // the pictures took the card's colours off
                }
            }
            finally { _busy = false; }
        }

        private void ClearPick()
        {
            _pick = null;
            _overview.ClearPick();
            _pickLine.Visible = _pickClear.Visible = false;
            Arrange();
            RegroupIfRead();
        }

        private void EditDisciplines()
        {
            Document doc = Current();
            if (doc == null || _busy) { return; }
            _busy = true;
            try
            {
                IList<string> files = new ModelLookup<ModelItem>(new NavisModel(doc)).Files;
                using (var window = new DisciplinesWindow(NavisRules.DisciplinesFor(doc), files))
                {
                    window.ShowDialog();
                    if (window.Saved) { NavisRules.AuditDisciplines(doc, window.Path); }
                }
            }
            finally { _busy = false; }
            if (Key(Current()) != _documentKey) { return; }
            _overview.LoadDisciplines(doc);
            _overview.Redraw();
        }

        private void Empty(string message, bool canRefresh)
        {
            _list.Clear();
            _summary.Text = "";
            _detail.Text = "";
            RulesLine("", "", false);
            _rules.Visible = Current() != null;
            _onOverview = false;
            _hasSwitch = false;
            _pick = null;
            foreach (Control c in new Control[] { _tests, _run, _showAll, _reset, _previous, _next, _overviewTab, _cardsTab, _overview, _pickLine, _pickClear,
                _runAll, _searchLabel, _search, _searchClear, _testsLine, _showEmpty, _report })
            {
                c.Visible = false;
            }
            foreach (Control c in new Control[] { _summary, _detail, _rulesLine, _cards }) { c.Visible = true; }
            _refresh.Visible = canRefresh;
            _matrix.Visible = Current() != null && NavisworksProduct.IsManage;
            _cards.Message = message;
            Arrange();
        }

        private string SelectedTest()
        {
            return SelectedEntry() == null ? null : _selectedId;
        }

        private ClashTestEntry SelectedEntry()
        {
            foreach (ClashTestEntry t in _entries) { if (t.Id == _selectedId) { return t; } }
            return null;
        }

        private void StartReading()
        {
            Document doc = Current();
            string id = SelectedTest();
            if (doc == null || id == null) { return; }
            Stop();
            _focus.Clear();
            _cardsStale = false;
            IClashStore<ModelItem> store = ClashLoader.Store(doc);
            _reader = new PanelReader<ModelItem>(store, new NavisModel(doc), ClashArgs.FindTest(store.Tests(), id));
            foreach (Control c in new Control[] { _tests, _refresh, _run, _showAll, _reset, _previous, _next, _rules }) { c.Visible = true; }
            _pickLine.Visible = _pickClear.Visible = _pick != null;
            _list.Set(new List<PanelGroup<ModelItem>>());
            Note(null, null);
            _cards.Message = "Reading\u2026";
            _summary.Text = "Reading clashes";
            _cancel.Visible = true;
            Progress();
            Arrange();
            _load.Start();
        }

        private void Progress()
        {
            _detail.Text = _reader.Done.ToString("N0", CultureInfo.CurrentCulture) + " of " + _reader.Total.ToString("N0", CultureInfo.CurrentCulture);
        }

        private void ReadSome()
        {
            if (_reader == null || _busy) { return; }
            if (Key(Current()) != _documentKey) { Reload(); return; }
            var watch = Stopwatch.StartNew();
            _reader.Read(() => watch.ElapsedMilliseconds < SliceMs);
            Progress();
            if (!_reader.Finished) { return; }
            _load.Stop();
            _cancel.Visible = false;
            Arrange();
            Regroup();
        }

        private void CancelReading()
        {
            Stop();
            _summary.Text = "Stopped";
            _detail.Text = "Press Refresh to read the clashes.";
            _cards.Message = "";
        }

        private void Stop()
        {
            _load.Stop();
            _reader = null;
            _cancel.Visible = false;
        }

        private void Regroup()
        {
            Document doc = Current();
            if (doc == null) { return; }
            _rulesSeen = ClashRulesStore.Changes;
            ClashRulesFile file = NavisRules.For(doc).Load();
            string test = TestName();
            var rules = new PanelRules<ModelItem>(file.Rules, test, new NavisSetStore(doc), new NavisModel(doc));
            IList<PanelClash<ModelItem>> clashes = _reader.Clashes;
            if (_pick != null)
            {
                clashes = DisciplineCards.Filter(clashes, new ModelLookup<ModelItem>(new NavisModel(doc)), _overview.Disciplines, _pick);
            }
            bool ruled = rules.Ruled;
            string problem = file.Problem;
            List<PanelGroup<ModelItem>> groups;
            try { groups = rules.Build(clashes); }
            catch (Exception ex)
            {
                // Most likely a search set of a rule could not be run: show the clashes without priorities and say why.
                Logger.Error("nw", "Applying the clash rules: " + ex);
                problem = "The rules could not be applied: " + ex.Message;
                ruled = false;
                groups = PanelGrouping.Build(clashes);
            }
            _groups = groups;
            _ruled = ruled;
            _attention = rules.MarksAttention;
            _filtered = clashes.Count;
            ClashTestEntry entry = SelectedEntry();
            if (entry != null)
            {
                // Revit gets the whole test, not the part a click in the Overview left over.
                _saver.Save(doc, entry, _pick == null || problem != null ? groups : rules.Build(_reader.Clashes),
                    problem != null ? PanelGrouping.Build(_reader.Clashes, null, true) : rules.Build(_reader.Clashes, true));
            }
            int open = 0;
            foreach (PanelClash<ModelItem> c in clashes) { if (c.Open) { open++; } }
            _detail.Text = OverviewText.Clashes(clashes.Count) + (_pick == null ? " in this test, " : " for this selection, ")
                + open.ToString("N0", CultureInfo.CurrentCulture) + " open.";
            ShowCards();
            // Its counts are known now; the order of the list does not jump under the user for it.
            TestInfo info;
            if (entry != null && _info != null && _info.TryGetValue(entry.Id, out info))
            {
                int all = 0;
                foreach (PanelClash<ModelItem> c in _reader.Clashes) { if (c.Open) { all++; } }
                info.Open = all;
                info.Total = _reader.Total;
                TestsLine(new PanelSearch(_search.Text));
            }

            // The path in use is always shown: on the line when there are rules, else in its tooltip.
            if (problem != null) { RulesLine(problem, problem, true); }
            else if (!ruled) { RulesLine("No priority rules set for this project", file.Path ?? "", false); }
            else if (rules.MissingSets.Count > 0)
            {
                string missing = "Search set not found: " + string.Join(", ", rules.MissingSets.ToArray()) + ". Rules: " + file.Path;
                RulesLine(missing, missing, true);
            }
            else { RulesLine("Rules: " + file.Path, file.Path, false); }
        }

        private void RulesLine(string text, string tip, bool warning)
        {
            _rulesLine.Text = text;
            _rulesLine.ForeColor = warning ? PanelTheme.Warning : PanelTheme.Muted;
            _rulesTip.SetToolTip(_rulesLine, tip);
        }

        private string TestName()
        {
            ClashTestEntry entry = SelectedEntry();
            return entry == null ? "" : entry.Name;
        }

        private void EditRules()
        {
            Document doc = Current();
            if (doc == null || _busy) { return; }
            _busy = true;
            try
            {
                using (var window = new RulesWindow(NavisRules.For(doc)))
                {
                    window.ShowDialog();
                    if (window.Saved) { NavisRules.Audit(doc, window.File); }
                }
            }
            finally { _busy = false; }
            RegroupIfRead();
        }

        /// <summary>After the rules changed: only when a test has been read completely.</summary>
        private void RegroupIfRead()
        {
            if (_reader == null || !_reader.Finished || _busy) { return; }
            Regroup();
            _cards.Rebuild();
        }

        // ------------------------------------------------------------------ cards

        private void ToggleCard(PanelGroup<ModelItem> group)
        {
            if (_list.OpenKey == group.Key)
            {
                _list.Close();
                _focus.Clear();
                _cards.Rebuild();
                return;
            }
            _list.Select(group.Key);
            ShowClash(group);
        }

        private void Step(int direction)
        {
            PanelGroup<ModelItem> group = _list.Step(direction);
            if (group != null) { ShowClash(group); }
        }

        private void ShowClash(PanelGroup<ModelItem> group)
        {
            _cards.Rebuild();
            _cards.ShowOpenCard();
            Document doc = Current();
            if (doc == null || Key(doc) != _documentKey) { Reload(); return; }
            // Clash Detective first: it moves the view and colours too, and ours has to win.
            string there = SelectInDetective(doc, group);
            string problem = _focus.Show(doc, Items(group, true), Items(group, false)) ?? there;
            if (problem != null) { _detail.Text = problem; }
        }

        private static IList<ModelItem> Items(PanelGroup<ModelItem> group, bool first)
        {
            var items = new List<ModelItem>();
            foreach (ElementInfo<ModelItem> e in group.Elements(first)) { items.Add(e.Item); }
            return items;
        }

        /// <summary>The first clash of the card, selected in Navisworks' own clash window when it is open.</summary>
        private string SelectInDetective(Document doc, PanelGroup<ModelItem> group)
        {
            ClashTestEntry test = SelectedEntry();
            if (test == null || group.Clashes.Count == 0) { return null; }
            try
            {
                var select = ClashLoader.Store(doc) as IClashSelect;
                if (select == null) { return null; }
                string said = select.SelectInHost(test.Id, group.Clashes[0].Id);
                _host.Own(select.SelectedInHost());
                _wanted = null;
                return said;
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Selecting in Clash Detective: " + ex);
                return null;
            }
        }

        /// <summary>The clash the user clicked in Clash Detective and that is not shown yet, or null.</summary>
        private string _wanted;
        private bool _wantedTest;

        /// <summary>
        /// A clash clicked in Clash Detective, which shows it with its own colours and camera: its test and card open here
        /// and our view comes back.
        /// </summary>
        private void Follow()
        {
            if (_busy || _running != null || !PaneShown()) { return; }
            Document doc = Current();
            if (doc == null || Key(doc) != _documentKey) { return; }
            var select = ClashLoader.Store(doc) as IClashSelect;
            string clicked = select == null ? null : _host.See(select.SelectedInHost(), select.HostInFront());
            if (clicked != null) { _wanted = clicked; _wantedTest = false; }
            if (_wanted == null || !_onOverview && (_reader == null || !_reader.Finished)) { return; }
            if (!_onOverview && ShowWanted(doc)) { return; }
            string test = null;
            if (!_wantedTest) { test = TestOf(ClashLoader.Store(doc)); }
            if (test == null || test == _selectedId && !_onOverview)
            {
                // A group of one clash of this test is found by the clash.
                if (test == null || !ShowWanted(doc)) { _detail.Text = "The clash you clicked in Clash Detective is not in this list: a search or filter hides it, or the test was run again."; }
                _wanted = null;
                return;
            }
            _wantedTest = true;
            OpenTest(test);
        }

        /// <summary>The test of the clicked clash; for a group its first clash is wanted from then on.</summary>
        private string TestOf(IClashStore<ModelItem> store)
        {
            foreach (ClashTestEntry t in store.Tests())
            {
                foreach (ClashResultEntry r in store.Results(t))
                {
                    if (!string.Equals(r.Id, _wanted, StringComparison.OrdinalIgnoreCase) && !string.Equals(r.GroupId, _wanted, StringComparison.OrdinalIgnoreCase)) { continue; }
                    _wanted = r.Id;
                    return t.Id;
                }
            }
            return null;
        }

        private bool ShowWanted(Document doc)
        {
            PanelGroup<ModelItem> group = _groups.FirstOrDefault(g => g.Clashes.Any(c => string.Equals(c.Id, _wanted, StringComparison.OrdinalIgnoreCase)));
            if (group == null) { return false; }
            _wanted = null;
            _list.Select(group.Key);
            _cards.Rebuild();
            _cards.ShowOpenCard();
            string problem = _focus.Show(doc, Items(group, true), Items(group, false));
            if (problem != null) { _detail.Text = problem; }
            return true;
        }

        private const int MostItems = 2000;

        /// <summary>All clashes of the test at once, as the search and the Overview filter leave them.</summary>
        private void ShowAllClashes()
        {
            Document doc = Current();
            if (doc == null || _groups.Count == 0) { return; }
            if (Key(doc) != _documentKey) { Reload(); return; }
            _list.Close();
            _cards.Rebuild();
            var red = new List<ModelItem>();
            var green = new List<ModelItem>();
            int cards = 0;
            foreach (PanelGroup<ModelItem> g in _groups)
            {
                if (red.Count + green.Count >= MostItems) { break; }
                red.AddRange(Items(g, true));
                green.AddRange(Items(g, false));
                cards++;
            }
            string problem = _focus.Show(doc, red, green);
            _detail.Text = problem ?? (cards < _groups.Count ? "Showing the first " + cards + " of " + _groups.Count + " groups." : "Showing all " + cards + (cards == 1 ? " group." : " groups."))
                + " Reset view takes the colours off.";
        }

        private void ResetView()
        {
            _focus.Clear();
            _list.Close();
            _cards.Rebuild();
        }

        // ------------------------------------------------------------------ changes

        private void Act(CardAction action, Point at)
        {
            if (_busy || _list.Open == null) { return; }
            if (action == CardAction.ShowInRevit)
            {
                ShowInRevitClicked(at);
                return;
            }
            if (action == CardAction.Status)
            {
                var menu = new ContextMenuStrip();
                foreach (string status in ClashStatus.All)
                {
                    string chosen = status;
                    menu.Items.Add(chosen).Click += (s, e) => Safe(() => Busy(group =>
                        Change(group, () => new SetClashStatusOp<ModelItem>(), "status", chosen, c => c.Status = chosen)));
                }
                menu.Show(_cards, at);
                return;
            }
            if (action == CardAction.Assign) { Busy(Assign); return; }
            Busy(group =>
            {
                string count = group.Clashes.Count == 1 ? "1 clash" : group.Clashes.Count + " clashes";
                string text = TextPrompt.Ask("Comment", "Comment to add to " + count + ":", CommentClashOp<ModelItem>.MaxComment);
                if (text == null || text.Trim().Length == 0) { return; }
                Change(group, () => new CommentClashOp<ModelItem>(), "comment", text.Trim(), null);
            });
        }

        private void Assign(PanelGroup<ModelItem> group)
        {
            Document doc = Current();
            if (doc == null) { return; }
            // Filled in only when all clashes of the card have the same one.
            string current = group.Clashes[0].AssignedTo ?? "";
            if (group.Clashes.Any(c => (c.AssignedTo ?? "") != current)) { current = ""; }
            var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string count = group.Clashes.Count == 1 ? "1 clash" : group.Clashes.Count + " clashes";
            string text = AssignPrompt.Ask("Assign " + count + " to:", current, NavisRules.AssignNames(doc), NavisRules.RemovableNames(doc),
                name => NavisRules.ForgetName(doc, name), removed);
            if (text == null) { return; }
            string value = text.Trim();
            // Only a name typed now is remembered, after the assignment was saved.
            bool typed = !removed.Contains(value) && !string.Equals(value, current.Trim(), StringComparison.OrdinalIgnoreCase);
            Change(group, () => new AssignClashOp<ModelItem>(), "assigned_to", value, c => c.AssignedTo = value,
                typed ? () => NavisRules.RememberName(doc, value) : (Func<string>)null);
        }

        /// <summary>Runs an action on the open card with the watch and the reader held off (dialogs pump messages).</summary>
        private void Busy(Action<PanelGroup<ModelItem>> action)
        {
            PanelGroup<ModelItem> open = _list.Open;
            if (_busy || open == null) { return; }
            _busy = true;
            try { action(open); }
            finally { _busy = false; }
        }

        /// <summary>One write through the same path as the tools: settings switches, undo step, audit log.</summary>
        private void Change(PanelGroup<ModelItem> group, Func<IWriteOp<IClashStore<ModelItem>>> op, string argument, string value,
            Action<PanelClash<ModelItem>> remember, Func<string> after = null)
        {
            Document doc = Current();
            string test = SelectedTest();
            if (doc == null || test == null || _reader == null || Key(doc) != _documentKey) { return; }
            IList<string> ids = group.Ids;
            if (ids.Count > PanelActions.ConfirmAbove && MessageBox.Show("This changes " + ids.Count + " clashes. Continue?", "BIMRadar Clashes",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                _detail.Text = "Saving\u2026";
                _detail.Refresh();
                bool followed = _editsSeen == ClashEdits.Changes;
                PanelActions.Run(NavisWrites.Runner<IClashStore<ModelItem>>(), ClashLoader.Store(doc), NavisWrites.Scope(doc), doc.Title,
                    op, test, ids, argument, value);
                if (followed) { _editsSeen = ClashEdits.Changes; } // our own change is shown below
            }
            catch (RpcException ex)
            {
                _detail.Text = "Not saved.";
                MessageBox.Show(ex.Message, "BIMRadar Clashes");
                return;
            }
            _overview.Discard(); // its counts have changed
            if (_scan != null) { StartCounting(_scan.WithIds); } // it may hold results from before the edit
            if (remember != null) { foreach (PanelClash<ModelItem> c in group.Clashes) { remember(c); } }
            // Before the regroup, which saves the list of names for Revit.
            string problem = after == null ? null : after();
            Regroup();
            if (_list.Open == null) { _focus.Clear(); }
            _detail.Text = "Saved " + ids.Count + (ids.Count == 1 ? " clash." : " clashes.")
                + (problem == null ? "" : " Name not remembered: " + problem);
            _rulesTip.SetToolTip(_detail, _detail.Text);
        }

        // ------------------------------------------------------------------ Show in Revit

        private void ShowInRevitClicked(Point at)
        {
            PanelGroup<ModelItem> group = _list.Open;
            Document doc = Current();
            if (_looking || group == null) { return; }
            if (doc == null || Key(doc) != _documentKey) { Reload(); return; }
            // Everything from the model is read here, on the main thread; only plain text goes to the background.
            ShowRequest request = RevitTargets.Collect(group, new NavisModel(doc));
            Look(group.Key, request, new List<int>(), at);
        }

        private void Look(string key, ShowRequest request, List<int> chosen, Point at)
        {
            _looking = true;
            Note(key, "Looking in Revit\u2026");
            Task.Run(() =>
            {
                ShowOutcome outcome;
                try { outcome = RevitLink.Finder().Run(request, chosen); }
                catch (Exception ex)
                {
                    Logger.Error("nw", "Show in Revit: " + ex);
                    outcome = new ShowOutcome { Message = "Could not ask Revit: " + ex.Message };
                }
                try { BeginInvoke((Action)(() => Safe(() => Looked(key, request, chosen, at, outcome)))); }
                catch (InvalidOperationException) { _looking = false; } // the panel was closed meanwhile
            });
        }

        private void Looked(string key, ShowRequest request, List<int> chosen, Point at, ShowOutcome outcome)
        {
            _looking = false;
            string message = outcome.Message;
            if (outcome.Selected && !(outcome.ActivatePid.HasValue && RevitLink.BringToFront(outcome.ActivatePid.Value)))
            {
                message += "\nSwitch to Revit to see them.";
            }
            Note(key, message);
            if (outcome.Choices == null || _list.OpenKey != key) { return; }
            var menu = new ContextMenuStrip();
            foreach (RevitChoice choice in outcome.Choices)
            {
                int pid = choice.Pid;
                menu.Items.Add(choice.Label).Click += (s, e) => Safe(() =>
                {
                    if (_looking) { return; }
                    Look(key, request, new List<int>(chosen) { pid }, at);
                });
            }
            menu.Show(_cards, at);
        }

        private void Note(string key, string note)
        {
            _cards.SetRevit(key, note, _looking);
        }

        // ------------------------------------------------------------------ Run all

        private void StartRunAll()
        {
            Document doc = Current();
            if (doc == null || _busy || _running != null || Key(doc) != _documentKey) { return; }
            IClashStore<ModelItem> store = ClashLoader.Store(doc);
            if (store == null) { return; }
            IList<ClashTestEntry> tests = store.Tests();
            if (tests.Count == 0) { return; }
            string denied = ClashRunAll.Denied(new SettingsStore(SettingsStore.DefaultPath()).Load());
            if (denied != null) { MessageBox.Show(denied, "BIMRadar Clashes"); return; }

            bool? onlyNew;
            _busy = true;
            try
            {
                int changed = ClashRunAll.Queue(tests, true).Count;
                onlyNew = RunAllPrompt.Ask(ClashRunAll.Question(tests), changed > 0, changed < tests.Count);
            }
            finally { _busy = false; }
            if (!onlyNew.HasValue || Key(Current()) != _documentKey) { return; }

            // Everything that reads results stops: a run replaces them.
            Stop();
            _saver.Stop();
            _count.Stop();
            _scan = null;
            _overview.Discard();
            ResetView();
            _list.Clear();
            _groups = new List<PanelGroup<ModelItem>>();
            _summary.Text = "";
            _detail.Text = "";
            _cards.Message = "Running the tests\u2026";

            _onlyNew = onlyNew.Value;
            _runTitle = doc.Title;
            _running = new ClashRunAll(ClashRunAll.Queue(tests, _onlyNew),
                test => ClashRunAll.InOneStep(NavisWrites.Scope(doc), () => store.RunTest(test)));
            _busy = true;
            Lock(true);
            _runLine.Text = _running.Progress;
            _runLine.Visible = _stop.Visible = true;
            Arrange();
            _runner.Start();
        }

        /// <summary>One test per tick, so that Navisworks can repaint and take the Stop click in between.</summary>
        private void RunSome()
        {
            // A run can let messages through: never two at once.
            if (_running == null || _stepping) { return; }
            if (!_running.Finished && Key(Current()) == _documentKey)
            {
                _runLine.Text = _running.Progress;
                _rulesTip.SetToolTip(_runLine, _runLine.Text);
                _runLine.Refresh();
                _stepping = true;
                try
                {
                    string name = _running.Next.Name;
                    Exception problem = _running.Step();
                    if (problem != null) { Logger.Error("nw", "Run all, test '" + name + "': " + problem); }
                }
                finally { _stepping = false; }
                if (_running == null || !_running.Finished && Key(Current()) == _documentKey) { return; }
            }
            EndRun();
        }

        private void EndRun()
        {
            ClashRunAll run = _running;
            if (run == null) { return; }
            _runner.Stop();
            bool sameDocument = Key(Current()) == _documentKey;
            if (!sameDocument) { run.Stop(); }
            AuditRun();
            _running = null;
            _busy = false;
            Lock(false);
            _stop.Visible = false;
            _runLine.Text = run.Summary;
            _rulesTip.SetToolTip(_runLine, _runLine.Text);
            _runLine.Visible = sameDocument;
            if (sameDocument && run.Ran > 0) { NavisHistory.Record(Current()); }
            _pickFirstOpen = sameDocument;
            _info = null; // counted again: the old numbers are from before the run
            Reload();
            if (sameDocument && run.Failed.Count > 0) { MessageBox.Show(run.Summary + "\n\n" + run.FailedList, "BIMRadar Clashes"); }
        }

        private void AuditRun()
        {
            if (_running == null) { return; }
            _running.Stop();
            string problem = new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()).Write(_running.Audit(_runTitle, Environment.UserName, _onlyNew));
            if (problem != null) { Logger.Error("nw", "Run all: " + problem); }
        }

        /// <summary>While the tests run only Stop works.</summary>
        private void Lock(bool locked)
        {
            foreach (Control c in new Control[] { _runAll, _matrix, _refresh, _overviewTab, _cardsTab, _search, _searchClear, _tests, _showEmpty, _pickClear,
                _rules, _cancel, _run, _showAll, _reset, _cards, _previous, _next, _overview, _report })
            {
                c.Enabled = !locked;
            }
        }

        private void RunAgain()
        {
            Document doc = Current();
            string test = SelectedTest();
            if (doc == null || test == null || _busy) { return; }
            Stop();
            _count.Stop();
            _scan = null;
            _busy = true;
            try
            {
                ResetView();
                _summary.Text = "Running the test\u2026";
                _detail.Text = "";
                Refresh();
                // No question: the review work of the clashes is kept on a new run.
                NavisWrites.Run<IClashStore<ModelItem>>(doc, ClashLoader.Store(doc), new RunClashTestOp<ModelItem>(),
                    new Dictionary<string, object> { { "test", test }, { "dry_run", false } });
            }
            catch (RpcException ex)
            {
                MessageBox.Show(ex.Message, "BIMRadar Clashes");
            }
            finally { _busy = false; }
            Reload();
        }
    }
}
