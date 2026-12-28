using System;
using System.Collections.Generic;
using System.Globalization;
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
        internal bool Rebar;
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
            Muted = Solid("#B0BCCA"), Accent = Solid("#3080F0"), Red = Solid("#E1233C"), Green = Solid("#28C846");

        private readonly ClashFeedStore _store = new ClashFeedStore(ClashFeedStore.DefaultRoot());
        private readonly Action<ClashShow> _show;
        private readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        private readonly ComboBox _tests = new ComboBox { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(6, 4, 6, 4) };
        private readonly TextBlock _summary = Text("", 14, Ink, true);
        private readonly TextBlock _detail = Text("", 12, Muted, false);
        private readonly TextBlock _note = Text("", 12, Muted, false);
        private readonly StackPanel _cards = new StackPanel();
        private readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly CheckBox _rebar = new CheckBox { Content = "Show rebar", Foreground = Ink, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Button _previous, _next;
        private readonly TextBox _search = new TextBox { Padding = new Thickness(4, 3, 4, 3) };
        private readonly Button _showAll, _showMore, _report;
        private SearchText _words = new SearchText("");
        private ClashShow _last;

        private List<ClashFeed> _feeds = new List<ClashFeed>();
        /// <summary>The tests of this model, and those the search leaves.</summary>
        private List<ModelTest> _all = new List<ModelTest>(), _found = new List<ModelTest>();
        private readonly Dictionary<string, Border> _borders = new Dictionary<string, Border>(StringComparer.Ordinal);
        private string _title, _path, _stamp;
        private string _testKey, _cardKey;
        private int _pages = 1;
        private bool _loading, _filling;

        /// <param name="show">Asks Revit to show a card, with or without the reinforcement around it.</param>
        /// <param name="matrix">Asks Revit to open the clash matrix window.</param>
        /// <param name="update">Asks Revit to export the NWC again and update Navisworks.</param>
        /// <param name="run">Asks Revit to run clash tests in Navisworks; the test in the list, or null.</param>
        /// <param name="change">Asks Revit to choose another NWC file or view.</param>
        internal ClashesPane(Action<ClashShow> show, Action matrix, Action update, Action change, Action<ModelTest> run)
        {
            _show = show;
            Background = Back;
            Foreground = Ink;
            FontFamily = new FontFamily("Segoe UI");
            Focusable = true;

            _previous = MakeButton("\u2039 Previous", () => Step(-1));
            _next = MakeButton("Next \u203A", () => Step(1));
            var steps = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            steps.ColumnDefinitions.Add(new ColumnDefinition());
            steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            steps.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(_next, 2);
            steps.Children.Add(_previous);
            steps.Children.Add(_next);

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
            Button other = MakeButton("NWC file\u2026", change);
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
            top.Children.Add(find);
            top.Children.Add(_tests);
            _summary.Margin = new Thickness(0, 8, 0, 0);
            top.Children.Add(_summary);
            top.Children.Add(_detail);
            _rebar.ToolTip = "Also show the rebar that is not part of the clash";
            _rebar.VerticalAlignment = VerticalAlignment.Center;
            _rebar.Margin = new Thickness(8, 0, 0, 0);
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
            actions.Children.Add(_rebar);
            top.Children.Add(actions);
            var bottom = new StackPanel();
            bottom.Children.Add(_note);
            bottom.Children.Add(steps);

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
            _rebar.Click += (s, e) => Safe(ShowAgain);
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
                foreach (ModelTest t in _found) { _tests.Items.Add(t.Name + "  (" + t.Clashes.ToString("N0", CultureInfo.CurrentCulture) + ")"); }
                _tests.SelectedIndex = _found.FindIndex(t => t.Key == _testKey);
            }
            finally { _filling = false; }
            Rebuild();
        }

        private ModelTest Current { get { return _found.FirstOrDefault(t => t.Key == _testKey); } }

        private List<ModelCard> Shown { get { ModelTest test = Current; return test == null ? new List<ModelCard>() : ClashSearch.Cards(test, _words); } }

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

        // ------------------------------------------------------------------ cards

        private void Rebuild()
        {
            ModelTest test = Current;
            List<ModelCard> shown = Shown;
            _cards.Children.Clear();
            _borders.Clear();
            _answerBox = null;
            _tests.Visibility = _found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
            _summary.Text = _words.Empty ? Count(test.Cards.Count, "card") + ", " + Count(test.Clashes, "clash", "clashes")
                : shown.Count.ToString("N0", CultureInfo.CurrentCulture) + " of " + Count(test.Cards.Count, "card") + " match";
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
            if (open)
            {
                var more = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                more.Children.Add(Side(Red, c.FirstNames));
                more.Children.Add(Side(Green, c.SecondNames));
                more.Children.Add(Text("Deepest overlap: " + c.Depth, 12, Muted, false));
                more.Children.Add(Text("Status: " + c.Status, 12, Muted, false));
                more.Children.Add(Text("Assigned to: " + c.Assigned, 12, Muted, false));
                if (card.OtherFiles.Count > 0) { more.Children.Add(Text("The other side is in " + string.Join(", ", card.OtherFiles.Take(3)) + " and stays grey here.", 12, Muted, false)); }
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

        private static UIElement Side(Brush color, string names)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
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
            Show(new ClashShow { Key = _cardKey, First = card.Ids(true), Second = card.Ids(false), MinMm = card.Card.MinMm, MaxMm = card.Card.MaxMm });
        }

        private void Show(ClashShow show)
        {
            show.Rebar = _rebar.IsChecked == true;
            _last = show;
            _note.Text = "Opening\u2026";
            _show(show);
        }

        /// <summary>The rebar box was clicked: what is on screen follows at once.</summary>
        private void ShowAgain()
        {
            if (_last != null) { Show(_last); }
        }

        private void ShowAll(bool allTests)
        {
            List<ModelTest> tests = allTests ? ClashSearch.Tests(_all, _words, null) : new List<ModelTest>();
            ModelTest current = Current;
            if (!allTests && current != null) { tests.Add(current); }
            ShowAllElements all = ShowAllElements.Of(tests.SelectMany(t => ClashSearch.Cards(t, _words)), ShowClashView.MaxElements);
            if (all.Shown == 0) { _note.Text = "There is nothing to show."; return; }
            _cardKey = null;
            Rebuild();
            Show(new ClashShow
            {
                Key = "all", First = all.First, Second = all.Second, Everything = true,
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
