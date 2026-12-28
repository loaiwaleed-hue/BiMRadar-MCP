using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Clashes
{
    /// <summary>One card in Revit: the saved card plus which of its elements are in the open model.</summary>
    public sealed class ModelCard
    {
        public FeedCard Card;
        public List<FeedElement> Here = new List<FeedElement>();
        /// <summary>The files of the other elements, each once.</summary>
        public List<string> OtherFiles = new List<string>();

        /// <summary>UniqueIds where known, else Element IDs.</summary>
        public List<object> Ids(bool first)
        {
            return Here.Where(e => e.First == first && (e.UniqueId != null || e.ElementId.HasValue))
                .Select(e => e.UniqueId != null ? (object)e.UniqueId : e.ElementId.Value).Distinct().ToList();
        }
    }

    /// <summary>One test with the cards that touch the open model.</summary>
    public sealed class ModelTest
    {
        public string Key;
        public string Name;
        public DateTime? LastRun;
        /// <summary>The Navisworks document and test, as an answer names them.</summary>
        public string Document;
        public string TestId;
        /// <summary>Who a clash can be assigned to.</summary>
        public List<string> Names = new List<string>();
        public List<ModelCard> Cards = new List<ModelCard>();
        /// <summary>Cards whose clashes are all approved or resolved.</summary>
        public List<ModelCard> Closed = new List<ModelCard>();

        public int Clashes { get { return Cards.Sum(c => c.Card.Clashes); } }

        public int ClosedClashes { get { return Closed.Sum(c => c.Card.Clashes); } }

        /// <summary>Less than <see cref="Clashes"/> when some were approved or resolved since the list was saved.</summary>
        public int OpenClashes
        {
            get { return Cards.Sum(c => c.Card.Items.Count == 0 ? c.Card.Clashes : c.Card.Items.Count(i => CardText.IsOpen(i.Status))); }
        }
    }

    /// <summary>What the Revit panel shows for the open model.</summary>
    public static class ClashesForModel
    {
        /// <param name="feeds">Newest first.</param>
        public static List<ModelTest> Find(IList<ClashFeed> feeds, string title, string path, string userName)
        {
            var known = new Dictionary<string, bool>(StringComparer.Ordinal); // the same few files on thousands of elements
            Func<string, bool> isHere = source =>
            {
                bool here;
                if (source == null) { return false; }
                if (!known.TryGetValue(source, out here))
                {
                    known[source] = here = DocumentNames.Match(source, title, path, userName) != DocumentNames.NoMatch;
                }
                return here;
            };

            var tests = new List<ModelTest>();
            foreach (ClashFeed feed in feeds)
            {
                bool about = false;
                var test = new ModelTest { Key = feed.Document + "|" + feed.TestId, Name = feed.Test, LastRun = feed.LastRun, Document = feed.Document, TestId = feed.TestId, Names = feed.Names };
                foreach (FeedCard card in feed.Cards.Concat(feed.Closed))
                {
                    var found = new ModelCard { Card = card };
                    foreach (FeedElement e in card.Elements)
                    {
                        if (e.Sources.Any(isHere)) { found.Here.Add(e); continue; }
                        string file = e.Sources.Count == 0 ? "a file Navisworks does not name" : DocumentNames.FileName(e.Sources[0]);
                        if (!found.OtherFiles.Contains(file)) { found.OtherFiles.Add(file); }
                    }
                    if (found.Here.Count == 0) { continue; }
                    about = true;
                    // An answer just sent moves the card at once, before Navisworks saves the list again.
                    (card.Items.Count > 0 && !card.Items.Any(i => CardText.IsOpen(i.Status)) ? test.Closed : test.Cards).Add(found);
                }
                if (about) { tests.Add(test); }
            }
            // The same test in several Navisworks files is one job saved under other names (an unsaved file, the NWC, then
            // the NWF): the one saved last counts. The others would only send answers to a file that is not open.
            return tests.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(g => g.Where(t => string.Equals(t.Document, g.First().Document, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        public static string LastRunText(ModelTest test)
        {
            return test.LastRun.HasValue
                ? "Last run in Navisworks: " + test.LastRun.Value.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)
                : "Last run in Navisworks: not known";
        }
    }

    /// <summary>Where the clash view is cut. Boxes are {minX, minY, minZ, maxX, maxY, maxZ}; no Revit types.</summary>
    public static class ClashBox
    {
        /// <summary>
        /// The box to show, without margin. The clash points win when they lie at the elements; else where item 1 and
        /// item 2 overlap; else all elements.
        /// </summary>
        /// <param name="points">The clash points read in different ways (shared, internal coordinates), best first.</param>
        /// <param name="near">How far outside the elements a point may be.</param>
        /// <param name="everything">All elements whatever the points say: for many clashes in one view.</param>
        public static double[] Choose(IList<double[]> points, IList<double[]> first, IList<double[]> second, double near, bool everything = false)
        {
            double[] a = Union(first), b = Union(second);
            double[] all = a == null ? b : b == null ? a : Union(new[] { a, b });
            if (everything) { return all; }
            if (all == null) { return points.FirstOrDefault(p => p != null); }
            foreach (double[] p in points)
            {
                if (p != null && Inside(p, all, near)) { return p; }
            }
            double[] common = a == null || b == null ? null : Overlap(a, b);
            return common ?? all;
        }

        /// <summary>The box around a transformed box's corners.</summary>
        public static double[] Transform(double[] box, Func<double, double, double, double[]> move)
        {
            var corners = new List<double[]>();
            for (int i = 0; i < 8; i++)
            {
                double[] p = move(box[(i & 1) == 0 ? 0 : 3], box[(i & 2) == 0 ? 1 : 4], box[(i & 4) == 0 ? 2 : 5]);
                corners.Add(new[] { p[0], p[1], p[2], p[0], p[1], p[2] });
            }
            return Union(corners);
        }

        public static double[] Grow(double[] box, double sideways, double up)
        {
            return new[] { box[0] - sideways, box[1] - sideways, box[2] - up, box[3] + sideways, box[4] + sideways, box[5] + up };
        }

        private static bool Inside(double[] p, double[] box, double near)
        {
            for (int i = 0; i < 3; i++)
            {
                if (p[i] < box[i] - near || p[i + 3] > box[i + 3] + near) { return false; }
            }
            return true;
        }

        private static double[] Overlap(double[] a, double[] b)
        {
            var o = new double[6];
            for (int i = 0; i < 3; i++)
            {
                o[i] = Math.Max(a[i], b[i]);
                o[i + 3] = Math.Min(a[i + 3], b[i + 3]);
                if (o[i] > o[i + 3]) { return null; }
            }
            return o;
        }

        private static double[] Union(IList<double[]> boxes)
        {
            double[] u = null;
            foreach (double[] b in boxes)
            {
                if (u == null) { u = (double[])b.Clone(); continue; }
                for (int i = 0; i < 3; i++)
                {
                    u[i] = Math.Min(u[i], b[i]);
                    u[i + 3] = Math.Max(u[i + 3], b[i + 3]);
                }
            }
            return u;
        }
    }
}
