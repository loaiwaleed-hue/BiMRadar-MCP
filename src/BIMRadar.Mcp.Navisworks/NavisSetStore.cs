using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// The only code that touches the Sets API (assumptions: docs/verification/N2.md). Edits go through
    /// DocumentSelectionSets; items are looked up again by position after an edit. Main thread only.
    /// </summary>
    internal sealed class NavisSetStore : ISetStore<ModelItem>, ISetContents<ModelItem>, ISetSearches
    {
        private readonly Document _doc;

        internal NavisSetStore(Document doc) { _doc = doc; }

        public IList<SetNode> Tree() { return Read(_doc.SelectionSets.RootItem, new List<string>(), new int[0]); }

        private static List<SetNode> Read(GroupItem parent, List<string> folder, int[] path)
        {
            var list = new List<SetNode>();
            int index = 0;
            foreach (object o in (IEnumerable)parent.Children)
            {
                var where = new int[path.Length + 1];
                path.CopyTo(where, 0);
                where[path.Length] = index++;
                var item = (SavedItem)o;
                var node = new SetNode { Name = item.DisplayName, Folder = folder, IndexPath = where };
                var group = o as FolderItem;
                var set = o as SelectionSet;
                if (group != null)
                {
                    node.Kind = SetKind.Folder;
                    node.Children = Read(group, new List<string>(folder) { node.Name }, where);
                }
                else if (set == null) { continue; }
                else if (set.HasSearch) { node.Kind = SetKind.Search; }
                else
                {
                    node.Kind = SetKind.Selection;
                    node.ExplicitCount = ExplicitCount(set);
                }
                list.Add(node);
            }
            return list;
        }

        private static int? ExplicitCount(SelectionSet set)
        {
            try { return ReadExplicitCount(set); }
            catch (MissingMemberException ex)
            {
                Logger.Error("nw", "Selection set member not available: " + ex.Message);
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadExplicitCount(SelectionSet set) { return set.ExplicitModelItems.Count; }

        /// <summary>The Navisworks object of a node listed since the last edit.</summary>
        internal SavedItem Item(SetNode node)
        {
            SavedItem item = _doc.SelectionSets.RootItem;
            foreach (int i in node.IndexPath) { item = ((GroupItem)item).Children[i]; }
            if (!string.Equals(item.DisplayName, node.Name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The sets changed while they were being edited ('" + node.Path + "' moved).");
            }
            return item;
        }

        public int CountMatches(SearchSpec spec) { return Build(spec).FindAll(_doc, false).Count; }

        /// <summary>The items the search finds now.</summary>
        internal IEnumerable<ModelItem> Find(SearchSpec spec)
        {
            foreach (ModelItem item in Build(spec).FindAll(_doc, false)) { yield return item; }
        }

        public int CountSet(SetNode set)
        {
            var item = (SelectionSet)Item(set);
            return item.HasSearch ? item.Search.FindAll(_doc, false).Count : item.ExplicitModelItems.Count;
        }

        public IEnumerable<ModelItem> ItemsOf(SetNode set)
        {
            var item = (SelectionSet)Item(set);
            return item.HasSearch ? item.Search.FindAll(_doc, false) : item.ExplicitModelItems;
        }

        /// <summary>
        /// The conditions of a stored search set (docs/verification/M4.md). Read by name: none of it has run live, and
        /// anything unexpected gives null, which counts as changed.
        /// </summary>
        public SearchSpec SearchOf(SetNode node)
        {
            try
            {
                var set = Item(node) as SelectionSet;
                if (set == null || !set.HasSearch) { return null; }
                Search search = set.Search;
                // The API has no "everything is selected": it is a selection that is neither empty nor made of items or sets.
                object where = Read(search, "Selection");
                if (Read(search, "Locations").ToString() != "DescendantsAndSelf" || !false.Equals(Read(where, "IsClear"))
                    || !false.Equals(Read(where, "HasExplicitSelection")) || !false.Equals(Read(where, "HasSelectionSources"))) { return null; }
                var spec = new SearchSpec();
                List<ConditionSpec> group = null;
                foreach (object condition in (IEnumerable)Read(search, "SearchConditions"))
                {
                    string[] options = Read(condition, "Options").ToString().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    // Anything but the start of a group (a negation, ignored case or names) is not what BIMRadar writes.
                    foreach (string option in options)
                    {
                        if (option != "None" && option != "StartGroup") { return null; }
                    }
                    if (group == null || Array.IndexOf(options, "StartGroup") >= 0) { spec.Groups.Add(group = new List<ConditionSpec>()); }
                    string comparison = Read(condition, "Comparison").ToString();
                    ConditionOp op;
                    if (comparison == "Equal") { op = ConditionOp.EqualTo; }
                    else if (comparison == "DisplayStringContains") { op = ConditionOp.Contains; }
                    else { return null; }
                    var value = Read(condition, "Value") as VariantData;
                    // BIMRadar's matrix searches compare text only.
                    if (value == null || !value.IsDisplayString) { return null; }
                    group.Add(new ConditionSpec
                    {
                        Category = (string)Read(Read(condition, "CategoryCombinedName"), "DisplayName"),
                        Property = (string)Read(Read(condition, "PropertyCombinedName"), "DisplayName"),
                        Op = op,
                        Value = value.ToDisplayString()
                    });
                }
                return spec.Groups.Count == 0 ? null : spec;
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "The search of the set '" + node.Path + "' cannot be read: " + ex.Message);
                return null;
            }
        }

        private static object Read(object target, string name)
        {
            object value;
            string problem;
            if (!LooseMember.TryRead(target, name, out value, out problem) || value == null) { throw new InvalidOperationException(problem ?? name + " is empty"); }
            return value;
        }

        public void SaveSearchSet(IList<string> folder, string name, SearchSpec spec)
        {
            var set = new SelectionSet(Build(spec));
            set.DisplayName = name;
            Put(folder, set);
        }

        public void SaveSelectionSet(IList<string> folder, string name, IList<ModelItem> items)
        {
            var collection = new ModelItemCollection();
            foreach (ModelItem item in items) { collection.Add(item); }
            var set = new SelectionSet(collection);
            set.DisplayName = name;
            Put(folder, set);
        }

        public void Delete(SetNode node)
        {
            SavedItem item = Item(node);
            GroupItem parent = _doc.SelectionSets.RootItem;
            for (int i = 0; i < node.IndexPath.Length - 1; i++) { parent = (GroupItem)parent.Children[node.IndexPath[i]]; }
            if (!_doc.SelectionSets.Remove(parent, item)) { throw new InvalidOperationException("Navisworks did not remove '" + node.Path + "'."); }
        }

        private static Search Build(SearchSpec spec)
        {
            var search = new Search();
            search.Selection.SelectAll();
            search.Locations = (SearchLocations)Enum.Parse(typeof(SearchLocations), "DescendantsAndSelf");
            foreach (List<ConditionSpec> group in spec.Groups)
            {
                var conditions = new List<SearchCondition>();
                foreach (ConditionSpec c in group) { conditions.AddRange(Conditions(c)); }
                if (spec.Groups.Count == 1)
                {
                    foreach (SearchCondition condition in conditions) { search.SearchConditions.Add(condition); }
                }
                else
                {
                    search.SearchConditions.AddGroup(conditions);
                }
            }
            return search;
        }

        private static IEnumerable<SearchCondition> Conditions(ConditionSpec c)
        {
            SearchCondition has = SearchCondition.HasPropertyByDisplayName(c.Category, c.Property);
            switch (c.Op)
            {
                case ConditionOp.Exists:
                    return new[] { has };
                case ConditionOp.Contains:
                    return new[] { has.DisplayStringContains((string)c.Value) };
                case ConditionOp.EqualTo:
                    return new[] { has.EqualValue(Value(c.Value)) };
                default:
                    // "Has the property and it differs": a negation alone would also match items without the property.
                    return new[] { has, SearchCondition.HasPropertyByDisplayName(c.Category, c.Property).EqualValue(Value(c.Value)).Negate() };
            }
        }

        private static VariantData Value(object value)
        {
            if (value is bool) { return VariantData.FromBoolean((bool)value); }
            if (value is long && (long)value >= int.MinValue && (long)value <= int.MaxValue) { return VariantData.FromInt32((int)(long)value); }
            if (value is long) { return VariantData.FromDouble((long)value); }
            if (value is double) { return VariantData.FromDouble((double)value); }
            return VariantData.FromDisplayString((string)value);
        }

        /// <summary>Replaces the set of this name in the folder, or appends it; missing folders are created.</summary>
        private void Put(IList<string> folder, SavedItem item)
        {
            var at = new List<int>();
            foreach (string part in folder)
            {
                int index = IndexOf(Group(at), part, true);
                if (index < 0)
                {
                    var created = new FolderItem();
                    created.DisplayName = part;
                    GroupItem parent = Group(at);
                    _doc.SelectionSets.InsertCopy(parent, Count(parent), created);
                    index = IndexOf(Group(at), part, true);
                    if (index < 0) { throw new InvalidOperationException("The new folder '" + part + "' was not found."); }
                }
                at.Add(index);
            }
            GroupItem target = Group(at);
            int existing = IndexOf(target, item.DisplayName, false);
            if (existing < 0) { _doc.SelectionSets.InsertCopy(target, Count(target), item); }
            else { _doc.SelectionSets.ReplaceWithCopy(target, existing, item); }
        }

        private GroupItem Group(List<int> path)
        {
            GroupItem group = _doc.SelectionSets.RootItem;
            foreach (int i in path) { group = (GroupItem)group.Children[i]; }
            return group;
        }

        private static int Count(GroupItem parent)
        {
            int n = 0;
            foreach (object o in (IEnumerable)parent.Children) { n++; }
            return n;
        }

        private static int IndexOf(GroupItem parent, string name, bool folder)
        {
            int i = 0;
            foreach (object o in (IEnumerable)parent.Children)
            {
                if ((o is FolderItem) == folder && string.Equals(((SavedItem)o).DisplayName, name, StringComparison.OrdinalIgnoreCase)) { return i; }
                i++;
            }
            return -1;
        }
    }
}
