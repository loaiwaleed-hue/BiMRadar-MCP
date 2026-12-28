using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>What the panel keeps of one test for its list and its search.</summary>
    public sealed class TestInfo
    {
        public int Total;
        public int Open;
        /// <summary>Its results could not be read.</summary>
        public bool Failed;
        public readonly List<string> ClashNames = new List<string>();
        /// <summary>Revit element ids of its clashes; empty unless the scan was asked for them.</summary>
        public readonly HashSet<long> ElementIds = new HashSet<long>();
    }

    /// <summary>
    /// Goes through the results of every test in small pieces: counts and clash names, and element ids when asked
    /// (much slower, so only when the user searches a number). Main thread only.
    /// </summary>
    public sealed class TestScan<T> where T : class
    {
        private readonly IClashStore<T> _store;
        private readonly IList<ClashTestEntry> _tests;
        private readonly ElementResolver<T> _resolver;
        private IEnumerator<ClashResultEntry> _results;
        private TestInfo _info;
        private int _next;

        /// <summary>By test id; a test is here once it was read completely.</summary>
        public readonly Dictionary<string, TestInfo> Tests = new Dictionary<string, TestInfo>(StringComparer.Ordinal);

        /// <param name="model">Null: element ids are not read.</param>
        public TestScan(IClashStore<T> store, IList<ClashTestEntry> tests, INavisModel<T> model)
        {
            _store = store;
            _tests = tests;
            if (model != null) { _resolver = new ElementResolver<T>(model, new ItemLocator<T>(model, new PathCache())); }
        }

        public bool WithIds { get { return _resolver != null; } }
        public int Total { get { return _tests.Count; } }
        public int Done { get { return _next; } }
        public bool Finished { get { return _next >= _tests.Count; } }

        /// <summary>Reads while <paramref name="keepGoing"/> says so, at least one step.</summary>
        public void Read(Func<bool> keepGoing)
        {
            while (!Finished)
            {
                ClashTestEntry test = _tests[_next];
                try
                {
                    if (_results == null)
                    {
                        _info = new TestInfo();
                        // A test that was never run has nothing to read.
                        bool never = !test.LastRun.HasValue && string.Equals(test.Status, "New", StringComparison.OrdinalIgnoreCase);
                        _results = (never ? Enumerable.Empty<ClashResultEntry>() : _store.Results(test)).GetEnumerator();
                    }
                    if (_results.MoveNext()) { Add(_results.Current); }
                    else { End(test); }
                }
                catch (Exception)
                {
                    _info = _info ?? new TestInfo();
                    _info.Failed = true;
                    End(test);
                }
                if (!keepGoing()) { return; }
            }
        }

        private void Add(ClashResultEntry result)
        {
            _info.Total++;
            if (ClashSplit.IsOpen(result.Status)) { _info.Open++; }
            if (!string.IsNullOrEmpty(result.Name)) { _info.ClashNames.Add(result.Name); }
            if (_resolver == null) { return; }
            var quick = _store as IClashSides<T>;
            ClashDetails<T> d = quick != null ? quick.Sides(result) : _store.Details(result);
            foreach (T item in new[] { d.Item1, d.Item2 })
            {
                if (item == null) { continue; }
                RevitIdentity revit = _resolver.Resolve(item).Revit;
                if (revit != null && revit.ElementId.HasValue) { _info.ElementIds.Add(revit.ElementId.Value); }
            }
        }

        private void End(ClashTestEntry test)
        {
            Tests[test.Id] = _info;
            if (_results != null) { _results.Dispose(); }
            _results = null;
            _info = null;
            _next++;
        }
    }

    /// <summary>The search box of the Test cards view. A number is a Revit element id, anything else is text.</summary>
    public sealed class PanelSearch
    {
        public readonly string Text;
        public readonly long? Id;

        public PanelSearch(string text)
        {
            Text = (text ?? "").Trim();
            long id;
            if (long.TryParse(Text, NumberStyles.None, CultureInfo.InvariantCulture, out id)) { Id = id; }
        }

        public bool Empty { get { return Text.Length == 0; } }

        private bool Has(string s) { return s != null && s.IndexOf(Text, StringComparison.OrdinalIgnoreCase) >= 0; }

        /// <param name="info">Null while the results are not read: only the name can be searched then.</param>
        public bool Matches(ClashTestEntry test, TestInfo info)
        {
            if (Empty) { return true; }
            if (Id.HasValue) { return info != null && info.ElementIds.Contains(Id.Value); }
            return Has(test.Name) || info != null && info.ClashNames.Any(Has);
        }

        public bool Matches<T>(PanelGroup<T> card) where T : class
        {
            if (Empty) { return true; }
            foreach (PanelClash<T> c in card.Clashes)
            {
                foreach (PanelSide<T> side in new[] { c.First, c.Second })
                {
                    if (side == null) { continue; }
                    if (Id.HasValue)
                    {
                        if (side.Element.Revit != null && side.Element.Revit.ElementId == Id) { return true; }
                    }
                    else if (Has(side.Element.Name) || Has(side.SystemName)) { return true; }
                }
                if (!Id.HasValue && Has(c.Name)) { return true; }
            }
            return !Id.HasValue && Has(card.Title);
        }

        /// <summary>The matching cards of the selected test; all of them when only the test's name matches.</summary>
        public IList<PanelGroup<T>> Cards<T>(IList<PanelGroup<T>> cards, string testName) where T : class
        {
            if (Empty) { return cards; }
            List<PanelGroup<T>> found = cards.Where(Matches).ToList();
            return found.Count == 0 && !Id.HasValue && Has(testName) ? cards : found;
        }
    }

    /// <summary>Which tests the combo of the panel lists, and in which order.</summary>
    public static class TestList
    {
        /// <summary>Up to this many tests, those without clashes are shown unless switched off.</summary>
        public const int ShowAllUpTo = 30;

        /// <summary>
        /// Indexes into <paramref name="tests"/>: open clashes first (most first), then only closed ones, then, when
        /// asked, the rest. The selected test is always there. While searching, every match is there.
        /// </summary>
        /// <param name="info">Null while the counts are not read: all tests, in the document's order.</param>
        public static List<int> Order(IList<ClashTestEntry> tests, IDictionary<string, TestInfo> info, bool showEmpty, string selected, PanelSearch search)
        {
            var listed = new List<KeyValuePair<int, int[]>>();
            for (int i = 0; i < tests.Count; i++)
            {
                TestInfo t = Of(info, tests[i]);
                bool here = tests[i].Id == selected;
                if (!here && !search.Matches(tests[i], t)) { continue; }
                int rank = info == null ? 0 : Rank(t);
                if (rank == 2 && !showEmpty && !here && search.Empty) { continue; }
                listed.Add(new KeyValuePair<int, int[]>(i, new[] { rank, rank == 0 && t != null ? -t.Open : 0 }));
            }
            return listed.OrderBy(p => p.Value[0]).ThenBy(p => p.Value[1]).ThenBy(p => p.Key).Select(p => p.Key).ToList();
        }

        /// <summary>0 open clashes, 1 only closed ones (or not readable), 2 no clashes.</summary>
        private static int Rank(TestInfo t) { return t == null ? 2 : t.Open > 0 ? 0 : t.Total > 0 || t.Failed ? 1 : 2; }

        private static TestInfo Of(IDictionary<string, TestInfo> info, ClashTestEntry test)
        {
            TestInfo t;
            return info != null && info.TryGetValue(test.Id, out t) ? t : null;
        }

        /// <summary>The id of the first test with open clashes as listed, or null.</summary>
        public static string FirstOpen(IList<ClashTestEntry> tests, IDictionary<string, TestInfo> info)
        {
            List<int> order = Order(tests, info, false, null, new PanelSearch(""));
            return order.Count > 0 && Rank(Of(info, tests[order[0]])) == 0 ? tests[order[0]].Id : null;
        }

        /// <summary>Is there a test the switch hides or shows?</summary>
        public static bool AnyWithoutClashes(IList<ClashTestEntry> tests, IDictionary<string, TestInfo> info)
        {
            return info != null && tests.Any(t => Rank(Of(info, t)) == 2);
        }

        /// <summary>"3 tests have open clashes, 600 have none, 78 not run yet".</summary>
        public static string Line(IList<ClashTestEntry> tests, IDictionary<string, TestInfo> info)
        {
            int open = 0, none = 0, never = 0, unread = 0;
            foreach (ClashTestEntry test in tests)
            {
                TestInfo t = Of(info, test);
                if (t != null && t.Open > 0) { open++; }
                else if (string.Equals(test.Status, "New", StringComparison.OrdinalIgnoreCase)) { never++; }
                else if (t == null || t.Failed) { unread++; }
                else { none++; }
            }
            return Number(open) + (open == 1 ? " test has" : " tests have") + " open clashes, " + Number(none) + (none == 1 ? " has" : " have") + " none, "
                + Number(never) + " not run yet" + (unread == 0 ? "" : ", " + Number(unread) + " not read");
        }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
    }
}
