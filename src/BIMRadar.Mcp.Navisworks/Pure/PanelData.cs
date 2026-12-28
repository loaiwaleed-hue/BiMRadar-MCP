using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One side of one clash as the Clashes panel needs it. Null members mean the file does not say.</summary>
    public sealed class PanelSide<T> where T : class
    {
        public ElementInfo<T> Element;
        public string SystemName;
        public string Level;
    }

    /// <summary>
    /// One clash result as plain data. No host result object is kept: those go stale when a test is run or edited.
    /// </summary>
    public sealed class PanelClash<T> where T : class
    {
        public string Id;
        /// <summary>The clash's own name, e.g. Clash12.</summary>
        public string Name;
        public string Status;
        /// <summary>Overlap depth in mm, 0 when the items do not overlap; null when unknown.</summary>
        public double? DepthMm;
        /// <summary>The signed distance Navisworks gives, in mm; null when unknown.</summary>
        public double? DistanceMm;
        public string AssignedTo;
        /// <summary>When Navisworks first found it; null when unknown.</summary>
        public DateTime? Created;
        /// <summary>x, y, z of the clash in mm; null when unknown.</summary>
        public double[] PointMm;
        public PanelSide<T> First;
        public PanelSide<T> Second;
        /// <summary>The clashing items themselves (pieces of the elements above), for search set rules.</summary>
        public T FirstItem;
        public T SecondItem;

        public bool Open
        {
            get
            {
                return !string.Equals(Status, "Resolved", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Status, "Approved", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>
    /// Reads the results of one test in small pieces, so that the caller can give Navisworks the main thread back
    /// between them. Main thread only.
    /// </summary>
    public sealed class PanelReader<T> where T : class
    {
        private static readonly string[][] SystemRules =
        {
            new[] { "Element", "System Name" }, new[] { "Element Properties", "System Name" }
        };

        private readonly IClashStore<T> _store;
        private readonly INavisModel<T> _model;
        private readonly ElementResolver<T> _resolver;
        private readonly double _mm;
        private readonly List<ClashResultEntry> _entries;
        private readonly Dictionary<ElementInfo<T>, PanelSide<T>> _sides = new Dictionary<ElementInfo<T>, PanelSide<T>>();
        private int _next;

        public readonly List<PanelClash<T>> Clashes = new List<PanelClash<T>>();

        public PanelReader(IClashStore<T> store, INavisModel<T> model, ClashTestEntry test)
            : this(store, model, store.Results(test), new PathCache()) { }

        /// <summary>For some of a test's results, as the report picks them.</summary>
        public PanelReader(IClashStore<T> store, INavisModel<T> model, IEnumerable<ClashResultEntry> entries, PathCache cache)
        {
            _store = store;
            _model = model;
            _resolver = new ElementResolver<T>(model, new ItemLocator<T>(model, cache));
            _mm = LengthUnits.RequireMillimetres(store.Units);
            _entries = new List<ClashResultEntry>(entries);
        }

        public int Total { get { return _entries.Count; } }
        public int Done { get { return _next; } }
        public bool Finished { get { return _next >= _entries.Count; } }

        /// <summary>Reads results while <paramref name="keepGoing"/> says so, at least one.</summary>
        public void Read(Func<bool> keepGoing)
        {
            while (!Finished)
            {
                ClashResultEntry entry = _entries[_next++];
                ClashDetails<T> d = _store.Details(entry);
                Clashes.Add(new PanelClash<T>
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    Status = entry.Status,
                    DepthMm = d.Distance.HasValue ? Math.Max(0, -d.Distance.Value * _mm) : (double?)null,
                    DistanceMm = d.Distance.HasValue ? d.Distance.Value * _mm : (double?)null,
                    AssignedTo = d.AssignedTo,
                    Created = d.Created,
                    PointMm = d.Center == null ? null : new[] { d.Center[0] * _mm, d.Center[1] * _mm, d.Center[2] * _mm },
                    First = Side(d.Item1),
                    Second = Side(d.Item2),
                    FirstItem = d.Item1,
                    SecondItem = d.Item2
                });
                if (!keepGoing()) { return; }
            }
        }

        private PanelSide<T> Side(T item)
        {
            if (item == null) { return null; }
            ElementInfo<T> element = _resolver.Resolve(item);
            PanelSide<T> side;
            if (!_sides.TryGetValue(element, out side))
            {
                _sides[element] = side = new PanelSide<T>
                {
                    Element = element,
                    SystemName = ClashGrouping.FromItem(_model, element.Item, SystemRules),
                    Level = ClashGrouping.Level(_model, element.Item)
                };
            }
            return side;
        }
    }
}
