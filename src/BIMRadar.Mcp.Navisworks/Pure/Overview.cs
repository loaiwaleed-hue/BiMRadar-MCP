using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The one place that says which clash statuses still need work. The Overview's Open, Closed, Outstanding and
    /// matrix all follow it. Reviewed is open until someone approves or resolves it, the same as on the cards.
    /// </summary>
    public static class ClashSplit
    {
        private static readonly string[] Closed = { "Approved", "Resolved" };

        /// <summary>New, Active and Reviewed (and a status nobody knows: work must not disappear).</summary>
        public static bool IsOpen(string status)
        {
            foreach (string s in Closed) { if (string.Equals(s, status, StringComparison.OrdinalIgnoreCase)) { return false; } }
            return true;
        }
    }

    /// <summary>A store that can give the two items of a result without reading everything else about it.</summary>
    public interface IClashSides<T> where T : class
    {
        /// <summary>Item1, Item2 and Distance.</summary>
        ClashDetails<T> Sides(ClashResultEntry result);
    }

    /// <summary>
    /// Which model file an item belongs to: the nearest file above it. A published NWD is one loaded model that holds the
    /// others, so its inner files are used instead of the NWD itself. Main thread only.
    /// </summary>
    public sealed class ModelLookup<T> where T : class
    {
        private readonly INavisModel<T> _model;
        private readonly Dictionary<T, int> _known = new Dictionary<T, int>();
        private readonly List<T> _walked = new List<T>();

        private const int MaxNesting = 8;
        private const int MaxChildrenRead = 5000;

        /// <summary>The model files, in the document's order.</summary>
        public readonly List<string> Files = new List<string>();
        /// <summary>The top item of each of <see cref="Files"/>; null when a model has none.</summary>
        public readonly List<T> FileRoots = new List<T>();

        public ModelLookup(INavisModel<T> model)
        {
            _model = model;
            foreach (ModelEntry<T> entry in model.Models)
            {
                string file = string.IsNullOrEmpty(entry.FileName) ? entry.SourceFileName : entry.FileName;
                if (string.IsNullOrEmpty(file)) { file = "Model " + (Files.Count + 1); }
                Add(entry.Root, file, entry.Root == null ? null : model.ClassName(entry.Root), 0);
            }
        }

        private void Add(T item, string file, string fileClass, int depth)
        {
            List<T> inner = item == null || depth >= MaxNesting ? null : InnerFiles(item, fileClass);
            if (inner == null || inner.Count == 0)
            {
                if (item != null) { _known[item] = Files.Count; }
                Files.Add(file);
                FileRoots.Add(item);
                return;
            }
            _known[item] = -1;      // only a container; something placed directly in it shows as "Unknown"
            foreach (T child in inner) { Add(child, _model.DisplayName(child), fileClass, depth + 1); }
        }

        /// <summary>
        /// Children that are files too: the same class as the loaded file itself (its name depends on the Navisworks
        /// language, so it is compared, not spelled out) and a name with a file extension.
        /// </summary>
        private List<T> InnerFiles(T item, string fileClass)
        {
            var found = new List<T>();
            if (string.IsNullOrEmpty(fileClass)) { return found; }
            int read = 0;
            foreach (T child in _model.Children(item))
            {
                if (++read > MaxChildrenRead) { break; }
                if (_model.ClassName(child) == fileClass && HasFileExtension(_model.DisplayName(child))) { found.Add(child); }
            }
            return found;
        }

        private static bool HasFileExtension(string name)
        {
            int dot = string.IsNullOrEmpty(name) ? -1 : name.LastIndexOf('.');
            int length = dot < 1 ? 0 : name.Length - dot - 1;
            if (length < 2 || length > 5) { return false; }
            bool letter = false;
            for (int i = dot + 1; i < name.Length; i++)
            {
                if (!char.IsLetterOrDigit(name[i])) { return false; }
                if (char.IsLetter(name[i])) { letter = true; }
            }
            return letter;
        }

        /// <summary>The index of the model, or -1. Every item passed on the way up is remembered.</summary>
        public int ModelOf(T item)
        {
            _walked.Clear();
            int index = -1;
            T current = item;
            for (int level = 0; current != null && level < ItemId.MaxPathLength; level++)
            {
                if (_known.TryGetValue(current, out index)) { break; }
                index = -1;
                _walked.Add(current);
                current = _model.Parent(current);
            }
            foreach (T passed in _walked) { _known[passed] = index; }
            return index;
        }

        public string FileOf(T item)
        {
            int index = item == null ? -1 : ModelOf(item);
            return index < 0 ? null : Files[index];
        }
    }

    public static class DisciplineCards
    {
        /// <summary>The clashes of one test that belong to the picked cell or heading, for the cards behind it.</summary>
        public static List<PanelClash<T>> Filter<T>(IList<PanelClash<T>> clashes, ModelLookup<T> lookup, DisciplineMap map, DisciplinePick pick)
            where T : class
        {
            var kept = new List<PanelClash<T>>();
            foreach (PanelClash<T> c in clashes)
            {
                if (pick.Matches(DisciplineColumn.KeyOf(lookup.FileOf(c.FirstItem), map), DisciplineColumn.KeyOf(lookup.FileOf(c.SecondItem), map)))
                {
                    kept.Add(c);
                }
            }
            return kept;
        }
    }

    /// <summary>Clashes of one test with the same two models and the same priority.</summary>
    public struct OverviewCell
    {
        /// <summary>Model indexes, A &lt;= B; -1 = not known.</summary>
        public int A;
        public int B;
        /// <summary>Index in <see cref="OverviewData.Priorities"/>, -1 = none.</summary>
        public int Priority;
        public int Total;
        public int Open;
    }

    /// <summary>All that is kept of one test: counts, never the clashes.</summary>
    public sealed class OverviewTest
    {
        public string Id;
        public string Name;
        /// <summary>The host's test status (New, Old, Partial, Complete).</summary>
        public string Status;
        /// <summary>The priority set on the test itself, -1 = none.</summary>
        public int SetPriority = -1;
        /// <summary>Why its results could not be read, or null.</summary>
        public string Error;
        public int Total;
        public int Open;
        private readonly Dictionary<long, OverviewCell> _cells = new Dictionary<long, OverviewCell>();

        public IEnumerable<OverviewCell> Cells { get { return _cells.Values; } }

        public void Add(int modelA, int modelB, int priority, bool open)
        {
            int a = Math.Min(modelA, modelB), b = Math.Max(modelA, modelB);
            long key = ((long)(a + 1) << 40) | ((long)(b + 1) << 16) | (long)(priority + 1);
            OverviewCell cell;
            if (!_cells.TryGetValue(key, out cell)) { cell = new OverviewCell { A = a, B = b, Priority = priority }; }
            cell.Total++;
            Total++;
            if (open) { cell.Open++; Open++; }
            _cells[key] = cell;
        }

        /// <summary>What to say about a test whose results are missing or old; null when there is nothing to say.</summary>
        public string Note
        {
            get
            {
                if (Error != null) { return "Could not be read"; }
                if (string.Equals(Status, "New", StringComparison.OrdinalIgnoreCase)) { return "Not run"; }
                if (string.Equals(Status, "Old", StringComparison.OrdinalIgnoreCase)) { return "Out of date"; }
                if (string.Equals(Status, "Partial", StringComparison.OrdinalIgnoreCase)) { return "Not finished"; }
                return null;
            }
        }
    }

    /// <summary>The cached result of one read of the whole document.</summary>
    public sealed class OverviewData
    {
        /// <summary>The loaded model files.</summary>
        public IList<string> Models = new List<string>();
        /// <summary>The project's priorities, most important first; empty when the project has none.</summary>
        public IList<ClashPriority> Priorities = new List<ClashPriority>();
        public readonly List<OverviewTest> Tests = new List<OverviewTest>();
        /// <summary>Why priorities are not shown although the project has them, or null.</summary>
        public string Problem;
    }

    /// <summary>
    /// Reads every result of every test in small pieces, so that the caller can give Navisworks the main thread back
    /// between them. A test appears in <see cref="Data"/> once it was read completely. Main thread only.
    /// </summary>
    public sealed class OverviewReader<T> where T : class
    {
        private readonly IClashStore<T> _store;
        private readonly INavisModel<T> _model;
        private readonly ModelLookup<T> _lookup;
        private readonly IList<ClashTestEntry> _tests;
        private readonly PanelRules<T>[] _rules;
        private readonly ClashRuleSet _ruleSet;
        private readonly bool _categories, _levels, _sets, _overlap;
        private readonly ISetContents<T> _setContents;
        private readonly Dictionary<T, PanelSide<T>> _sides = new Dictionary<T, PanelSide<T>>();
        private readonly ElementResolver<T> _resolver;
        private readonly double _mm;
        private PanelRules<T> _current;
        private IEnumerator<ClashResultEntry> _results;
        private OverviewTest _test;
        private int _next;

        public readonly OverviewData Data = new OverviewData();
        /// <summary>Clashes read so far.</summary>
        public int ClashesRead { get; private set; }

        public OverviewReader(IClashStore<T> store, INavisModel<T> model, ISetContents<T> sets, ClashRuleSet rules)
        {
            _store = store;
            _model = model;
            _setContents = sets;
            _lookup = new ModelLookup<T>(model);
            Data.Models = _lookup.Files;
            _tests = store.Tests();
            _ruleSet = rules == null ? new ClashRuleSet() : rules.Copy();
            // Priorities nothing here uses are of another project that shares the file.
            var names = new List<string>();
            foreach (ClashTestEntry t in _tests) { names.Add(t.Name); }
            HashSet<string> used = _ruleSet.UsedPriorities(names);
            _ruleSet.Priorities.RemoveAll(p => !used.Contains(p.Name));

            bool ruled = _ruleSet.Rules.Count > 0;
            foreach (ClashTestOverride t in _ruleSet.Tests) { ruled |= t.Priority != null; }
            if (!ruled || _ruleSet.Priorities.Count == 0) { return; }
            var priorities = new List<ClashPriority>();
            foreach (ClashPriority p in _ruleSet.Priorities) { priorities.Add(_ruleSet.Priority(p.Name)); }
            Data.Priorities = priorities;
            foreach (ClashRule r in _ruleSet.Rules)
            {
                _categories |= r.SideA.Categories.Count > 0 || r.SideB.Categories.Count > 0;
                _sets |= r.SideA.Set != null || r.SideB.Set != null;
                _levels |= r.Level != null;
                _overlap |= r.MinOverlapMm.HasValue;
            }
            if (_categories || _levels) { _resolver = new ElementResolver<T>(model, new ItemLocator<T>(model, new PathCache())); }
            if (_overlap) { _mm = LengthUnits.RequireMillimetres(store.Units); }
            _rules = new PanelRules<T>[1];
        }

        public int TestCount { get { return _tests.Count; } }
        public int TestsDone { get { return Data.Tests.Count; } }
        public bool Finished { get { return Data.Tests.Count >= _tests.Count; } }

        /// <summary>Reads results while <paramref name="keepGoing"/> says so, at least one step.</summary>
        public void Read(Func<bool> keepGoing)
        {
            while (!Finished)
            {
                if (_results == null && !StartTest()) { if (!keepGoing()) { return; } continue; }
                try
                {
                    if (_results.MoveNext()) { Add(_results.Current); }
                    else { EndTest(null); }
                }
                catch (Exception ex) { EndTest(ex.Message); }
                if (!keepGoing()) { return; }
            }
        }

        /// <summary>False when the test could not even be opened (it is recorded so).</summary>
        private bool StartTest()
        {
            ClashTestEntry entry = _tests[_next++];
            _test = new OverviewTest { Id = entry.Id, Name = entry.Name, Status = entry.Status };
            ClashTestOverride set = _ruleSet.Override(entry.Name);
            if (set != null && set.Priority != null) { _test.SetPriority = IndexOfPriority(set.Priority); }
            _current = _rules == null ? null : new PanelRules<T>(_ruleSet, entry.Name, _setContents, _model);
            try
            {
                _results = _store.Results(entry).GetEnumerator();
                return true;
            }
            catch (Exception ex)
            {
                EndTest(ex.Message);
                return false;
            }
        }

        private void EndTest(string error)
        {
            _test.Error = error;
            Data.Tests.Add(_test);
            if (_results != null) { _results.Dispose(); }
            _results = null;
        }

        private void Add(ClashResultEntry entry)
        {
            var quick = _store as IClashSides<T>;
            ClashDetails<T> d = quick != null ? quick.Sides(entry) : _store.Details(entry);
            int a = d.Item1 == null ? -1 : _lookup.ModelOf(d.Item1);
            int b = d.Item2 == null ? -1 : _lookup.ModelOf(d.Item2);
            _test.Add(a, b, Priority(d), ClashSplit.IsOpen(entry.Status));
            ClashesRead++;
        }

        private int Priority(ClashDetails<T> d)
        {
            if (_current == null || Data.Problem != null) { return -1; }
            try
            {
                RuleHit hit = _current.Hit(new PanelClash<T>
                {
                    DepthMm = _overlap && d.Distance.HasValue ? Math.Max(0, -d.Distance.Value * _mm) : (double?)null,
                    First = Side(d.Item1),
                    Second = Side(d.Item2),
                    FirstItem = d.Item1,
                    SecondItem = d.Item2
                });
                return hit == null || hit.Priority == null ? -1 : hit.Priority.Order;
            }
            catch (Exception ex)
            {
                // Most likely a search set of a rule could not be run: counts stay right, priorities are not shown.
                Data.Problem = "The rules could not be applied: " + ex.Message;
                Data.Priorities = new List<ClashPriority>();
                return -1;
            }
        }

        private PanelSide<T> Side(T item)
        {
            if (item == null || !(_categories || _levels || _sets)) { return null; }
            PanelSide<T> side;
            if (_sides.TryGetValue(item, out side)) { return side; }
            ElementInfo<T> element = _resolver == null ? new ElementInfo<T> { Item = item } : _resolver.Resolve(item);
            _sides[item] = side = new PanelSide<T> { Element = element, Level = _levels ? ClashGrouping.Level(_model, element.Item) : null };
            return side;
        }

        private int IndexOfPriority(string name)
        {
            for (int i = 0; i < Data.Priorities.Count; i++)
            {
                if (string.Equals(Data.Priorities[i].Name, name, StringComparison.OrdinalIgnoreCase)) { return i; }
            }
            return -1;
        }
    }
}
