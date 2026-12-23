using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One loaded (opened or appended) model.</summary>
    public sealed class ModelEntry<T> where T : class
    {
        public string FileName;
        public string SourceFileName;
        public T Root;
    }

    /// <summary>Everything the read tools need from the open document.</summary>
    public interface INavisModel<T> : IModelTree<T> where T : class
    {
        IList<ModelEntry<T>> Models { get; }
        string DisplayName(T item);
        string ClassName(T item);
        IList<PropertyRow> Properties(T item);
        /// <summary>
        /// Items that have the property, found by the host's own search. Null when that search is not usable;
        /// the caller then walks the tree.
        /// </summary>
        IEnumerable<T> FindHavingProperty(string category, string property);
        int SelectionCount { get; }
        IEnumerable<T> Selection { get; }
        /// <summary>Replaces the UI selection; an empty list clears it.</summary>
        void Select(IList<T> items);
    }

    /// <summary>The N1b read tools: arguments in, JSON-ready result out. All are bounded and paged.</summary>
    public static class ReadTools<T> where T : class
    {
        public const int MaxDepth = 10;
        public const int MaxSelect = 500;
        private const int ValueCap = 500;

        public static Dictionary<string, object> ListModels(INavisModel<T> model, PathCache cache, Dictionary<string, object> args)
        {
            var locator = new ItemLocator<T>(model, cache);
            IList<ModelEntry<T>> models = model.Models;
            PageWindow page = PageWindow.Create(args, models.Count, 100, 500);
            var items = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                ModelEntry<T> m = models[i];
                var d = new Dictionary<string, object>();
                d["index"] = i;
                d["fileName"] = DocumentSummary.FileNameOf(m.FileName);
                d["path"] = m.FileName ?? "";
                d["sourceFileName"] = DocumentSummary.FileNameOf(m.SourceFileName);
                d["sourcePath"] = m.SourceFileName ?? "";
                if (m.Root != null)
                {
                    var path = new[] { i };
                    d["rootItemId"] = locator.IdOf(m.Root, path);
                    d["rootPathId"] = ItemId.FromPath(path);
                    d["rootName"] = TextLimit.Cap(model.DisplayName(m.Root), ValueCap);
                }
                items.Add(d);
            }
            var result = new Dictionary<string, object> { { "models", items } };
            page.AddTo(result);
            return result;
        }

        public static Dictionary<string, object> SelectionTree(INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget)
        {
            var locator = new ItemLocator<T>(model, cache);
            int depth = ReadArgs.Whole(args, "depth", 1, 1, MaxDepth);
            PageWindow.Create(args, 0, 200, 1000); // report bad limit / offset before walking
            string from = ReadArgs.Text(args, "item_id", false);
            T start = null;
            int[] startPath = null;
            if (from != null)
            {
                Located<T> found = locator.Resolve(new[] { from }, budget)[0];
                start = found.Item;
                startPath = found.Path;
            }

            long offset = OffsetOf(args), limit = LimitOf(args, 200);
            var kept = new List<Located<T>>();
            int total = 0;
            foreach (Located<T> node in locator.Walk(start, startPath, depth, budget))
            {
                if (total >= offset && kept.Count < limit) { kept.Add(node); }
                total++;
            }

            PageWindow page = PageWindow.Create(args, total, 200, 1000);
            var items = new List<object>();
            foreach (Located<T> node in kept)
            {
                Dictionary<string, object> d = Describe(model, locator, node.Item, node.Path);
                d["depth"] = node.Depth;
                d["hasChildren"] = HasChildren(model, node.Item);
                items.Add(d);
            }
            var result = new Dictionary<string, object> { { "from", from ?? "" }, { "depth", depth }, { "items", items } };
            page.AddTo(result);
            AddCompleteness(result, budget);
            return result;
        }

        public static Dictionary<string, object> ItemProperties(INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget)
        {
            var locator = new ItemLocator<T>(model, cache);
            string id = ReadArgs.Text(args, "item_id", true);
            PageWindow.Create(args, 0, 200, 1000);
            Located<T> found = locator.Resolve(new[] { id }, budget)[0];
            IList<PropertyRow> all = model.Properties(found.Item);
            IList<PropertyRow> rows = InCategories(all, args);
            PageWindow page = PageWindow.Create(args, rows.Count, 200, 1000);

            var categories = new List<object>();
            List<object> current = null;
            string currentName = null;
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                PropertyRow row = rows[i];
                if (current == null || currentName != row.Category)
                {
                    currentName = row.Category;
                    current = new List<object>();
                    categories.Add(new Dictionary<string, object> { { "category", currentName }, { "properties", current } });
                }
                current.Add(new Dictionary<string, object> { { "name", row.Name }, { "value", TextLimit.Cap(row.Value, ValueCap) } });
            }

            Dictionary<string, object> result = Describe(model, locator, found.Item, found.Path);
            Dictionary<string, object> revit = RevitBlock(model, locator, found.Item, all);
            if (revit != null) { result["revit"] = revit; }
            result["categories"] = categories;
            page.AddTo(result);
            return result;
        }

        public static Dictionary<string, object> Search(INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget)
        {
            string category = ReadArgs.Text(args, "category", true);
            string property = ReadArgs.Text(args, "property", true);
            SearchOp op = PropertyCondition.ParseOp(ReadArgs.Text(args, "op", true));
            string value = ReadArgs.Scalar(args, "value");
            if (op != SearchOp.Exists && value == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'value' is required for op equals and contains.");
            }
            PageWindow.Create(args, 0, 100, 500);
            var condition = new PropertyCondition(category, property, op, value);
            var locator = new ItemLocator<T>(model, cache);
            long offset = OffsetOf(args), limit = LimitOf(args, 100);

            var kept = new List<KeyValuePair<T, int[]>>();
            int total = 0;
            string method = "search";
            IEnumerable<T> candidates = model.FindHavingProperty(category, property);
            if (candidates != null)
            {
                foreach (T item in candidates)
                {
                    if (!budget.Take()) { break; }
                    // "exists" needs no property reading: the host search already answered it.
                    if (op != SearchOp.Exists && !condition.Matches(model.Properties(item))) { continue; }
                    if (total >= offset && kept.Count < limit) { kept.Add(new KeyValuePair<T, int[]>(item, null)); }
                    total++;
                }
            }
            else
            {
                method = "scan";
                foreach (Located<T> node in locator.Walk(null, null, int.MaxValue, budget))
                {
                    if (!condition.Matches(model.Properties(node.Item))) { continue; }
                    if (total >= offset && kept.Count < limit) { kept.Add(new KeyValuePair<T, int[]>(node.Item, node.Path)); }
                    total++;
                }
            }

            PageWindow page = PageWindow.Create(args, total, 100, 500);
            var items = new List<object>();
            foreach (KeyValuePair<T, int[]> hit in kept) { items.Add(Describe(model, locator, hit.Key, hit.Value)); }
            var result = new Dictionary<string, object> { { "method", method }, { "items", items } };
            page.AddTo(result);
            AddCompleteness(result, budget);
            return result;
        }

        public static Dictionary<string, object> CurrentSelection(INavisModel<T> model, PathCache cache, Dictionary<string, object> args)
        {
            var locator = new ItemLocator<T>(model, cache);
            PageWindow page = PageWindow.Create(args, model.SelectionCount, 100, 500);
            var items = new List<object>();
            if (page.Returned > 0)
            {
                int i = 0;
                foreach (T item in model.Selection)
                {
                    if (i++ < page.Offset) { continue; }
                    items.Add(Describe(model, locator, item, null));
                    if (items.Count >= page.Returned) { break; }
                }
            }
            var result = new Dictionary<string, object> { { "items", items } };
            page.AddTo(result);
            return result;
        }

        public static Dictionary<string, object> SelectItems(INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget)
        {
            IList<string> ids = ReadArgs.Ids(args, "item_ids", MaxSelect);
            var locator = new ItemLocator<T>(model, cache);
            var items = new List<T>();
            if (ids.Count > 0)
            {
                // Resolve everything first: a bad id leaves the user's selection as it was.
                foreach (Located<T> found in locator.Resolve(ids, budget)) { items.Add(found.Item); }
            }
            model.Select(items);
            return new Dictionary<string, object> { { "requested", ids.Count }, { "selected", model.SelectionCount } };
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>The rows of the wanted categories ('categories', any case); all rows when it is not given.</summary>
        private static IList<PropertyRow> InCategories(IList<PropertyRow> rows, Dictionary<string, object> args)
        {
            object v;
            if (!args.TryGetValue("categories", out v) || v == null) { return rows; }
            IList<string> names = ReadArgs.Ids(args, "categories", 100);
            if (names.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "'categories' must not be empty; omit it for every category."); }
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names) { wanted.Add(name.Trim()); }
            var kept = new List<PropertyRow>();
            foreach (PropertyRow row in rows) { if (wanted.Contains(row.Category.Trim())) { kept.Add(row); } }
            return kept;
        }

        /// <summary>One item as the read tools describe it, plus its Revit ids (N1b rules). Used by the clash tools.</summary>
        public static Dictionary<string, object> DescribeWithRevit(INavisModel<T> model, ItemLocator<T> locator, T item)
        {
            Dictionary<string, object> d = Describe(model, locator, item, null);
            Dictionary<string, object> revit = RevitBlock(model, locator, item, model.Properties(item));
            if (revit != null) { d["revit"] = revit; }
            return d;
        }

        private static Dictionary<string, object> Describe(INavisModel<T> model, ItemLocator<T> locator, T item, int[] path)
        {
            // The position is found even for items with a GUID: it gives every result a pathId, and the next call can
            // resolve the GUID without walking the whole model.
            path = path ?? locator.PathOf(item);
            var d = new Dictionary<string, object>();
            d["id"] = locator.IdOf(item, path);
            if (path != null) { d["pathId"] = ItemId.FromPath(path); }
            d["name"] = TextLimit.Cap(model.DisplayName(item) ?? "", ValueCap);
            d["class"] = model.ClassName(item) ?? "";
            return d;
        }

        /// <summary>
        /// Revit ids usually sit on the element, while a picked or clashing item can be a piece of geometry below
        /// it, so missing ids are looked for on the ancestors too.
        /// </summary>
        private static Dictionary<string, object> RevitBlock(INavisModel<T> model, ItemLocator<T> locator, T item, IList<PropertyRow> rows)
        {
            var identity = new RevitIdentity();
            T current = item;
            T source = null;
            for (int level = 0; current != null && level < ItemId.MaxPathLength; level++)
            {
                RevitIds.Find(level == 0 ? rows : model.Properties(current), identity);
                if (identity.ElementId.HasValue || identity.UniqueId != null)
                {
                    // Stop at the first item that carries an id: ids higher up belong to another element.
                    source = current;
                    break;
                }
                current = model.Parent(current);
            }
            if (source == null) { return null; }
            var d = new Dictionary<string, object>();
            if (identity.ElementId.HasValue)
            {
                d["elementId"] = identity.ElementId.Value;
                d["elementIdFrom"] = identity.ElementIdSource;
            }
            if (identity.UniqueId != null)
            {
                d["uniqueId"] = identity.UniqueId;
                d["uniqueIdFrom"] = identity.UniqueIdSource;
            }
            if (!model.Same(source, item)) { d["foundOnAncestorId"] = locator.IdOf(source, null); }
            return d;
        }

        private static bool HasChildren(IModelTree<T> tree, T item)
        {
            using (IEnumerator<T> children = tree.Children(item).GetEnumerator()) { return children.MoveNext(); }
        }

        private static void AddCompleteness(Dictionary<string, object> result, ScanBudget budget)
        {
            result["complete"] = !budget.Exhausted;
            if (budget.Exhausted)
            {
                result["note"] = "Stopped early (" + budget.Used.ToString(CultureInfo.InvariantCulture)
                    + " items examined): 'total' counts only what was found so far. Narrow the request.";
            }
        }

        // Read only after PageWindow.Create has validated the values.
        private static long OffsetOf(Dictionary<string, object> args)
        {
            return PageWindow.Create(args, int.MaxValue, 1, 1000).Offset;
        }

        private static long LimitOf(Dictionary<string, object> args, int fallback)
        {
            return PageWindow.Create(args, int.MaxValue, fallback, 1000).Limit;
        }
    }
}
