using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The cards of one test as the plain list the Revit panel reads. Main thread only.</summary>
    internal static class ClashFeedBuilder
    {
        private const int NamesShown = 3;

        internal static ClashFeed Build<T>(string document, ClashTestEntry test, IList<PanelGroup<T>> groups, INavisModel<T> model, DateTime utcNow) where T : class
        {
            var feed = new ClashFeed { Document = document, TestId = test.Id, Test = test.Name, LastRun = test.LastRun, SavedUtc = utcNow };
            var reader = new RevitTargetReader<T>(model);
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
                    card.Items.Add(new FeedClash { Id = c.Id, Name = c.Name, Status = c.Status, Assigned = c.AssignedTo ?? "" });
                }
                feed.Cards.Add(card);
            }
            return feed;
        }
    }
}
