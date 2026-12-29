using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BIMRadar.Mcp.Revit.Tools.ViewTools;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>What the pane asks Revit to show: one card, or many at once.</summary>
    internal sealed class ClashShow
    {
        internal string Key;
        internal List<object> First, Second;
        internal double[] MinMm, MaxMm;
        /// <summary>Cut around all elements, not where the two sides meet.</summary>
        internal bool Everything;
        /// <summary>How clear the rest is, in percent.</summary>
        internal int Surroundings;
        /// <summary>How see-through the clashing elements are, in percent.</summary>
        internal int Items;
        /// <summary>How far the section box reaches around the clash.</summary>
        internal int AroundMm;
        /// <summary>The colours by priority, and whether they are wanted.</summary>
        internal List<ColorGroup> Colors;
        internal bool ByPriority;
        /// <summary>A sentence to say when it is shown.</summary>
        internal string Said;
    }

    /// <summary>
    /// The clash cards in Revit: what the Clashes panel in Navisworks saved, for the open model only. It never touches
    /// the model itself: a click only asks <see cref="ClashesPanel"/> to show clashes, and answers go to Navisworks.
    /// </summary>
    internal sealed partial class ClashesPane : UserControl
    {
        private const int CardsPerPage = 200;
        private static readonly Brush Back = Solid("#203040"), CardBack = Solid("#283A4E"), Line = Solid("#607080"), Ink = Solid("#F0F4F8"),
            Muted = Solid("#B0BCCA"), Warning = Solid("#F5B840"), Accent = Solid("#3080F0"), Red = Solid("#E1233C"), Green = Solid("#28C846");

        private readonly ClashFeedStore _store = new ClashFeedStore(ClashFeedStore.DefaultRoot());
        private readonly Action<ClashShow> _show;
        private readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        private readonly ComboBox _tests = new ComboBox { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(6, 4, 6, 4) };
        private readonly TextBlock _summary = Text("", 14, Ink, true);
        private readonly TextBlock _detail = Text("", 12, Muted, false);
        private readonly TextBlock _note = Text("", 12, Muted, false);
        private readonly StackPanel _cards = new StackPanel();
        private readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly Button _previous, _next, _undo, _overviewTab, _cardsTab, _openCards, _closedCards;
        private readonly Action<ModelCard, bool> _select;
        private readonly Action<List<ModelTest>> _check;
        private readonly Grid _steps = new Grid { Margin = new Thickness(0, 8, 0, 0) }, _tabs = Halves(), _states = Halves();
        private readonly StackPanel _cardTools = new StackPanel();
        /// <summary>The first page: all tests of this model. Closed: the approved and resolved cards.</summary>
        private bool _onOverview = true, _closed;
        private readonly TextBox _search = new TextBox { Padding = new Thickness(4, 3, 4, 3) };
        private readonly Button _showAll, _showMore, _report;
        private SearchText _words = new SearchText("");
        private ClashShow _last;
        private readonly WrapPanel _actions;
        private readonly StackPanel _fadeRow;
        private readonly TextBlock _itemsState = Text("", 12, Ink, false), _fadeState = Text("", 12, Ink, false);
        private readonly Button _look;
        /// <summary>The user opened the view settings.</summary>
        private bool _lookOpen;
        /// <summary>Left: hidden or see-through; right: solid.</summary>
        private readonly Slider _fade = new Slider { Minimum = 100 - ShowClashView.MaxGhost, Maximum = 98, SmallChange = 2, LargeChange = 10 };
        private readonly Slider _items = new Slider { Minimum = 100 - ShowClashView.MaxItems, Maximum = 100 - ShowClashView.SolidTransparency, SmallChange = 2, LargeChange = 10 };
        /// <summary>In half metres.</summary>
        private readonly Slider _around = new Slider { Minimum = 1, Maximum = 30, SmallChange = 1, LargeChange = 4, IsSnapToTickEnabled = true, TickFrequency = 1 };
        private readonly TextBlock _aroundState = Text("", 12, Ink, false);
        private readonly CheckBox _byPriority = new CheckBox { Content = "Colour by priority", Foreground = Ink, Margin = new Thickness(0, 0, 0, 8) };
        private readonly DispatcherTimer _fadeWait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        /// <summary>Cards with an element that is not in the model any more, and which item it is.</summary>
        private Dictionary<string, string> _gone = new Dictionary<string, string>(StringComparer.Ordinal);

        private List<ClashFeed> _feeds = new List<ClashFeed>();
        /// <summary>The tests of this model, and those the search leaves.</summary>
        private List<ModelTest> _all = new List<ModelTest>(), _found = new List<ModelTest>();
        private readonly Dictionary<string, Border> _borders = new Dictionary<string, Border>(StringComparer.Ordinal);
        private string _title, _path, _stamp;
        private string _testKey, _cardKey;
        private int _pages = 1;
        private bool _loading, _filling;

        /// <param name="show">Asks Revit to show a card.</param>
        /// <param name="select">Asks Revit to select item 1 (true) or item 2 of a card.</param>
        /// <param name="matrix">Asks Revit to open the clash matrix window.</param>
        /// <param name="update">Asks Revit to export the NWC again and update Navisworks.</param>
        /// <param name="run">Asks Revit to run clash tests in Navisworks; the test in the list, or null.</param>
        /// <param name="check">Asks Revit which elements of the cards were deleted.</param>
        /// <param name="change">Asks Revit to choose another NWC file or view.</param>
        internal ClashesPane(Action<ClashShow> show, Action<ModelCard, bool> select, Action matrix, Action update, Action change, Action<ModelTest> run,
            Action<List<ModelTest>> check)
        {
            _show = show;
            _select = select;
            _check = check;
            Background = Back;
            Foreground = Ink;
            FontFamily = new FontFamily("Segoe UI");
            Focusable = true;

            _previous = MakeButton("\u2039 Previous", () => Step(-1));
            _next = MakeButton("Next \u203A", () => Step(1));
            Split(_steps);
            Grid.SetColumn(_next, 2);
            _steps.Children.Add(_previous);
            _steps.Children.Add(_next);
            _undo = MakeButton("Undo", UndoAnswer);
            _undo.Visibility = Visibility.Collapsed;
            _undo.HorizontalAlignment = HorizontalAlignment.Left;
            _undo.Margin = new Thickness(0, 4, 0, 0);
            _undo.Padding = new Thickness(12, 3, 12, 3);
            _overviewTab = MakeButton("Overview", () => Go(true));
            _cardsTab = MakeButton("Cards", () => Go(false));
            _openCards = MakeButton("Open", () => ShowState(false));
            _closedCards = MakeButton("Closed", () => ShowState(true));
            _closedCards.ToolTip = "Approved and resolved. Set the status back to Active to open one again.";
            Pair(_tabs, _overviewTab, _cardsTab);
            Pair(_states, _openCards, _closedCards);

            var top = new StackPanel();
            Button codes = MakeButton("Clash matrix\u2026", matrix);
            codes.Padding = new Thickness(10, 3, 10, 3);
            codes.ToolTip = "Write the codes of the project's clash matrix into this model, so that Navisworks can find its elements";
            DockPanel.SetDock(codes, Dock.Right);
            var heading = new DockPanel();
            heading.Children.Add(codes);
            heading.Children.Add(Text("Clashes", 16, Ink, true));
            top.Children.Add(heading);
            Button send = MakeButton("Update Navisworks", update);
            send.Padding = new Thickness(10, 3, 10, 3);
            send.ToolTip = "Export the NWC again over the same file and load it in the open Navisworks";
            Button other = MakeButton("NWC settings\u2026", change);
            other.Padding = new Thickness(10, 3, 10, 3);
            other.Margin = new Thickness(8, 0, 0, 0);
            other.ToolTip = "Choose another NWC file or 3D view";
            var navisworks = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            Button start = MakeButton("Run clashes\u2026", () => run(Current));
            start.Padding = new Thickness(10, 3, 10, 3);
            start.Margin = new Thickness(0, 0, 8, 0);
            start.ToolTip = "Export this model, refresh the open Navisworks and run the clash tests there, in one go";
            navisworks.Children.Add(start);
            navisworks.Children.Add(send);
            navisworks.Children.Add(other);
            top.Children.Add(navisworks);

            var find = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            TextBlock label = Text("Search", 12, Muted, false);
            label.Margin = new Thickness(0, 0, 8, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(label, Dock.Left);
            Button clear = MakeButton("\u00D7", () => _search.Text = "");
            clear.ToolTip = "Clear the search";
            clear.Padding = new Thickness(9, 2, 9, 2);
            clear.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(clear, Dock.Right);
            _search.ToolTip = "Test or clash name, element name or category, or a Revit element id";
            find.Children.Add(label);
            find.Children.Add(clear);
            find.Children.Add(_search);
            top.Children.Add(_tabs);
            top.Children.Add(find);
            _cardTools.Children.Add(_tests);
            _cardTools.Children.Add(_states);
            top.Children.Add(_cardTools);
            _summary.Margin = new Thickness(0, 8, 0, 0);
            top.Children.Add(_summary);
            top.Children.Add(_detail);
            _showAll = MakeButton("Show all", () => ShowAll(false));
            _showAll.ToolTip = "All clashes of this test in one view (those the search leaves): item 1 red, item 2 green";
            _showAll.Padding = new Thickness(10, 3, 10, 3);
            var everyTest = new MenuItem { Header = "Show all tests" };
            everyTest.Click += (s, e) => Safe(() => ShowAll(true));
            var menu = new ContextMenu();
            menu.Items.Add(everyTest);
            _showMore = MakeButton("\u25BE", () => { menu.PlacementTarget = _showMore; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; });
            _showMore.ToolTip = "Show all tests";
            _showMore.Padding = new Thickness(5, 3, 5, 3);
            _report = MakeButton("Report", Report);
            _report.ToolTip = "Make an HTML report of this test in the open Navisworks and open it";
            _report.Padding = new Thickness(10, 3, 10, 3);
            _report.Margin = new Thickness(8, 0, 0, 0);
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            actions.Children.Add(_showAll);
            actions.Children.Add(_showMore);
            actions.Children.Add(_report);
            _look = MakeButton("View settings \u25BE", () =>
            {
                _lookOpen = !_lookOpen;
                ShowLook();
                SaveLook();
            });
            _look.ToolTip = "How solid the clashing elements are, and how much of everything else is visible";
            _look.Padding = new Thickness(10, 3, 10, 3);
            _look.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(_look);
            _actions = actions;
            top.Children.Add(actions);
            _fadeRow = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            int fade, items, around;
            bool byPriority;
            LoadLook(out fade, out items, out _lookOpen, out around, out byPriority);
            _around.Value = around;
            _byPriority.IsChecked = byPriority;
            _byPriority.ToolTip = "Item 1 in the colour of its priority, item 2 in a lighter one. Off: item 1 red, item 2 green.";
            _byPriority.Click += (s, e) => Safe(() =>
            {
                SaveLook();
                Rebuild();
                if (_last != null) { Show(_last); }
            });
            _fade.Value = 100 - fade;
            _items.Value = 100 - items;
            _fadeRow.Children.Add(SliderRow("Clashing elements", _itemsState, "See-through", _items, "Solid"));
            _fadeRow.Children.Add(SliderRow("Everything else", _fadeState, "Hidden", _fade, "Solid"));
            _fadeRow.Children.Add(SliderRow("Section box around the clash", _aroundState, "Small", _around, "Large"));
            _fadeRow.Children.Add(_byPriority);
            Button reset = MakeButton("Reset", () =>
            {
                _items.Value = 100 - ShowClashView.SolidTransparency;
                _fade.Value = 100 - ShowClashView.GhostTransparency;
                _around.Value = ShowClashView.AroundMm / 500;
            });
            reset.ToolTip = "Clashing elements solid, everything else faint, the section box 2 m around";
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            _fadeRow.Children.Add(reset);
            ShowLook();
            top.Children.Add(_fadeRow);
            var bottom = new StackPanel();
            bottom.Children.Add(_note);
            bottom.Children.Add(_undo);
            bottom.Children.Add(_steps);

            _scroll.Content = _cards;
            _scroll.Margin = new Thickness(0, 8, 0, 8);
            var all = new DockPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            all.Children.Add(top);
            all.Children.Add(bottom);
            all.Children.Add(_scroll);
            Content = all;

            _tests.SelectionChanged += (s, e) => { if (!_filling) { Safe(TestChosen); } };
            foreach (Slider slider in new[] { _fade, _items, _around })
            {
                slider.ValueChanged += (s, e) =>
                {
                    ShowLook();
                    _fadeWait.Stop(); // once, when the slider rests
                    _fadeWait.Start();
                };
            }
            _fadeWait.Tick += (s, e) => Safe(() =>
            {
                _fadeWait.Stop();
                SaveLook();
                if (_last != null) { Show(_last); }
            });
            _search.TextChanged += (s, e) => Safe(() =>
            {
                _pages = 1;
                Filter();
                _scroll.ScrollToTop();
            });
            _watch.Tick += (s, e) => Safe(Check);
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) { _watch.Start(); Safe(Check); }
                else { _watch.Stop(); }
            };
            Rebuild();
        }

        // ------------------------------------------------------------------ data

        /// <summary>The model the user is looking at.</summary>
        internal void SetDocument(string title, string path, string revitUser)
        {
            _user = revitUser;
            if (title == _title && path == _path) { return; }
            _title = title;
            _path = path;
            _cardKey = null;
            _last = null;
            _note.Text = "";
            _gone = new Dictionary<string, string>(StringComparer.Ordinal);
            Match();
        }

        /// <summary>Every two seconds while visible: did Navisworks save something new, or did a waiting answer change?</summary>
        private void Check()
        {
            // While the user types an answer the cards are left as they are.
            if (_loading || (_answerBox != null && _answerBox.IsKeyboardFocusWithin)) { return; }
            string stamp = _store.Stamp() + "\n--\n" + _answers.Stamp();
            if (stamp == _stamp) { return; }
            _loading = true;
            Task.Run(() =>
            {
                var problems = new List<string>();
                List<ClashFeed> feeds = null;
                List<ClashAnswer> waiting = null;
                string failure = null;
                try
                {
                    feeds = _store.LoadAll(problems);
                    waiting = _answers.LoadAll(problems);
                }
                catch (Exception ex) { failure = ex.Message; }
                Dispatcher.BeginInvoke((Action)(() => Safe(() =>
                {
                    _loading = false;
                    foreach (string p in problems) { Logger.Error(Host.LastRoute, "Clash file not read: " + p); }
                    if (failure != null) { _note.Text = "The clashes could not be read: " + failure; return; }
                    _stamp = stamp;
                    _feeds = feeds;
                    _waiting = waiting;
                    Match();
                })));
            });
        }

        private void Match()
        {
            _sent.ApplyTo(_feeds);
            _all = _title == null ? new List<ModelTest>() : ClashesForModel.Find(_feeds, _title, _path, Environment.UserName);
            _check(_all);
            if (_all.All(t => t.Key != _testKey))
            {
                _testKey = null;
                _pages = 1;
            }
            Filter();
        }

        /// <summary>The list of tests and the cards as the search leaves them.</summary>
        private void Filter()
        {
            _words = new SearchText(_search.Text);
            _found = ClashSearch.Tests(_all, _words, _testKey);
            if (_testKey == null && _found.Count > 0) { _testKey = _found[0].Key; }
            _filling = true;
            try
            {
                _tests.Items.Clear();
                foreach (ModelTest t in _found) { _tests.Items.Add(t.Name + "  (" + (_closed ? t.ClosedClashes : t.Clashes).ToString("N0", CultureInfo.CurrentCulture) + ")"); }
                _tests.SelectedIndex = _found.FindIndex(t => t.Key == _testKey);
            }
            finally { _filling = false; }
            Rebuild();
        }

        private ModelTest Current { get { return _found.FirstOrDefault(t => t.Key == _testKey); } }

        private List<ModelCard> Shown { get { ModelTest test = Current; return test == null ? new List<ModelCard>() : ClashSearch.Cards(test, _words, _closed); } }

        private void TestChosen()
        {
            int i = _tests.SelectedIndex;
            if (i < 0 || i >= _found.Count) { return; }
            _testKey = _found[i].Key;
            _cardKey = null;
            _pages = 1;
            _note.Text = "";
            Filter();
            _scroll.ScrollToTop();
        }

        private void Go(bool overview)
        {
            _onOverview = overview;
            _check(_all); // something may have been deleted meanwhile
            Rebuild();
            _scroll.ScrollToTop();
        }

        private void ShowState(bool closed)
        {
            _closed = closed;
            _cardKey = null;
            _pages = 1;
            Filter();
            _scroll.ScrollToTop();
        }

        internal static string GoneKey(ModelTest test, ModelCard card) { return test.Key + "\n" + card.Card.Key; }

        /// <summary>What Revit found out: cards with a deleted element.</summary>
        internal void SetGone(Dictionary<string, string> gone)
        {
            if (gone.Count == _gone.Count && gone.All(g => _gone.ContainsKey(g.Key) && _gone[g.Key] == g.Value)) { return; }
            _gone = gone;
            if (_answerBox == null || !_answerBox.IsKeyboardFocusWithin) { Rebuild(); }
        }

        internal void Tell(string text) { _note.Text = text; }

        // ------------------------------------------------------------------ cards

        private void Rebuild()
        {
            ModelTest test = Current;
            List<ModelCard> shown = Shown;
            _cards.Children.Clear();
            _borders.Clear();
            _answerBox = null;
            _cardTools.Visibility = _actions.Visibility = _steps.Visibility = !_onOverview && _found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowLook();
            _overviewTab.Background = _onOverview ? Accent : CardBack;
            _cardsTab.Background = _onOverview ? CardBack : Accent;
            _openCards.Background = _closed ? CardBack : Accent;
            _closedCards.Background = _closed ? Accent : CardBack;
            _openCards.Content = "Open (" + (test == null ? 0 : test.Cards.Count) + ")";
            _closedCards.Content = "Closed (" + (test == null ? 0 : test.Closed.Count) + ")";
            _previous.IsEnabled = _next.IsEnabled = _showAll.IsEnabled = shown.Count > 0;
            _showMore.IsEnabled = _all.Count > 0;
            _report.IsEnabled = test != null && !_reporting;
            if (test == null)
            {
                bool searched = _all.Count > 0;
                _summary.Text = _title == null ? "No model is open" : searched ? "Nothing matches the search" : "No clashes for this model";
                _detail.Text = "";
                _cards.Children.Add(Text(_title == null
                    ? "Open a model to see its clashes."
                    : searched ? "No test, element or id of this model matches."
                    : "1. In Navisworks, run your clash test.\n2. Open BIMRadar > Clashes there once.\n\nThe open clashes of this model then appear here by themselves. After that, Navisworks can be closed.",
                    13, Muted, false));
                return;
            }
            if (_onOverview) { ShowOverview(); return; }
            int cards = _closed ? test.Closed.Count : test.Cards.Count;
            _summary.Text = _words.Empty ? Count(cards, _closed ? "closed card" : "card") + ", " + Count(_closed ? test.ClosedClashes : test.Clashes, "clash", "clashes")
                : shown.Count.ToString("N0", CultureInfo.CurrentCulture) + " of " + Count(cards, "card") + " match";
            _detail.Text = ClashesForModel.LastRunText(test);
            if (!_words.Empty && shown.Count == 0) { _cards.Children.Add(Text("No card of this test matches the search. Pick a test in the list.", 13, Muted, false)); }
            foreach (ModelCard card in shown.Take(_pages * CardsPerPage))
            {
                Border border = CardOf(card);
                _borders[card.Card.Key] = border;
                _cards.Children.Add(border);
            }
            int left = shown.Count - _pages * CardsPerPage;
            if (left > 0) { _cards.Children.Add(MakeButton("Show " + Math.Min(left, CardsPerPage) + " more", () => { _pages++; Rebuild(); })); }
        }

        private Border CardOf(ModelCard card)
        {
            FeedCard c = card.Card;
            bool open = c.Key == _cardKey;
            var body = new StackPanel();
            if (c.Priority != null)
            {
                Color color = ColorOf(c.PriorityColor);
                body.Children.Add(new Border
                {
                    Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 0, 4),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = Text(c.Priority, 11, color.R * 299 + color.G * 587 + color.B * 114 > 140000 ? Back : Brushes.White, true)
                });
            }
            body.Children.Add(Text(c.Title, 13, Ink, true));
            body.Children.Add(Text(c.Subtitle, 12, Muted, false));
            string gone;
            if (_gone.TryGetValue(GoneKey(Current, card), out gone))
            {
                body.Children.Add(Text("\u26A0 Element deleted: " + gone + (card.Card.Items.Any(i => CardText.IsOpen(i.Status)) ? ". Run the clashes again." : ". Solved by deleting, not by moving."), 12, Warning, true));
            }
            if (open)
            {
                var more = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                more.Children.Add(Side(card, true));
                more.Children.Add(Side(card, false));
                more.Children.Add(Text("Deepest overlap: " + c.Depth, 12, Muted, false));
                more.Children.Add(Text("Status: " + c.Status, 12, Muted, false));
                more.Children.Add(Text("Assigned to: " + c.Assigned, 12, Muted, false));
                if (card.OtherFiles.Count > 0) { more.Children.Add(OtherFile(card)); }
                more.Children.Add(AnswerBox(card));
                body.Children.Add(more);
            }
            AddWaiting(body, card, open);
            var border = new Border
            {
                Background = CardBack, BorderBrush = open ? Accent : Line, BorderThickness = new Thickness(open ? 2 : 1), CornerRadius = new CornerRadius(4),
                Padding = new Thickness(open ? 9 : 10), Margin = new Thickness(0, 0, 0, 8), Cursor = Cursors.Hand, Child = body
            };
            border.MouseLeftButtonUp += (s, e) => Safe(() => Select(card));
            return border;
        }

        /// <summary>Which file the other element is in, so that it cannot be missed.</summary>
        private Border OtherFile(ModelCard card)
        {
            string what = card.Ids(false).Count == 0 ? "Item 2 (green) is" : card.Ids(true).Count == 0 ? "Item 1 (red) is" : "The other side is";
            var lines = new StackPanel();
            lines.Children.Add(Text("\u26A0 " + what.ToUpperInvariant() + " IN ANOTHER FILE", 11, Warning, true));
            foreach (string name in card.OtherFiles.Take(3)) { lines.Children.Add(Text(name, 14, Ink, true)); }
            lines.Children.Add(Text("It is not in this model, so it cannot be selected here.", 11, Muted, false));
            return new Border { BorderBrush = Warning, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(4), Padding = new Thickness(8), Margin = new Thickness(0, 8, 0, 4), Child = lines };
        }

        /// <summary>One item; a click selects it in the model.</summary>
        private UIElement Side(ModelCard card, bool first)
        {
            Brush color = first ? Red : Green;
            if (_byPriority.IsChecked == true && PriorityColors.IsColor(card.Card.PriorityColor))
            {
                color = new SolidColorBrush(ColorOf(first ? card.Card.PriorityColor : PriorityColors.Lighter(card.Card.PriorityColor)));
            }
            string names = first ? card.Card.FirstNames : card.Card.SecondNames;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Background = CardBack, ToolTip = "Click to select it in the model" };
            row.MouseEnter += (s, e) => row.Background = Line;
            row.MouseLeave += (s, e) => row.Background = CardBack;
            row.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true; // not a click on the card
                Safe(() => _select(card, first));
            };
            var mark = new Border { Width = 10, Height = 10, Background = color, Margin = new Thickness(0, 4, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(Text(names, 12, Ink, false));
            return row;
        }

        private void Select(ModelCard card)
        {
            _cardKey = card.Card.Key;
            Rebuild();
            Border border;
            if (_borders.TryGetValue(_cardKey, out border)) { border.BringIntoView(); }
            Show(new ClashShow { Key = _cardKey, First = card.Ids(true), Second = card.Ids(false), MinMm = card.Card.MinMm, MaxMm = card.Card.MaxMm, Colors = PriorityColors.Of(new[] { card }) });
        }

        private void Show(ClashShow show)
        {
            show.Surroundings = Fade;
            show.Items = Solidity;
            show.AroundMm = (int)Math.Round(_around.Value) * 500;
            show.ByPriority = _byPriority.IsChecked == true;
            _last = show;
            _note.Text = "Opening\u2026";
            _show(show);
        }

        private void ShowAll(bool allTests)
        {
            List<ModelTest> tests = allTests ? ClashSearch.Tests(_all, _words, null) : new List<ModelTest>();
            ModelTest current = Current;
            if (!allTests && current != null) { tests.Add(current); }
            List<ModelCard> cards = tests.SelectMany(t => ClashSearch.Cards(t, _words, _closed)).ToList();
            ShowAllElements all = ShowAllElements.Of(cards, ShowClashView.MaxElements);
            if (all.Shown == 0) { _note.Text = "There is nothing to show."; return; }
            _cardKey = null;
            Rebuild();
            Show(new ClashShow
            {
                Key = "all", First = all.First, Second = all.Second, Everything = true, Colors = PriorityColors.Of(cards),
                Said = (allTests ? Count(tests.Count, "test") + ". " : "") + all.Text
            });
        }

        private void Step(int direction)
        {
            List<ModelCard> cards = Shown;
            if (cards.Count == 0) { return; }
            int now = cards.FindIndex(c => c.Card.Key == _cardKey);
            int next = now < 0 ? (direction > 0 ? 0 : cards.Count - 1) : (now + direction + cards.Count) % cards.Count;
            while (next >= _pages * CardsPerPage) { _pages++; }
            Select(cards[next]);
        }

        /// <summary>What Revit answered for what was asked to be shown.</summary>
        internal void Answer(ClashShow show, string text)
        {
            if (show == _last) { _note.Text = text; }
        }

        // ------------------------------------------------------------------ small things

        /// <summary>No exception may reach Revit from a panel event.</summary>
        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                _loading = false;
                Logger.Error(Host.LastRoute, "Clashes panel: " + ex);
                _note.Text = "Something went wrong: " + ex.Message;
            }
        }

        private int Fade { get { return Math.Max(2, Math.Min(ShowClashView.MaxGhost, 100 - (int)Math.Round(_fade.Value))); } }

        private static string FadeFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMRadar", "Mcp", "clash-view.txt"); }
        }

        /// <summary>Close to the end is the end: Revit draws a few percent as clearly see-through.</summary>
        private int Solidity
        {
            get
            {
                int v = Math.Min(ShowClashView.MaxItems, 100 - (int)Math.Round(_items.Value));
                return v < 5 ? ShowClashView.SolidTransparency : v;
            }
        }

        /// <summary>The name with the present setting in words, and below it the slider between what its ends mean.</summary>
        private static UIElement SliderRow(string name, TextBlock state, string left, Slider slider, string right)
        {
            var head = new DockPanel();
            DockPanel.SetDock(state, Dock.Right);
            head.Children.Add(state);
            head.Children.Add(Text(name, 12, Ink, true));
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            TextBlock low = Text(left, 11, Muted, false), high = Text(right, 11, Muted, false);
            low.Width = 68;
            high.Width = 36;
            high.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(low, Dock.Left);
            DockPanel.SetDock(high, Dock.Right);
            row.Children.Add(low);
            row.Children.Add(high);
            row.Children.Add(slider);
            var all = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            all.Children.Add(head);
            all.Children.Add(row);
            return all;
        }

        private void ShowLook()
        {
            _fadeRow.Visibility = _lookOpen && _actions.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
            _look.Content = _lookOpen ? "View settings \u25B4" : "View settings \u25BE";
            _itemsState.Text = Solidity == ShowClashView.SolidTransparency ? "Solid" : Solidity.ToString(CultureInfo.InvariantCulture) + " % see-through";
            _aroundState.Text = (_around.Value / 2).ToString("0.#", CultureInfo.CurrentCulture) + " m";
            _fadeState.Text = Fade == ShowClashView.MaxGhost ? "Hidden" : Fade <= 2 ? "Solid" : (100 - Fade).ToString(CultureInfo.InvariantCulture) + " % visible";
        }

        /// <summary>The file holds "surroundings items open box priority"; an older one only the first ones.</summary>
        private static void LoadLook(out int fade, out int items, out bool open, out int around, out bool byPriority)
        {
            open = byPriority = false;
            around = ShowClashView.AroundMm / 500;
            fade = ShowClashView.GhostTransparency;
            items = ShowClashView.SolidTransparency;
            try
            {
                if (!File.Exists(FadeFile)) { return; }
                string[] parts = File.ReadAllText(FadeFile).Trim().Split(' ');
                int v;
                if (int.TryParse(parts[0], out v) && v >= 2 && v <= ShowClashView.MaxGhost) { fade = v; }
                if (parts.Length > 1 && int.TryParse(parts[1], out v) && v >= ShowClashView.SolidTransparency && v <= ShowClashView.MaxItems) { items = v; }
                open = parts.Length > 2 && parts[2] == "1";
                if (parts.Length > 3 && int.TryParse(parts[3], out v) && v >= 1 && v <= 30) { around = v; }
                byPriority = parts.Length > 4 && parts[4] == "1";
            }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "Clash view setting not read: " + ex.Message); }
        }

        private void SaveLook()
        {
            try { File.WriteAllText(FadeFile, Fade.ToString(CultureInfo.InvariantCulture) + " " + Solidity.ToString(CultureInfo.InvariantCulture) + (_lookOpen ? " 1 " : " 0 ")
                + ((int)Math.Round(_around.Value)).ToString(CultureInfo.InvariantCulture) + (_byPriority.IsChecked == true ? " 1" : " 0")); }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "Clash view setting not saved: " + ex.Message); }
        }

        private static Grid Halves()
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            Split(g);
            return g;
        }

        private static void Split(Grid g)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
        }

        private static void Pair(Grid g, Button left, Button right)
        {
            foreach (Button b in new[] { left, right })
            {
                b.Padding = new Thickness(6, 3, 6, 3);
                g.Children.Add(b);
            }
            Grid.SetColumn(right, 2);
        }

        private Button MakeButton(string text, Action click)
        {
            var b = new Button { Content = text, Background = CardBack, Foreground = Ink, BorderBrush = Line, Padding = new Thickness(8, 6, 8, 6) };
            b.Click += (s, e) => Safe(click);
            return b;
        }

        private static TextBlock Text(string text, double size, Brush color, bool bold)
        {
            return new TextBlock
            {
                Text = text ?? "", FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
            };
        }

        private static string Count(int n, string one, string many = null)
        {
            return n.ToString("N0", CultureInfo.CurrentCulture) + " " + (n == 1 ? one : many ?? one + "s");
        }

        private static Color ColorOf(string hex)
        {
            try { return hex == null ? Color.FromRgb(0x60, 0x70, 0x80) : (Color)ColorConverter.ConvertFromString(hex); }
            catch (FormatException) { return Color.FromRgb(0x60, 0x70, 0x80); }
        }

        private static Brush Solid(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }
}
