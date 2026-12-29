using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Collects the rows of a report, in pieces so that the caller can give Navisworks the main thread back between
    /// them. Results are read the same way as for the Clashes panel. Main thread only.
    /// </summary>
    public sealed class ClashReportBuilder<T> where T : class
    {
        private const int MaxComment = 2000;

        private sealed class Part
        {
            internal ClashTestEntry Test;
            internal List<ClashResultEntry> Entries;
        }

        private readonly IClashStore<T> _store;
        private readonly INavisModel<T> _model;
        private readonly PathCache _cache;
        private readonly ReportSources<T> _sources;
        private readonly ScanBudget _budget;
        private readonly int _max;
        private readonly List<Part> _parts = new List<Part>();
        private readonly ModelLookup<T> _lookup;
        private readonly CachedSets _sets;
        private readonly List<string> _missingSets = new List<string>();
        private int _part, _next;
        private PanelReader<T> _reader;
        private PanelRules<T> _rules;
        private bool _noGrid, _done;

        private readonly List<T> _first = new List<T>(), _second = new List<T>();
        private readonly Dictionary<T, string> _paths = new Dictionary<T, string>();

        public readonly Report Report = new Report();
        /// <summary>The element of a row, for its picture; null when not known.</summary>
        public T ItemOf(int row, bool first) { return (first ? _first : _second)[row]; }
        /// <summary>Results that fit the filter, also those beyond the limit.</summary>
        public int Total { get; private set; }
        public int Done { get { return Report.Rows.Count; } }
        public bool Finished { get { return _done; } }

        public ClashReportBuilder(IClashStore<T> store, INavisModel<T> model, PathCache cache, IList<ClashTestEntry> tests,
            ClashFilter filter, ReportSources<T> sources, string documentTitle, DateTime now, ScanBudget budget, int maxRows)
        {
            _store = store;
            _model = model;
            _cache = cache;
            _sources = sources ?? new ReportSources<T>();
            _budget = budget;
            _max = maxRows;
            Report.Title = "Clash report: " + documentTitle;
            Report.Created = ClashQueries<T>.Time(now);
            Report.State = new HistoryState { Time = now };
            foreach (ClashTestEntry test in tests)
            {
                var part = new Part { Test = test, Entries = new List<ClashResultEntry>() };
                Report.Tests.Add(Heading(test));
                var results = new List<ClashResultEntry>(store.Results(test));
                // Every clash, before the filter: changes and totals must not depend on what is listed.
                Report.State.Add(test, results);
                foreach (ClashResultEntry r in results)
                {
                    Report.AddFound(r.Created);
                    if (filter.Matches(r)) { part.Entries.Add(r); }
                }
                Total += part.Entries.Count;
                if (part.Entries.Count > 0) { _parts.Add(part); }
            }
            if (_sources.Disciplines != null) { _lookup = new ModelLookup<T>(model); }
            if (_sources.Sets != null) { _sets = new CachedSets(_sources.Sets); }
            if (_sources.RulesBroken) { Report.Notes.Add("Priorities are missing: the clash rules of the project cannot be read."); }
            if (_sources.Rules != null)
            {
                foreach (ClashPriority p in _sources.Rules.Priorities)
                {
                    Report.Priorities.Add(new ReportPriority { Name = p.Name, Color = ClashRuleSet.IsColor(p.Color) ? p.Color : null });
                }
            }
        }

        private ReportTest Heading(ClashTestEntry test)
        {
            var heading = new ReportTest { Id = test.Id, Name = test.Name, Status = test.Status };
            try
            {
                var tests = _store as IClashTestStore<T>;
                ClashTestSettings settings = tests == null ? null : tests.Settings(test);
                if (settings != null)
                {
                    heading.Type = settings.Type;
                    double? mm = LengthUnits.ToMillimetres(_store.Units);
                    if (mm.HasValue) { heading.ToleranceMm = LengthUnits.Text(settings.Tolerance * mm.Value); }
                }
            }
            catch (Exception ex) { Note("Type and tolerance of some tests could not be read (" + TextLimit.Cap(ex.Message, 200) + ")."); }
            return heading;
        }

        /// <summary>What the history keeps of one side, to tell later whether it was deleted.</summary>
        private HistoryElement Remembered(PanelSide<T> side, string name, string elementId)
        {
            if (side == null) { return null; }
            T item = side.Element.Item;
            var e = new HistoryElement { Id = elementId, Name = name, File = side.Element.SourceFile, Path = PathOf(item) };
            try
            {
                Guid guid = _model.InstanceGuid(item);
                if (guid != Guid.Empty) { e.Guid = guid.ToString(); }
            }
            catch (Exception) { } // without it the place in the tree tells
            return e;
        }

        /// <summary>The names from the top of the selection tree down to the item.</summary>
        private string PathOf(T item)
        {
            if (item == null) { return null; }
            string path;
            if (_paths.TryGetValue(item, out path)) { return path; }
            try
            {
                var names = new List<string>();
                T current = item;
                for (int level = 0; current != null && level < ItemId.MaxPathLength; level++)
                {
                    string name = _model.DisplayName(current);
                    names.Add(string.IsNullOrEmpty(name) ? _model.ClassName(current) : name);
                    current = _model.Parent(current);
                }
                names.Reverse();
                path = TextLimit.Cap(string.Join(" / ", names.ToArray()), 1000);
            }
            catch (Exception) { path = null; }
            _paths[item] = path;
            return path;
        }

        /// <summary>Reads results while <paramref name="keepGoing"/> says so, at least one.</summary>
        public void Read(Func<bool> keepGoing)
        {
            while (!_done)
            {
                if (_part >= _parts.Count) { Finish(); return; }
                Part part = _parts[_part];
                if (_next >= part.Entries.Count)
                {
                    _part++;
                    _next = 0;
                    _reader = null;
                    continue;
                }
                if (Report.Rows.Count >= _max || !_budget.Take()) { Finish(); return; }
                if (_reader == null)
                {
                    _reader = new PanelReader<T>(_store, _model, part.Entries, _cache);
                    _rules = _sources.Rules == null || _sets == null ? null
                        : new PanelRules<T>(_sources.Rules, part.Test.Name, _sets, _model);
                }
                _reader.Read(() => false);
                Report.Rows.Add(Row(part.Test, part.Entries[_next], _reader.Clashes[_next]));
                _next++;
                if (!keepGoing()) { return; }
            }
        }

        private void Finish()
        {
            _done = true;
            if (Report.Rows.Count < Total)
            {
                Report.Truncation = "Only " + Report.Rows.Count.ToString(CultureInfo.InvariantCulture) + " of "
                    + Total.ToString(CultureInfo.InvariantCulture)
                    + " clashes are listed (size or time limit). Export one test or one status at a time.";
            }
            if (_missingSets.Count > 0)
            {
                Report.Notes.Add("Some priorities may be missing. Search set not found: " + string.Join(", ", _missingSets.ToArray()) + ".");
            }
        }

        private ReportRow Row(ClashTestEntry test, ClashResultEntry r, PanelClash<T> c)
        {
            var row = new ReportRow
            {
                TestId = test.Id, Id = r.Id, Test = test.Name, Group = r.GroupName, Name = r.Name, Status = r.Status, AssignedTo = c.AssignedTo,
                Level = (c.First == null ? null : c.First.Level) ?? (c.Second == null ? null : c.Second.Level)
            };
            if (c.DistanceMm.HasValue) { row.DistanceMm = LengthUnits.Text(c.DistanceMm.Value); }
            if (c.PointMm != null)
            {
                row.X = LengthUnits.Text(c.PointMm[0]);
                row.Y = LengthUnits.Text(c.PointMm[1]);
                row.Z = LengthUnits.Text(c.PointMm[2]);
            }
            Item(c.First, out row.Item1, out row.Item1ElementId, out row.Item1UniqueId);
            Item(c.Second, out row.Item2, out row.Item2ElementId, out row.Item2UniqueId);
            if (_lookup != null)
            {
                row.Discipline1 = Discipline(c.FirstItem);
                row.Discipline2 = Discipline(c.SecondItem);
            }
            row.Priority = Priority(c);
            _first.Add(c.First == null ? null : c.First.Element.Item);
            _second.Add(c.Second == null ? null : c.Second.Element.Item);
            row.Key1 = c.First == null ? null : c.First.Element.Key;
            row.Key2 = c.Second == null ? null : c.Second.Element.Key;
            if (!_noGrid)
            {
                // Asked once when the host cannot say: the rest of the report does not depend on it.
                try { row.Grid = _store.GridName(r); }
                catch (Exception) { _noGrid = true; }
            }
            if (c.Created.HasValue) { row.Found = c.Created.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }
            row.Deleted1 = c.First == null && c.FirstItem == null;
            row.Deleted2 = c.Second == null && c.SecondItem == null;
            row.Path1 = PathOf(c.FirstItem);
            row.Path2 = PathOf(c.SecondItem);
            row.Element1 = Remembered(c.First, row.Item1, row.Item1ElementId);
            row.Element2 = Remembered(c.Second, row.Item2, row.Item2ElementId);
            Comments(r, row);
            return row;
        }

        private static void Item(PanelSide<T> side, out string name, out string elementId, out string uniqueId)
        {
            name = null;
            elementId = null;
            uniqueId = null;
            if (side == null) { return; }
            name = side.Element.Name;
            if (side.Element.Revit == null) { return; }
            if (side.Element.Revit.ElementId.HasValue) { elementId = side.Element.Revit.ElementId.Value.ToString(CultureInfo.InvariantCulture); }
            uniqueId = side.Element.Revit.UniqueId;
        }

        private string Discipline(T item)
        {
            string file = _lookup.FileOf(item);
            return file == null ? null : _sources.Disciplines.Of(file);
        }

        private string Priority(PanelClash<T> clash)
        {
            if (_rules == null) { return null; }
            try
            {
                RuleHit hit = _rules.Hit(clash);
                foreach (string set in _rules.MissingSets)
                {
                    if (!_missingSets.Contains(set)) { _missingSets.Add(set); }
                }
                return hit == null || hit.Priority == null ? null : hit.Priority.Name;
            }
            catch (Exception ex)
            {
                _rules = null;
                Note("Some priorities are missing: the rules could not be applied (" + TextLimit.Cap(ex.Message, 200) + ").");
                return null;
            }
        }

        private void Comments(ClashResultEntry r, ReportRow row)
        {
            var lines = new List<string>();
            try
            {
                var all = new List<ClashComment>(_store.Comments(r));
                // Oldest first; comments without a date keep their place at the start.
                var order = new List<int>();
                for (int i = 0; i < all.Count; i++) { order.Add(i); }
                order.Sort((a, b) =>
                {
                    int by = Nullable.Compare(all[a].Created, all[b].Created);
                    return by != 0 ? by : a.CompareTo(b);
                });
                foreach (ClashComment c in all) { lines.Add((c.Author ?? "") + ": " + TextLimit.Cap(c.Body ?? "", 500)); }
                foreach (int i in order)
                {
                    row.Notes.Add(new ReportComment
                    {
                        Author = all[i].Author ?? "",
                        Date = all[i].Created.HasValue ? all[i].Created.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "",
                        Body = TextLimit.Cap(all[i].Body ?? "", MaxComment)
                    });
                }
            }
            catch (CommentsUnavailableException ex)
            {
                lines.Add("(" + ex.Message + ")");
                row.Notes.Add(new ReportComment { Author = "", Date = "", Body = "(" + ex.Message + ")" });
                Note("Some comments could not be read.");
            }
            row.Comments = string.Join("\n", lines);
        }

        private void Note(string text)
        {
            if (!Report.Notes.Contains(text)) { Report.Notes.Add(text); }
        }

        /// <summary>A search set of a rule is run once for the whole report, not once per test.</summary>
        private sealed class CachedSets : ISetContents<T>
        {
            private readonly ISetContents<T> _inner;
            private readonly Dictionary<string, List<T>> _items = new Dictionary<string, List<T>>(StringComparer.Ordinal);
            private IList<SetNode> _tree;

            internal CachedSets(ISetContents<T> inner) { _inner = inner; }

            public IList<SetNode> Tree() { return _tree ?? (_tree = _inner.Tree()); }

            public IEnumerable<T> ItemsOf(SetNode set)
            {
                string key = set.IndexPath == null ? set.Path : string.Join("/", set.IndexPath);
                List<T> items;
                if (!_items.TryGetValue(key, out items)) { _items[key] = items = new List<T>(_inner.ItemsOf(set)); }
                return items;
            }
        }
    }
}
