using System;
using System.Collections.Generic;
using System.Diagnostics;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The model tree as the read logic sees it. The plugin implements it on ModelItem; tests fake it.</summary>
    public interface IModelTree<T> where T : class
    {
        /// <summary>The root item of each loaded model, in model order.</summary>
        IEnumerable<T> Roots { get; }
        IEnumerable<T> Children(T item);
        /// <summary>Null for a model root.</summary>
        T Parent(T item);
        /// <summary>Guid.Empty when the item has none.</summary>
        Guid InstanceGuid(T item);
        bool Same(T a, T b);
    }

    /// <summary>
    /// Stops a walk over a large model before the request times out (the Navisworks main thread cannot be
    /// interrupted). Once exhausted it stays exhausted.
    /// </summary>
    public sealed class ScanBudget
    {
        public const int DefaultMaxItems = 500000;
        public const int DefaultMaxMilliseconds = 20000;

        private readonly int _maxItems;
        private readonly long _maxMs;
        private readonly Func<long> _elapsedMs;

        public ScanBudget(int maxItems, long maxMilliseconds, Func<long> elapsedMs)
        {
            _maxItems = maxItems;
            _maxMs = maxMilliseconds;
            _elapsedMs = elapsedMs;
        }

        public static ScanBudget Default()
        {
            Stopwatch watch = Stopwatch.StartNew();
            return new ScanBudget(DefaultMaxItems, DefaultMaxMilliseconds, () => watch.ElapsedMilliseconds);
        }

        public int Used { get; private set; }
        public bool Exhausted { get; private set; }

        /// <summary>Counts one item. False when it must not be looked at.</summary>
        public bool Take()
        {
            if (Exhausted || Used >= _maxItems || _elapsedMs() > _maxMs)
            {
                Exhausted = true;
                return false;
            }
            Used++;
            return true;
        }
    }

    /// <summary>
    /// Remembers where items with a GUID were last seen, so that resolving an id the AI just received does not walk
    /// the whole model. Every hit is checked against the tree, so a stale entry (model reloaded) only costs a walk.
    /// </summary>
    public sealed class PathCache
    {
        private readonly Dictionary<Guid, int[]> _paths = new Dictionary<Guid, int[]>();
        private readonly int _capacity;

        public PathCache() : this(100000) { }
        public PathCache(int capacity) { _capacity = capacity; }

        public void Remember(Guid guid, int[] path)
        {
            if (guid == Guid.Empty) { return; }
            if (_paths.Count >= _capacity && !_paths.ContainsKey(guid)) { _paths.Clear(); }
            _paths[guid] = path;
        }

        public bool TryGet(Guid guid, out int[] path) { return _paths.TryGetValue(guid, out path); }
    }

    /// <summary>One item found by a walk, with its position.</summary>
    public struct Located<T> where T : class
    {
        public T Item;
        public int[] Path;
        /// <summary>1 = first level below the walk's start.</summary>
        public int Depth;
    }

    /// <summary>Ids, paths and bounded walks over an <see cref="IModelTree{T}"/>.</summary>
    public sealed class ItemLocator<T> where T : class
    {
        private readonly IModelTree<T> _tree;
        private readonly PathCache _cache;

        public ItemLocator(IModelTree<T> tree, PathCache cache)
        {
            _tree = tree;
            _cache = cache;
        }

        /// <summary>
        /// Pre-order walk below <paramref name="start"/> (null = the whole document, whose first level is the model
        /// roots), down to <paramref name="maxDepth"/> levels. Lazy and iterative; ends early when the budget does.
        /// </summary>
        public IEnumerable<Located<T>> Walk(T start, int[] startPath, int maxDepth, ScanBudget budget)
        {
            var stack = new Stack<IEnumerator<T>>();
            var path = new List<int>(startPath ?? new int[0]);
            var indexes = new Stack<int>();
            stack.Push((start == null ? _tree.Roots : _tree.Children(start)).GetEnumerator());
            indexes.Push(-1);
            try
            {
                while (stack.Count > 0)
                {
                    IEnumerator<T> level = stack.Peek();
                    if (!level.MoveNext())
                    {
                        stack.Pop().Dispose();
                        indexes.Pop();
                        if (stack.Count > 0) { path.RemoveAt(path.Count - 1); }
                        continue;
                    }
                    if (!budget.Take()) { yield break; }
                    int index = indexes.Pop() + 1;
                    indexes.Push(index);
                    path.Add(index);
                    T item = level.Current;
                    int depth = stack.Count;
                    yield return new Located<T> { Item = item, Path = path.ToArray(), Depth = depth };
                    if (depth < maxDepth)
                    {
                        stack.Push(_tree.Children(item).GetEnumerator());
                        indexes.Push(-1);
                    }
                    else
                    {
                        path.RemoveAt(path.Count - 1);
                    }
                }
            }
            finally
            {
                while (stack.Count > 0) { stack.Pop().Dispose(); }
            }
        }

        /// <summary>The item at a path, or null.</summary>
        public T ByPath(int[] path)
        {
            T item = null;
            for (int i = 0; i < path.Length; i++)
            {
                T next = null;
                int n = 0;
                foreach (T child in i == 0 ? _tree.Roots : _tree.Children(item))
                {
                    if (n++ == path[i]) { next = child; break; }
                }
                if (next == null) { return null; }
                item = next;
            }
            return item;
        }

        /// <summary>Path of an item, found by walking up its parents. Null when it is not in the loaded models.</summary>
        public int[] PathOf(T item)
        {
            var reversed = new List<int>();
            T current = item;
            while (current != null && reversed.Count < ItemId.MaxPathLength)
            {
                T parent = _tree.Parent(current);
                int index = IndexOf(parent == null ? _tree.Roots : _tree.Children(parent), current);
                if (index < 0) { return null; }
                reversed.Add(index);
                current = parent;
            }
            if (current != null) { return null; }
            reversed.Reverse();
            return reversed.ToArray();
        }

        /// <summary>
        /// The public id of an item. <paramref name="path"/> may be null when unknown; it is then only computed for
        /// items without a GUID. An item whose position cannot be found gets a null id.
        /// </summary>
        public string IdOf(T item, int[] path)
        {
            Guid guid = _tree.InstanceGuid(item);
            if (guid != Guid.Empty)
            {
                if (path != null) { _cache.Remember(guid, path); }
                return ItemId.FromGuid(guid);
            }
            path = path ?? PathOf(item);
            return path == null ? null : ItemId.FromPath(path);
        }

        /// <summary>
        /// Finds the items of the given ids, in the same order; all GUIDs not in the cache are looked for in ONE walk.
        /// Fails as a whole when any id is not found.
        /// </summary>
        public IList<Located<T>> Resolve(IList<string> ids, ScanBudget budget)
        {
            var parsed = new ItemId[ids.Count];
            var found = new Located<T>[ids.Count];
            var wanted = new Dictionary<Guid, List<int>>();
            for (int i = 0; i < ids.Count; i++)
            {
                parsed[i] = ItemId.Parse(ids[i]);
                if (parsed[i].IsPath)
                {
                    found[i] = new Located<T> { Item = ByPath(parsed[i].Path), Path = parsed[i].Path };
                    continue;
                }
                int[] cached;
                if (_cache.TryGet(parsed[i].Guid, out cached))
                {
                    T item = ByPath(cached);
                    if (item != null && _tree.InstanceGuid(item) == parsed[i].Guid)
                    {
                        found[i] = new Located<T> { Item = item, Path = cached };
                        continue;
                    }
                }
                List<int> slots;
                if (!wanted.TryGetValue(parsed[i].Guid, out slots)) { wanted[parsed[i].Guid] = slots = new List<int>(); }
                slots.Add(i);
            }

            if (wanted.Count > 0)
            {
                foreach (Located<T> node in Walk(null, null, int.MaxValue, budget))
                {
                    Guid guid = _tree.InstanceGuid(node.Item);
                    List<int> slots;
                    if (guid == Guid.Empty || !wanted.TryGetValue(guid, out slots)) { continue; }
                    foreach (int i in slots) { found[i] = node; }
                    _cache.Remember(guid, node.Path);
                    wanted.Remove(guid);
                    if (wanted.Count == 0) { break; }
                }
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (found[i].Item != null) { continue; }
                if (!parsed[i].IsPath && budget.Exhausted)
                {
                    throw new RpcException(ErrorCodes.ToolFailed, "Stopped searching for item '" + ids[i] + "' after " + budget.Used
                        + " items (model too large). Use the item's pathId, or find it again with search_items.");
                }
                throw new RpcException(ErrorCodes.InvalidParams, "No item with id '" + ids[i] + "' in the open document. "
                    + "Path ids change when models are appended, removed or refreshed; list the items again.");
            }
            return found;
        }

        private int IndexOf(IEnumerable<T> items, T wanted)
        {
            int i = 0;
            foreach (T item in items)
            {
                if (_tree.Same(item, wanted)) { return i; }
                i++;
            }
            return -1;
        }
    }
}
