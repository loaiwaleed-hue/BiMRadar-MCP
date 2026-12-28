using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The cards of one test as the plain list the Revit panel reads. Main thread only.</summary>
    internal static class ClashFeedBuilder
    {
        private const int NamesShown = 3;
        internal const int MaxClosedCards = 300;

        internal static ClashFeed Build<T>(string document, ClashTestEntry test, IList<PanelGroup<T>> groups, INavisModel<T> model, DateTime utcNow,
            IList<PanelGroup<T>> closed = null) where T : class
        {
            var feed = new ClashFeed { Document = document, TestId = test.Id, Test = test.Name, LastRun = test.LastRun, SavedUtc = utcNow };
            var reader = new RevitTargetReader<T>(model);
            Add(feed.Cards, groups, reader);
            if (closed == null) { return feed; }
            foreach (PanelGroup<T> group in closed) { feed.ClosedClashes += group.Clashes.Count; }
            Add(feed.Closed, closed.Take(MaxClosedCards), reader);
            foreach (FeedCard c in feed.Closed) { c.Key = "closed\n" + c.Key; } // the same element can have open clashes too
            return feed;
        }

        private static int Index<T>(FeedCard card, PanelSide<T> side, bool first) where T : class
        {
            if (side == null || side.Element.Revit == null) { return -1; }
            return card.Elements.FindIndex(e => e.First == first && e.ElementId == side.Element.Revit.ElementId && e.UniqueId == side.Element.Revit.UniqueId);
        }

        private static void Add<T>(List<FeedCard> cards, IEnumerable<PanelGroup<T>> groups, RevitTargetReader<T> reader) where T : class
        {
            foreach (PanelGroup<T> group in groups)
            {
                ShowRequest request = reader.Collect(group);
                var card = new FeedCard
                {
                    Key = group.Key, Title = group.Title, Subtitle = group.Subtitle, Depth = group.DepthText, Status = group.StatusText, Assigned = group.AssignedText,
                    FirstNames = group.Names(true, NamesShown), SecondNames = group.Names(false, NamesShown), Clashes = group.Clashes.Count,
                    Priority = group.Priority == null ? null : group.Priority.Name, PriorityColor = group.Priority == null ? null : group.Priority.Color,
                    MinMm = request.MinMm, MaxMm = request.MaxMm
                };
                foreach (RevitTarget t in request.Targets)
                {
                    var element = new FeedElement { First = t.First, ElementId = t.ElementId, UniqueId = t.UniqueId, Sources = new List<string>(t.Sources) };
                    // The item's own file names the design model when the loaded file is a combined NWD.
                    if (t.ItemSource != null && !element.Sources.Contains(t.ItemSource)) { element.Sources.Add(t.ItemSource); }
                    card.Elements.Add(element);
                }
                foreach (PanelClash<T> c in group.Clashes)
                {
                    card.Items.Add(new FeedClash { Id = c.Id, Name = c.Name, Status = c.Status, Assigned = c.AssignedTo ?? "",
                        First = Index(card, c.First, true), Second = Index(card, c.Second, false) });
                }
                cards.Add(card);
            }
        }
    }
}
