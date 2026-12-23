using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    public enum SetKind { Folder, Search, Selection }

    /// <summary>One entry of the Sets window: a folder, a search set or a selection set.</summary>
    public sealed class SetNode
    {
        public string Name;
        public SetKind Kind;
        /// <summary>Names of the folders above this entry, top first.</summary>
        public List<string> Folder = new List<string>();
        /// <summary>Position: child index at every level, top first. Valid until the sets are edited.</summary>
        public int[] IndexPath;
        /// <summary>Only for a selection set, when it could be read.</summary>
        public int? ExplicitCount;
        public List<SetNode> Children = new List<SetNode>();

        public string Path
        {
            get
            {
                var parts = new List<string>(Folder) { Name };
                return string.Join("/", parts);
            }
        }

        public string KindName { get { return Kind == SetKind.Folder ? "folder" : Kind == SetKind.Search ? "search" : "selection"; } }
    }

    public enum ConditionOp { EqualTo, NotEqualTo, Contains, Exists }

    /// <summary>One search condition: property by category and property display names.</summary>
    public sealed class ConditionSpec
    {
        public string Category;
        public string Property;
        public ConditionOp Op;
        /// <summary>string, long, double or bool; null only for Exists. Contains always holds a string.</summary>
        public object Value;

        public string Text
        {
            get
            {
                string op = Op == ConditionOp.EqualTo ? "equals" : Op == ConditionOp.NotEqualTo ? "not_equals"
                    : Op == ConditionOp.Contains ? "contains" : "exists";
                string value = Op == ConditionOp.Exists ? "" : " '" + Convert.ToString(Value, CultureInfo.InvariantCulture) + "'";
                return Category + "/" + Property + " " + op + value;
            }
        }
    }

    /// <summary>Conditions inside a group are ANDed; the groups are ORed. Usually there is one group.</summary>
    public sealed class SearchSpec
    {
        public const int MaxConditions = 20;

        public List<List<ConditionSpec>> Groups = new List<List<ConditionSpec>>();

        public string Text
        {
            get
            {
                var groups = new List<string>();
                foreach (List<ConditionSpec> group in Groups)
                {
                    var parts = new List<string>();
                    foreach (ConditionSpec c in group) { parts.Add(c.Text); }
                    groups.Add(string.Join(" AND ", parts));
                }
                return groups.Count == 1 ? groups[0] : "(" + string.Join(") OR (", groups) + ")";
            }
        }

        /// <summary>A list of condition objects (one AND group), or a list of such lists (OR of groups).</summary>
        public static SearchSpec Parse(object value, string name)
        {
            var list = value as List<object>;
            if (list == null || list.Count == 0) { throw Bad("'" + name + "' must be a non-empty array of conditions."); }
            var spec = new SearchSpec();
            if (list[0] is List<object>)
            {
                foreach (object group in list)
                {
                    var inner = group as List<object>;
                    if (inner == null || inner.Count == 0) { throw Bad("'" + name + "': every OR group must be a non-empty array of conditions."); }
                    spec.Groups.Add(ParseGroup(inner, name));
                }
            }
            else
            {
                spec.Groups.Add(ParseGroup(list, name));
            }
            int total = 0;
            foreach (List<ConditionSpec> group in spec.Groups) { total += group.Count; }
            if (total > MaxConditions) { throw Bad("'" + name + "' takes at most " + MaxConditions + " conditions (got " + total + ")."); }
            return spec;
        }

        private static List<ConditionSpec> ParseGroup(List<object> items, string name)
        {
            var group = new List<ConditionSpec>();
            foreach (object item in items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) { throw Bad("'" + name + "': each condition is an object {category, property, op, value}."); }
                foreach (string key in d.Keys)
                {
                    if (key != "category" && key != "property" && key != "op" && key != "value")
                    {
                        throw Bad("'" + name + "': unknown condition key '" + key + "'.");
                    }
                }
                var c = new ConditionSpec
                {
                    Category = ReadArgs.Text(d, "category", true),
                    Property = ReadArgs.Text(d, "property", true)
                };
                string op = (ReadArgs.Text(d, "op", true) ?? "").Trim().ToLowerInvariant();
                object v;
                d.TryGetValue("value", out v);
                switch (op)
                {
                    case "equals": c.Op = ConditionOp.EqualTo; break;
                    case "not_equals": c.Op = ConditionOp.NotEqualTo; break;
                    case "contains": c.Op = ConditionOp.Contains; break;
                    case "exists": c.Op = ConditionOp.Exists; break;
                    default: throw Bad("'" + name + "': unknown op '" + op + "'. Use equals, contains, exists or not_equals.");
                }
                if (c.Op == ConditionOp.Contains)
                {
                    c.Value = ReadArgs.Scalar(d, "value");
                    if (c.Value == null || ((string)c.Value).Length == 0) { throw Bad("'" + name + "': op contains needs a 'value'."); }
                }
                else if (c.Op != ConditionOp.Exists)
                {
                    if (!(v is string || v is bool || v is long || v is double))
                    {
                        throw Bad("'" + name + "': op " + op + " needs a 'value' (string, number or boolean).");
                    }
                    c.Value = v;
                }
                group.Add(c);
            }
            return group;
        }

        private static RpcException Bad(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }
    }

    /// <summary>The Sets window as the tools see it. The plugin implements it on DocumentSelectionSets; tests fake it.</summary>
    public interface ISetStore<T> where T : class
    {
        /// <summary>The top-level entries, folders with their children.</summary>
        IList<SetNode> Tree();
        /// <summary>Items the search finds now.</summary>
        int CountMatches(SearchSpec spec);
        /// <summary>Items in an existing set (a search set is run).</summary>
        int CountSet(SetNode set);
        /// <summary>Creates the set, or replaces the set of this name in this folder in place. Missing folders are created.</summary>
        void SaveSearchSet(IList<string> folder, string name, SearchSpec spec);
        void SaveSelectionSet(IList<string> folder, string name, IList<T> items);
        void Delete(SetNode node);
    }

    /// <summary>Names, folder paths and lookups in the set tree.</summary>
    public static class SetPaths
    {
        public const int MaxName = 200;
        public const int MaxDepth = 10;

        public static string Name(string text, string argument)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0 || s.Length > MaxName) { throw Bad("'" + argument + "' must have 1 to " + MaxName + " characters."); }
            foreach (char c in s)
            {
                if (c == '/' || char.IsControl(c)) { throw Bad("'" + argument + "' must not contain '/' or control characters."); }
            }
            return s;
        }

        /// <summary>"A/B" to its names; null or "" is the top level.</summary>
        public static List<string> Folder(string text)
        {
            var list = new List<string>();
            string s = (text ?? "").Trim().Trim('/');
            if (s.Length == 0) { return list; }
            foreach (string part in s.Split('/')) { list.Add(Name(part, "folder")); }
            if (list.Count > MaxDepth) { throw Bad("'folder' is at most " + MaxDepth + " levels deep."); }
            return list;
        }

        public static IEnumerable<SetNode> Flatten(IList<SetNode> nodes)
        {
            foreach (SetNode n in nodes)
            {
                yield return n;
                foreach (SetNode child in Flatten(n.Children)) { yield return child; }
            }
        }

        /// <summary>The child of this folder path with this name, or null. Folder and set names are compared ignoring case.</summary>
        public static SetNode Child(IList<SetNode> root, IList<string> folder, string name)
        {
            IList<SetNode> level = root;
            foreach (string part in folder)
            {
                SetNode next = null;
                foreach (SetNode n in level)
                {
                    if (n.Kind == SetKind.Folder && Same(n.Name, part)) { next = n; break; }
                }
                if (next == null) { return null; }
                level = next.Children;
            }
            foreach (SetNode n in level)
            {
                if (Same(n.Name, name)) { return n; }
            }
            return null;
        }

        /// <summary>
        /// A set by full path ("Folder/Set"), else by its name anywhere. Several candidates are refused.
        /// Folders only qualify with <paramref name="allowFolder"/>.
        /// </summary>
        public static SetNode Find(IList<SetNode> root, string reference, bool allowFolder)
        {
            string wanted = (reference ?? "").Trim();
            var byPath = new List<SetNode>();
            var byName = new List<SetNode>();
            foreach (SetNode n in Flatten(root))
            {
                if (!allowFolder && n.Kind == SetKind.Folder) { continue; }
                if (Same(n.Path, wanted.Trim('/'))) { byPath.Add(n); }
                else if (Same(n.Name, wanted)) { byName.Add(n); }
            }
            List<SetNode> found = byPath.Count > 0 ? byPath : byName;
            if (found.Count == 1) { return found[0]; }
            if (found.Count > 1)
            {
                var paths = new List<string>();
                foreach (SetNode n in found) { paths.Add(n.Path + " (" + n.KindName + ")"); }
                throw Bad("Several sets match '" + wanted + "': " + string.Join(", ", paths) + ". Give a unique full path, or rename one in Navisworks.");
            }
            throw Bad("No set '" + TextLimit.Cap(wanted, 100) + "'. Use list_sets for names and paths.");
        }

        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static RpcException Bad(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }
    }
}
