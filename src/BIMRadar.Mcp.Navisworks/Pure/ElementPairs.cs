using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The element a clashing item belongs to. Clash results often sit on pieces of an element (wall layers), so
    /// the element is the nearest item, from the clashing one upwards, that carries a Revit id.
    /// </summary>
    public sealed class ElementInfo<T> where T : class
    {
        /// <summary>Equal for all pieces of one element.</summary>
        public string Key;
        public T Item;
        public string Name;
        /// <summary>Null when the file does not say.</summary>
        public string Category;
        public string SourceFile;
        public RevitIdentity Revit;
    }

    /// <summary>Finds the element of a clashing item, once per item. Used by group_by_element and the Clashes panel.</summary>
    public sealed class ElementResolver<T> where T : class
    {
        private static readonly string[][] CategoryRules =
        {
            new[] { "Element", "Category" }, new[] { "Element Properties", "Category" }
        };

        private static readonly string[][] SourceRules = { new[] { "Item", "Source File" } };

        private readonly INavisModel<T> _model;
        private readonly ItemLocator<T> _locator;
        private readonly Dictionary<T, ElementInfo<T>> _known = new Dictionary<T, ElementInfo<T>>();
        private readonly Dictionary<string, ElementInfo<T>> _byKey = new Dictionary<string, ElementInfo<T>>(StringComparer.Ordinal);
        private IList<ModelEntry<T>> _models;

        public ElementResolver(INavisModel<T> model, ItemLocator<T> locator)
        {
            _model = model;
            _locator = locator;
        }

        public ElementInfo<T> Resolve(T item)
        {
            ElementInfo<T> known;
            if (_known.TryGetValue(item, out known)) { return known; }

            var identity = new RevitIdentity();
            T source = null;
            IList<PropertyRow> rows = null;
            T current = item;
            for (int level = 0; current != null && level < ItemId.MaxPathLength; level++)
            {
                IList<PropertyRow> here = _model.Properties(current);
                RevitIds.Find(here, identity);
                if (identity.ElementId.HasValue || identity.UniqueId != null)
                {
                    source = current;
                    rows = here;
                    break;
                }
                current = _model.Parent(current);
            }

            var info = new ElementInfo<T> { Item = source ?? item, Revit = source == null ? null : identity };
            rows = rows ?? _model.Properties(item);
            info.Name = _model.DisplayName(info.Item);
            if (string.IsNullOrEmpty(info.Name)) { info.Name = _model.ClassName(info.Item) ?? ""; }
            info.Category = Value(rows, CategoryRules);
            info.SourceFile = ClashGrouping.FromItem(_model, info.Item, SourceRules);
            int[] path = null;
            if (info.SourceFile == null)
            {
                path = _locator.PathOf(info.Item);
                info.SourceFile = ModelFile(path);
            }
            if (info.Revit != null)
            {
                // Element ids repeat between files, so the file (or else the model's position) is part of the key.
                path = info.SourceFile == null ? path ?? _locator.PathOf(info.Item) : path;
                string file = info.SourceFile != null ? info.SourceFile.ToUpperInvariant()
                    : "#" + (path == null ? "?" : path[0].ToString(CultureInfo.InvariantCulture));
                info.Key = "revit|" + (info.Revit.ElementId.HasValue
                    ? info.Revit.ElementId.Value.ToString(CultureInfo.InvariantCulture) : info.Revit.UniqueId) + "|" + file;
            }
            else
            {
                string id = _locator.IdOf(item, path);
                // An item that cannot be addressed stays on its own rather than being merged with others.
                info.Key = "item|" + (id ?? "?" + _known.Count.ToString(CultureInfo.InvariantCulture));
            }
            // Pieces of one element share one object (and whatever the caller remembers about it).
            ElementInfo<T> same;
            if (_byKey.TryGetValue(info.Key, out same)) { info = same; }
            else { _byKey[info.Key] = info; }
            _known[item] = info;
            return info;
        }

        private string ModelFile(int[] path)
        {
            if (path == null) { return null; }
            _models = _models ?? _model.Models;
            if (path[0] >= _models.Count) { return null; }
            ModelEntry<T> m = _models[path[0]];
            string name = DocumentSummary.FileNameOf(string.IsNullOrEmpty(m.SourceFileName) ? m.FileName : m.SourceFileName);
            return string.IsNullOrEmpty(name) ? null : name;
        }

        private static string Value(IList<PropertyRow> rows, string[][] rules)
        {
            foreach (string[] rule in rules)
            {
                foreach (PropertyRow row in rows)
                {
                    if (string.Equals(row.Category.Trim(), rule[0], StringComparison.OrdinalIgnoreCase)
                        && string.Equals(row.Name.Trim(), rule[1], StringComparison.OrdinalIgnoreCase)
                        && row.Value.Trim().Length > 0)
                    {
                        return row.Value.Trim();
                    }
                }
            }
            return null;
        }
    }

    /// <summary>group_by_element: clash results collapsed to unique element pairs.</summary>
    public sealed class ElementPairs<T> where T : class
    {
        public const int MaxResultIds = 50;

        private sealed class Pair
        {
            internal ElementInfo<T> First, Second;
            internal readonly List<object> Ids = new List<object>();
            internal readonly List<ClashResultEntry> Results = new List<ClashResultEntry>();
            internal double? Distance;
            internal int Order;
        }

        private readonly List<Pair> _pairs = new List<Pair>();

        /// <summary>Raw results looked at; fewer than given when the time ran out.</summary>
        public int Examined { get; private set; }
        public bool Complete { get; private set; }
        public int Count { get { return _pairs.Count; } }

        private readonly INavisModel<T> _model;
        private readonly ItemLocator<T> _locator;

        private ElementPairs(INavisModel<T> model, ItemLocator<T> locator)
        {
            _model = model;
            _locator = locator;
        }

        /// <summary>Deepest (or closest) pair first.</summary>
        public static ElementPairs<T> Build(IClashStore<T> store, INavisModel<T> model, ItemLocator<T> locator,
            IList<ClashResultEntry> results, ScanBudget budget)
        {
            var built = new ElementPairs<T>(model, locator) { Complete = true };
            var resolver = new ElementResolver<T>(model, locator);
            var byKey = new Dictionary<string, Pair>(StringComparer.Ordinal);
            foreach (ClashResultEntry r in results)
            {
                if (!budget.Take()) { built.Complete = false; break; }
                built.Examined++;
                ClashDetails<T> d = store.Details(r);
                ElementInfo<T> a = d.Item1 == null ? null : resolver.Resolve(d.Item1);
                ElementInfo<T> b = d.Item2 == null ? null : resolver.Resolve(d.Item2);
                string ka = a == null ? "none|" + r.Id : a.Key, kb = b == null ? "none|" + r.Id : b.Key;
                // Either order is the same pair (a self-intersecting test reports both).
                string key = string.CompareOrdinal(ka, kb) <= 0 ? ka + "\n" + kb : kb + "\n" + ka;
                Pair pair;
                if (!byKey.TryGetValue(key, out pair))
                {
                    byKey[key] = pair = new Pair { First = a, Second = b, Order = byKey.Count };
                    built._pairs.Add(pair);
                }
                if (pair.Ids.Count < MaxResultIds) { pair.Ids.Add(r.Id); }
                pair.Results.Add(r);
                if (d.Distance.HasValue && (!pair.Distance.HasValue || d.Distance.Value < pair.Distance.Value)) { pair.Distance = d.Distance; }
            }
            built._pairs.Sort((x, y) =>
            {
                int c = (x.Distance ?? double.MaxValue).CompareTo(y.Distance ?? double.MaxValue);
                return c != 0 ? c : x.Order.CompareTo(y.Order);
            });
            return built;
        }

        public List<object> Rows(int offset, int count, double mm)
        {
            var rows = new List<object>();
            for (int i = offset; i < offset + count && i < _pairs.Count; i++)
            {
                Pair p = _pairs[i];
                var row = new Dictionary<string, object>();
                if (p.First != null) { row["item1"] = Describe(p.First); }
                if (p.Second != null) { row["item2"] = Describe(p.Second); }
                row["resultCount"] = p.Results.Count;
                row["resultIds"] = p.Ids;
                if (p.Results.Count > p.Ids.Count) { row["resultIdsTruncated"] = true; }
                if (p.Distance.HasValue) { row["distanceMm"] = LengthUnits.Round(p.Distance.Value * mm); }
                int total;
                Dictionary<string, object> counts = ClashStatus.Count(p.Results, out total);
                var present = new Dictionary<string, object>();
                foreach (var kv in counts) { if ((int)kv.Value > 0) { present[kv.Key] = kv.Value; } }
                row["statuses"] = present;
                string level = (p.First == null ? null : ClashGrouping.Level(_model, p.First.Item))
                    ?? (p.Second == null ? null : ClashGrouping.Level(_model, p.Second.Item));
                if (level != null) { row["level"] = level; }
                rows.Add(row);
            }
            return rows;
        }

        private Dictionary<string, object> Describe(ElementInfo<T> e)
        {
            var d = new Dictionary<string, object>
            {
                { "name", TextLimit.Cap(e.Name ?? "", 500) }, { "id", _locator.IdOf(e.Item, null) }
            };
            if (e.Category != null) { d["category"] = e.Category; }
            if (e.SourceFile != null) { d["sourceFile"] = e.SourceFile; }
            if (e.Revit != null && e.Revit.ElementId.HasValue) { d["elementId"] = e.Revit.ElementId.Value; }
            if (e.Revit != null && e.Revit.UniqueId != null) { d["uniqueId"] = e.Revit.UniqueId; }
            return d;
        }
    }
}
