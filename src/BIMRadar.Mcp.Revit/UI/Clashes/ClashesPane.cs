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
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>
    /// The clash cards in Revit: what the Clashes panel in Navisworks saved, for the open model only. Reads files; it
    /// never touches the model itself, a click only asks <see cref="ClashesPanel"/> to show the clash.
    /// </summary>
    internal sealed class ClashesPane : UserControl
    {
        private const int CardsPerPage = 200;
        private static readonly Brush Back = Solid("#203040"), CardBack = Solid("#283A4E"), Line = Solid("#607080"), Ink = Solid("#F0F4F8"),
            Muted = Solid("#B0BCCA"), Accent = Solid("#3080F0"), Red = Solid("#E1233C"), Green = Solid("#28C846");

        private readonly ClashFeedStore _store = new ClashFeedStore(ClashFeedStore.DefaultRoot());
        private readonly Action<ModelCard, bool> _show;
        private readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        private readonly ComboBox _tests = new ComboBox { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(6, 4, 6, 4) };
        private readonly TextBlock _summary = Text("", 14, Ink, true);
        private readonly TextBlock _detail = Text("", 12, Muted, false);
        private readonly TextBlock _note = Text("", 12, Muted, false);
        private readonly StackPanel _cards = new StackPanel();
        private readonly ScrollViewer _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly CheckBox _rebar = new CheckBox { Content = "Show rebar", Foreground = Ink, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Button _previous, _next;

        private List<ClashFeed> _feeds = new List<ClashFeed>();
        private List<ModelTest> _found = new List<ModelTest>();
        private readonly Dictionary<string, Border> _borders = new Dictionary<string, Border>(StringComparer.Ordinal);
        private string _title, _path, _stamp;
        private string _testKey, _cardKey;
        private int _pages = 1;
        private bool _loading, _filling;

        /// <param name="show">Asks Revit to show a card, with or without the reinforcement around it.</param>
        /// <param name="matrix">Asks Revit to open the clash matrix window.</param>
        /// <param name="update">Asks Revit to export the NWC again and update Navisworks.</param>
        /// <param name="change">Asks Revit to choose another NWC file or view.</param>
        internal ClashesPane(Action<ModelCard, bool> show, Action matrix, Action update, Action change)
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
            navisworks.Children.Add(send);
            navisworks.Children.Add(other);
            top.Children.Add(navisworks);
            top.Children.Add(_tests);
            _summary.Margin = new Thickness(0, 8, 0, 0);
            top.Children.Add(_summary);
            top.Children.Add(_detail);
            _rebar.ToolTip = "Also show the rebar that is not part of the clash";
            top.Children.Add(_rebar);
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
        internal void SetDocument(string title, string path)
        {
            if (title == _title && path == _path) { return; }
            _title = title;
            _path = path;
            _cardKey = null;
            _note.Text = "";
            Match();
        }

        /// <summary>Every two seconds while visible: did Navisworks save something new?</summary>
        private void Check()
        {
            if (_loading) { return; }
            string stamp = _store.Stamp();
            if (stamp == _stamp) { return; }
            _loading = true;
            Task.Run(() =>
            {
                var problems = new List<string>();
                List<ClashFeed> feeds = null;
                string failure = null;
                try { feeds = _store.LoadAll(problems); }
                catch (Exception ex) { failure = ex.Message; }
                Dispatcher.BeginInvoke((Action)(() => Safe(() =>
                {
                    _loading = false;
                    foreach (string p in problems) { Logger.Error(Host.LastRoute, "Clash list not read: " + p); }
                    if (failure != null) { _note.Text = "The clashes could not be read: " + failure; return; }
                    _stamp = stamp;
                    _feeds = feeds;
                    Match();
                })));
            });
        }

        private void Match()
        {
            _found = _title == null ? new List<ModelTest>() : ClashesForModel.Find(_feeds, _title, _path, Environment.UserName);
            if (_found.All(t => t.Key != _testKey))
            {
                _testKey = _found.Count > 0 ? _found[0].Key : null;
                _pages = 1;
            }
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

        private void TestChosen()
        {
            int i = _tests.SelectedIndex;
            if (i < 0 || i >= _found.Count) { return; }
            _testKey = _found[i].Key;
            _cardKey = null;
            _pages = 1;
            _note.Text = "";
            Rebuild();
            _scroll.ScrollToTop();
        }

        // ------------------------------------------------------------------ cards

        private void Rebuild()
        {
            ModelTest test = Current;
            _cards.Children.Clear();
            _borders.Clear();
            _tests.Visibility = _found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _previous.IsEnabled = _next.IsEnabled = test != null;
            if (test == null)
            {
                _summary.Text = _title == null ? "No model is open" : "No clashes for this model";
                _detail.Text = "";
                _cards.Children.Add(Text(_title == null
                    ? "Open a model to see its clashes."
                    : "1. In Navisworks, run your clash test.\n2. Open BIMRadar > Clashes there once.\n\nThe open clashes of this model then appear here by themselves. After that, Navisworks can be closed.",
                    13, Muted, false));
                return;
            }
            _summary.Text = Count(test.Cards.Count, "card") + ", " + Count(test.Clashes, "clash", "clashes");
            _detail.Text = ClashesForModel.LastRunText(test);
            foreach (ModelCard card in test.Cards.Take(_pages * CardsPerPage))
            {
                Border border = CardOf(card);
                _borders[card.Card.Key] = border;
                _cards.Children.Add(border);
            }
            int left = test.Cards.Count - _pages * CardsPerPage;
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
                body.Children.Add(more);
            }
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
            _note.Text = "Opening\u2026";
            _show(card, _rebar.IsChecked == true);
        }

        /// <summary>The rebar box was clicked: the clash on screen follows at once.</summary>
        private void ShowAgain()
        {
            ModelTest test = Current;
            ModelCard card = test == null || _cardKey == null ? null : test.Cards.FirstOrDefault(c => c.Card.Key == _cardKey);
            if (card == null) { return; }
            _note.Text = "Opening\u2026";
            _show(card, _rebar.IsChecked == true);
        }

        private void Step(int direction)
        {
            ModelTest test = Current;
            if (test == null || test.Cards.Count == 0) { return; }
            int now = test.Cards.FindIndex(c => c.Card.Key == _cardKey);
            int next = now < 0 ? (direction > 0 ? 0 : test.Cards.Count - 1) : (now + direction + test.Cards.Count) % test.Cards.Count;
            while (next >= _pages * CardsPerPage) { _pages++; }
            Select(test.Cards[next]);
        }

        /// <summary>What Revit answered for the card that was clicked.</summary>
        internal void Answer(string cardKey, string text)
        {
            if (cardKey == _cardKey) { _note.Text = text; }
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
