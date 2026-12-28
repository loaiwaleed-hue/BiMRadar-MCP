using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Clashes
{
    /// <summary>What was typed in a search box, the same in Navisworks and Revit: a whole number is a Revit element id, anything else is text.</summary>
    public class SearchText
    {
        public readonly string Text;
        public readonly long? Id;

        public SearchText(string text)
        {
            Text = (text ?? "").Trim();
            long id;
            if (long.TryParse(Text, NumberStyles.None, CultureInfo.InvariantCulture, out id)) { Id = id; }
        }

        public bool Empty { get { return Text.Length == 0; } }

        /// <summary>True when the text is part of <paramref name="s"/>, ignoring case.</summary>
        public bool Has(string s) { return s != null && s.IndexOf(Text, StringComparison.OrdinalIgnoreCase) >= 0; }
    }

    /// <summary>The search of the Clashes pane in Revit, over the saved cards.</summary>
    public static class ClashSearch
    {
        /// <summary>An element id of the open model; or text in the card's title, its element names or a clash name.</summary>
        public static bool Matches(ModelCard card, SearchText search)
        {
            if (search.Empty) { return true; }
            if (search.Id.HasValue) { return card.Here.Any(e => e.ElementId == search.Id); }
            FeedCard c = card.Card;
            return search.Has(c.Title) || search.Has(c.FirstNames) || search.Has(c.SecondNames) || c.Items.Any(i => search.Has(i.Name));
        }

        /// <summary>The matching cards of a test; all of them when only the test's name matches.</summary>
        public static List<ModelCard> Cards(ModelTest test, SearchText search, bool closed = false)
        {
            List<ModelCard> all = closed ? test.Closed : test.Cards;
            if (search.Empty) { return all; }
            List<ModelCard> found = all.Where(c => Matches(c, search)).ToList();
            return found.Count == 0 && !search.Id.HasValue && search.Has(test.Name) ? all : found;
        }

        /// <summary>The tests the search leaves, those with most open clashes first. The selected one is always listed.</summary>
        public static List<ModelTest> Tests(IList<ModelTest> tests, SearchText search, string selectedKey)
        {
            return tests.Where(t => t.Key == selectedKey || Cards(t, search).Count + Cards(t, search, true).Count > 0).OrderByDescending(t => t.OpenClashes).ToList();
        }
    }

    /// <summary>The elements of many cards for one clash view: item 1 red, item 2 green, at most so many.</summary>
    public sealed class ShowAllElements
    {
        public readonly List<object> First = new List<object>();
        public readonly List<object> Second = new List<object>();
        /// <summary>All elements of the cards in this model, also those over the limit.</summary>
        public int Total;
        /// <summary>Shown elements that are item 1 in one clash and item 2 in another: they are red.</summary>
        public int Both;

        public int Shown { get { return First.Count + Second.Count; } }

        private sealed class Found
        {
            internal object Id;
            internal bool First, Second;
        }

        /// <summary>The first <paramref name="max"/> elements in the order of the cards.</summary>
        public static ShowAllElements Of(IEnumerable<ModelCard> cards, int max)
        {
            var list = new List<Found>();
            var byUid = new Dictionary<string, Found>(StringComparer.OrdinalIgnoreCase);
            var byId = new Dictionary<long, Found>();
            foreach (FeedElement e in cards.SelectMany(c => c.Here))
            {
                if (e.UniqueId == null && !e.ElementId.HasValue) { continue; }
                Found found = null;
                if (e.UniqueId != null) { byUid.TryGetValue(e.UniqueId, out found); }
                if (found == null && e.ElementId.HasValue) { byId.TryGetValue(e.ElementId.Value, out found); }
                if (found == null) { list.Add(found = new Found()); }
                if (e.UniqueId != null) { byUid[e.UniqueId] = found; found.Id = e.UniqueId; }
                if (e.ElementId.HasValue) { byId[e.ElementId.Value] = found; if (found.Id == null) { found.Id = e.ElementId.Value; } }
                if (e.First) { found.First = true; }
                else { found.Second = true; }
            }
            var all = new ShowAllElements { Total = list.Count };
            foreach (Found f in list.Take(max))
            {
                (f.First ? all.First : all.Second).Add(f.Id);
                if (f.First && f.Second) { all.Both++; }
            }
            return all;
        }

        /// <summary>The line under the button: how many of how many, and which colour wins.</summary>
        public string Text
        {
            get
            {
                Func<int, string> n = v => v.ToString("N0", CultureInfo.InvariantCulture);
                string text = Shown < Total
                    ? "Showing the first " + n(Shown) + " of " + n(Total) + " elements. Choose one test or search to see the others."
                    : "Showing all " + n(Total) + (Total == 1 ? " element." : " elements.");
                return Both == 0 ? text : text + " " + n(Both) + (Both == 1 ? " is item 1 in one clash and item 2 in another: it is red."
                    : " are item 1 in one clash and item 2 in another: they are red.");
            }
        }
    }
}
