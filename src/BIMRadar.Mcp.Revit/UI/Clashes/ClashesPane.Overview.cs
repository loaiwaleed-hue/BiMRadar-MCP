using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.ClashUi
{
    /// <summary>The first page of the pane: the clashes of the open model over all tests, and the tests to open.</summary>
    internal sealed partial class ClashesPane
    {
        private const int TestsShown = 200;

        private void ShowOverview()
        {
            // Every test of the model counts; the search only shortens the list of tests.
            ModelOverview o = ModelOverview.Of(_all);
            _summary.Text = Count(o.Open, "open clash", "open clashes");
            _detail.Text = Count(o.Closed, "closed clash", "closed clashes") + " \u00B7 " + Count(_all.Count, "test") + " of this model";
            int deleted = _gone.Count;
            if (deleted > 0) { _cards.Children.Add(Text("\u26A0 " + Count(deleted, "card has", "cards have") + " a deleted element.", 12, Warning, true)); }

            Section("Status", o.ByStatus, o.Open);
            if (o.ByPriority.Count > 0) { Section("Priority", o.ByPriority, o.Open); }
            if (o.ByPerson.Any(p => p.Name != "Nobody")) { Section("Assigned to", o.ByPerson, o.Open); }

            List<ModelTest> tests = o.Tests.Where(t => _words.Empty || ClashSearch.Cards(t, _words).Count > 0).ToList();
            _cards.Children.Add(Heading(tests.Count == 0 ? "No open clashes in the tests" : "Tests with open clashes"));
            foreach (ModelTest t in tests.Take(TestsShown))
            {
                ModelTest test = t;
                FeedCard first = t.Cards.Count == 0 ? null : t.Cards[0].Card;
                var row = Line2(first == null || first.Priority == null ? null : first.PriorityColor, t.Name, t.OpenClashes);
                row.Cursor = Cursors.Hand;
                row.ToolTip = "Open the cards of this test";
                row.MouseEnter += (s, e) => row.Background = CardBack;
                row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (s, e) => Safe(() =>
                {
                    _testKey = test.Key;
                    _onOverview = false;
                    ShowState(false);
                });
                _cards.Children.Add(row);
            }
            if (tests.Count > TestsShown) { _cards.Children.Add(Text("and " + (tests.Count - TestsShown) + " more; search to find them.", 12, Muted, false)); }
        }

        private static TextBlock Heading(string text)
        {
            TextBlock t = Text(text, 12, Muted, true);
            t.Margin = new Thickness(0, 10, 0, 4);
            return t;
        }

        /// <summary>Name, bar and number for each line.</summary>
        private void Section(string title, IEnumerable<OverviewCount> lines, int total)
        {
            _cards.Children.Add(Heading(title));
            foreach (OverviewCount line in lines)
            {
                _cards.Children.Add(Line2(line.Color, line.Name, line.Clashes));
                var bar = new Grid { Height = 4, Margin = new Thickness(0, 0, 0, 6), Background = CardBack };
                double part = total == 0 ? 0 : (double)line.Clashes / total;
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - part, GridUnitType.Star) });
                bar.Children.Add(new Border { Background = line.Color == null ? Accent : new SolidColorBrush(ColorOf(line.Color)) });
                _cards.Children.Add(bar);
            }
        }

        private static DockPanel Line2(string color, string name, int number)
        {
            var row = new DockPanel { Background = Brushes.Transparent };
            if (color != null)
            {
                var mark = new Border { Width = 10, Height = 10, Background = new SolidColorBrush(ColorOf(color)), Margin = new Thickness(0, 5, 8, 0), VerticalAlignment = VerticalAlignment.Top };
                DockPanel.SetDock(mark, Dock.Left);
                row.Children.Add(mark);
            }
            TextBlock n = Text(number.ToString("N0", CultureInfo.CurrentCulture), 13, Ink, true);
            n.Margin = new Thickness(8, 2, 0, 2);
            DockPanel.SetDock(n, Dock.Right);
            row.Children.Add(n);
            TextBlock text = Text(name, 13, Ink, false);
            text.Margin = new Thickness(0, 2, 0, 2);
            row.Children.Add(text);
            return row;
        }
    }
}
