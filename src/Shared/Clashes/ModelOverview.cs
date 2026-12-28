using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Clashes
{
    /// <summary>One line of numbers in the Revit overview.</summary>
    public sealed class OverviewCount
    {
        public string Name;
        /// <summary>"#RRGGBB" or null.</summary>
        public string Color;
        public int Clashes;
    }

    /// <summary>The numbers of the overview in Revit: only the clashes of the open model. Reviewed is open until it is closed.</summary>
    public sealed class ModelOverview
    {
        public int Open, Closed;
        /// <summary>New, Active, Reviewed.</summary>
        public readonly List<OverviewCount> ByStatus = new List<OverviewCount>();
        /// <summary>Only priorities that have open clashes, in the order of the cards; "No priority" last. Empty without priorities.</summary>
        public readonly List<OverviewCount> ByPriority = new List<OverviewCount>();
        public readonly List<OverviewCount> ByPerson = new List<OverviewCount>();
        /// <summary>Tests with open clashes, most first.</summary>
        public readonly List<ModelTest> Tests = new List<ModelTest>();

        public static ModelOverview Of(IList<ModelTest> tests)
        {
            var o = new ModelOverview { Closed = tests.Sum(t => t.ClosedClashes) + tests.SelectMany(t => t.Cards).Sum(c => c.Card.Items.Count(i => !CardText.IsOpen(i.Status))) };
            var people = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in new[] { "New", "Active", "Reviewed" }) { o.ByStatus.Add(new OverviewCount { Name = s }); }
            foreach (ModelTest t in tests)
            {
                if (t.OpenClashes > 0) { o.Tests.Add(t); }
                foreach (ModelCard m in t.Cards)
                {
                    FeedCard c = m.Card;
                    List<FeedClash> open = c.Items.Where(i => CardText.IsOpen(i.Status)).ToList();
                    int n = c.Items.Count == 0 ? c.Clashes : open.Count;
                    o.Open += n;
                    foreach (FeedClash i in open)
                    {
                        OverviewCount status = o.ByStatus.FirstOrDefault(x => string.Equals(x.Name, i.Status, StringComparison.OrdinalIgnoreCase));
                        if (status != null) { status.Clashes++; }
                        string who = string.IsNullOrEmpty(i.Assigned) ? "Nobody" : i.Assigned;
                        int had;
                        people.TryGetValue(who, out had);
                        people[who] = had + 1;
                    }
                    string name = c.Priority ?? "No priority";
                    OverviewCount p = o.ByPriority.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (p == null) { o.ByPriority.Add(p = new OverviewCount { Name = name, Color = c.PriorityColor }); }
                    p.Clashes += n;
                }
            }
            o.ByPriority.RemoveAll(p => p.Clashes == 0);
            if (o.ByPriority.All(p => p.Name == "No priority")) { o.ByPriority.Clear(); }
            o.ByPriority.Sort((a, b) => a.Name == "No priority" ? 1 : b.Name == "No priority" ? -1 : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            o.ByPerson.AddRange(people.OrderBy(p => p.Key == "Nobody" ? 1 : 0).ThenByDescending(p => p.Value).Select(p => new OverviewCount { Name = p.Key, Clashes = p.Value }));
            o.Tests.Sort((a, b) =>
            {
                int c = b.OpenClashes.CompareTo(a.OpenClashes);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return o;
        }
    }
}
