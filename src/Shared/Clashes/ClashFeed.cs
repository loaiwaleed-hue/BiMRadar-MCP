using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BIMRadar.Mcp.Shared.Clashes
{
    /// <summary>One element of a card: enough to find it in Revit.</summary>
    public sealed class FeedElement
    {
        /// <summary>True for item 1 (red), false for item 2 (green).</summary>
        public bool First;
        public long? ElementId;
        public string UniqueId;
        /// <summary>The design file and the file Navisworks loaded.</summary>
        public List<string> Sources = new List<string>();
    }

    /// <summary>One clash of a card as it was when the list was saved: enough to answer it from Revit.</summary>
    public sealed class FeedClash
    {
        /// <summary>The id Navisworks keeps for the clash.</summary>
        public string Id;
        public string Name;
        public string Status;
        /// <summary>"" when nobody.</summary>
        public string Assigned;
        /// <summary>Item 1 and item 2 in the card's elements; -1 when not known.</summary>
        public int First = -1, Second = -1;
    }

    /// <summary>One card as the Navisworks panel shows it, as plain data.</summary>
    public sealed class FeedCard
    {
        public string Key;
        public string Title;
        public string Subtitle;
        /// <summary>Null when the project has no rules, or none fits.</summary>
        public string Priority;
        public string PriorityColor;
        public string Depth;
        public string Status;
        public string Assigned;
        public string FirstNames;
        public string SecondNames;
        public int Clashes;
        /// <summary>The box around the clash points, x y z in mm in the coordinates of Navisworks; null when unknown.</summary>
        public double[] MinMm;
        public double[] MaxMm;
        public List<FeedElement> Elements = new List<FeedElement>();
        /// <summary>The single clashes; empty in a list saved by an older version.</summary>
        public List<FeedClash> Items = new List<FeedClash>();
    }

    /// <summary>The open clashes of one test, saved by the Navisworks panel for the Revit panel.</summary>
    public sealed class ClashFeed
    {
        public string Document;
        public string TestId;
        public string Test;
        public DateTime? LastRun;
        public DateTime SavedUtc;
        /// <summary>Who a clash can be assigned to: the project's departments and saved names. Empty in an older list.</summary>
        public List<string> Names = new List<string>();
        public List<FeedCard> Cards = new List<FeedCard>();
        /// <summary>Approved and resolved clashes, not all of them when there are many; empty in an older list.</summary>
        public List<FeedCard> Closed = new List<FeedCard>();
        /// <summary>All approved and resolved clashes.</summary>
        public int ClosedClashes;

        private const int Format = 1;

        /// <summary>
        /// An element that was deleted is no longer in the Navisworks file, so a clash solved that way has lost it. The
        /// list saved before still knows it.
        /// </summary>
        public void KeepElements(ClashFeed before)
        {
            if (before == null) { return; }
            var known = new Dictionary<string, KeyValuePair<FeedCard, FeedClash>>(StringComparer.OrdinalIgnoreCase);
            foreach (FeedCard c in before.Cards.Concat(before.Closed)) { foreach (FeedClash i in c.Items) { known[i.Id] = new KeyValuePair<FeedCard, FeedClash>(c, i); } }
            foreach (FeedCard card in Closed)
            {
                foreach (FeedClash clash in card.Items)
                {
                    KeyValuePair<FeedCard, FeedClash> old;
                    if (clash.First >= 0 && clash.Second >= 0 || !known.TryGetValue(clash.Id, out old)) { continue; }
                    if (clash.First < 0) { clash.First = Copy(card, old.Key, old.Value.First, true); }
                    if (clash.Second < 0) { clash.Second = Copy(card, old.Key, old.Value.Second, false); }
                }
            }
        }

        private static int Copy(FeedCard card, FeedCard old, int index, bool first)
        {
            if (index < 0 || index >= old.Elements.Count) { return -1; }
            FeedElement e = old.Elements[index];
            int there = card.Elements.FindIndex(x => x.First == first && x.ElementId == e.ElementId && x.UniqueId == e.UniqueId);
            if (there >= 0) { return there; }
            card.Elements.Add(e);
            card.Title = old.Title;
            if (first) { card.FirstNames = old.FirstNames; } else { card.SecondNames = old.SecondNames; }
            return card.Elements.Count - 1;
        }

        public string ToJson()
        {
            // File names repeat on every element, so they are kept once.
            var sources = new List<object>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            List<object> cards = Write(Cards, sources, index), closed = Write(Closed, sources, index);
            return Json.Serialize(new Dictionary<string, object>
            {
                { "format", Format }, { "document", Document }, { "testId", TestId }, { "test", Test },
                { "lastRun", LastRun.HasValue ? LastRun.Value.ToString("s", CultureInfo.InvariantCulture) : null },
                { "savedUtc", SavedUtc.ToString("s", CultureInfo.InvariantCulture) }, { "names", Names.Select(n => (object)n).ToList() }, { "sources", sources }, { "cards", cards },
                { "closed", closed }, { "closedClashes", ClosedClashes }
            });
        }

        private static List<object> Write(List<FeedCard> list, List<object> sources, Dictionary<string, int> index)
        {
            var cards = new List<object>();
            foreach (FeedCard c in list)
            {
                var elements = new List<object>();
                foreach (FeedElement e in c.Elements)
                {
                    var files = new List<object>();
                    foreach (string s in e.Sources)
                    {
                        int n;
                        if (!index.TryGetValue(s, out n)) { index[s] = n = sources.Count; sources.Add(s); }
                        files.Add(n);
                    }
                    var item = new Dictionary<string, object> { { "side", e.First ? 1 : 2 }, { "files", files } };
                    if (e.ElementId.HasValue) { item["id"] = e.ElementId.Value; }
                    if (e.UniqueId != null) { item["uid"] = e.UniqueId; }
                    elements.Add(item);
                }
                cards.Add(new Dictionary<string, object>
                {
                    { "key", c.Key }, { "title", c.Title }, { "subtitle", c.Subtitle }, { "priority", c.Priority }, { "color", c.PriorityColor },
                    { "depth", c.Depth }, { "status", c.Status }, { "assigned", c.Assigned }, { "first", c.FirstNames }, { "second", c.SecondNames },
                    { "clashes", c.Clashes }, { "min", Numbers(c.MinMm) }, { "max", Numbers(c.MaxMm) }, { "elements", elements },
                    {
                        "items", c.Items.Select(i => (object)new Dictionary<string, object>
                        {
                            { "id", i.Id }, { "name", i.Name }, { "status", i.Status }, { "assigned", i.Assigned }, { "a", i.First }, { "b", i.Second }
                        }).ToList()
                    }
                });
            }
            return cards;
        }

        /// <summary>Null when the text is not a clash list this version can read.</summary>
        public static ClashFeed FromJson(string text)
        {
            var d = Json.Parse(text) as Dictionary<string, object>;
            if (d == null || Whole(d, "format") != Format) { return null; }
            List<object> names = Items(d, "sources");
            DateTime time;
            var feed = new ClashFeed { Document = Text(d, "document"), TestId = Text(d, "testId"), Test = Text(d, "test") };
            if (DateTime.TryParse(Text(d, "lastRun"), CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) { feed.LastRun = time; }
            if (DateTime.TryParse(Text(d, "savedUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) { feed.SavedUtc = time; }
            feed.Names.AddRange(Items(d, "names").OfType<string>());
            Read(feed.Cards, Items(d, "cards"), names);
            Read(feed.Closed, Items(d, "closed"), names);
            feed.ClosedClashes = (int)(Whole(d, "closedClashes") ?? 0);
            return feed;
        }

        private static void Read(List<FeedCard> cards, List<object> list, List<object> names)
        {
            foreach (Dictionary<string, object> c in list.OfType<Dictionary<string, object>>())
            {
                var card = new FeedCard
                {
                    Key = Text(c, "key"), Title = Text(c, "title"), Subtitle = Text(c, "subtitle"), Priority = Text(c, "priority"), PriorityColor = Text(c, "color"),
                    Depth = Text(c, "depth"), Status = Text(c, "status"), Assigned = Text(c, "assigned"), FirstNames = Text(c, "first"), SecondNames = Text(c, "second"),
                    Clashes = (int)(Whole(c, "clashes") ?? 0), MinMm = Point(c, "min"), MaxMm = Point(c, "max")
                };
                foreach (Dictionary<string, object> e in Items(c, "elements").OfType<Dictionary<string, object>>())
                {
                    var element = new FeedElement { First = Whole(e, "side") == 1, ElementId = Whole(e, "id"), UniqueId = Text(e, "uid") };
                    foreach (object n in Items(e, "files"))
                    {
                        long i = Convert.ToInt64(n, CultureInfo.InvariantCulture);
                        if (i >= 0 && i < names.Count) { element.Sources.Add(names[(int)i] as string); }
                    }
                    card.Elements.Add(element);
                }
                foreach (Dictionary<string, object> i in Items(c, "items").OfType<Dictionary<string, object>>())
                {
                    card.Items.Add(new FeedClash { Id = Text(i, "id"), Name = Text(i, "name"), Status = Text(i, "status"), Assigned = Text(i, "assigned"),
                        First = (int)(Whole(i, "a") ?? -1), Second = (int)(Whole(i, "b") ?? -1) });
                }
                cards.Add(card);
            }
        }

        private static List<object> Numbers(double[] p) { return p == null ? null : p.Select(v => (object)Math.Round(v, 1)).ToList(); }

        private static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        private static string Text(Dictionary<string, object> d, string key) { return Get(d, key) as string; }

        private static long? Whole(Dictionary<string, object> d, string key)
        {
            object v = Get(d, key);
            return v == null || v is string || v is bool ? (long?)null : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }

        private static List<object> Items(Dictionary<string, object> d, string key) { return Get(d, key) as List<object> ?? new List<object>(); }

        private static double[] Point(Dictionary<string, object> d, string key)
        {
            var list = Get(d, key) as List<object>;
            return list == null || list.Count != 3 ? null : list.Select(v => Convert.ToDouble(v, CultureInfo.InvariantCulture)).ToArray();
        }
    }

    /// <summary>
    /// Where the clash lists live: one folder per Navisworks document, one file per test. The time of the test's last
    /// run is in the file name, so "is this saved already?" needs no reading.
    /// </summary>
    public sealed class ClashFeedStore
    {
        private readonly string _root;

        public ClashFeedStore(string root) { _root = root; }

        public static string DefaultRoot()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMRadar", "Mcp", "clashes");
        }

        /// <summary>A short name that is the same in every process (string.GetHashCode is not).</summary>
        internal static string Hash(string text)
        {
            ulong h = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes((text ?? "").ToUpperInvariant())) { h = unchecked((h ^ b) * 1099511628211UL); }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }

        private string Folder(string document) { return Path.Combine(_root, Hash(document)); }

        private static string Name(string testId, DateTime? lastRun)
        {
            return Hash(testId) + "-" + (lastRun.HasValue ? lastRun.Value.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) : "0") + ".json";
        }

        public bool Has(string document, string testId, DateTime? lastRun) { return File.Exists(Path.Combine(Folder(document), Name(testId, lastRun))); }

        /// <summary>What is saved for a test now, or null.</summary>
        public ClashFeed Load(string document, string testId)
        {
            string folder = Folder(document);
            if (!Directory.Exists(folder)) { return null; }
            foreach (string file in Directory.GetFiles(folder, Hash(testId) + "-*.json"))
            {
                try { return ClashFeed.FromJson(File.ReadAllText(file, Encoding.UTF8)); }
                catch (Exception) { } // only used to remember elements
            }
            return null;
        }

        /// <summary>Replaces what was saved for this test.</summary>
        public void Save(ClashFeed feed)
        {
            string folder = Folder(feed.Document);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Name(feed.TestId, feed.LastRun)), temp = path + ".tmp";
            File.WriteAllText(temp, feed.ToJson(), new UTF8Encoding(false));
            if (File.Exists(path)) { File.Delete(path); }
            File.Move(temp, path);
            foreach (string old in Directory.GetFiles(folder, Hash(feed.TestId) + "-*.json"))
            {
                if (!string.Equals(Path.GetFileName(old), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) { File.Delete(old); }
            }
        }

        /// <summary>Removes the lists of tests the document no longer has.</summary>
        public void Prune(string document, IEnumerable<string> testIds)
        {
            string folder = Folder(document);
            if (!Directory.Exists(folder)) { return; }
            var keep = new HashSet<string>(testIds.Select(Hash), StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                if (!keep.Contains(Path.GetFileName(file).Split('-')[0])) { File.Delete(file); }
            }
        }

        /// <summary>Changes when any list was added, replaced or removed.</summary>
        public string Stamp()
        {
            var sb = new StringBuilder();
            foreach (string file in Files())
            {
                sb.Append(file).Append('|').Append(File.GetLastWriteTimeUtc(file).Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Every list that can be read, newest first. One that cannot is left out and named in <paramref name="problems"/>.</summary>
        public List<ClashFeed> LoadAll(IList<string> problems)
        {
            var feeds = new List<ClashFeed>();
            foreach (string file in Files())
            {
                try
                {
                    ClashFeed feed = ClashFeed.FromJson(File.ReadAllText(file, Encoding.UTF8));
                    if (feed != null) { feeds.Add(feed); }
                    else { problems.Add(file + ": saved by another version."); }
                }
                catch (Exception ex) { problems.Add(file + ": " + ex.Message); }
            }
            return feeds.OrderByDescending(f => f.SavedUtc).ThenBy(f => f.Test, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private List<string> Files()
        {
            if (!Directory.Exists(_root)) { return new List<string>(); }
            return Directory.GetFiles(_root, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToList();
        }
    }
}
