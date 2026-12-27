using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>How the items of one matrix element are found: a property with one of some values, in some of the files.</summary>
    public sealed class MatrixFind
    {
        /// <summary>The tab and the property as Navisworks shows them, e.g. Element and Category.</summary>
        public string Tab;
        public string Property;
        public bool Contains;
        public List<string> Values = new List<string>();
        /// <summary>Only in files whose name contains one of these; empty for all.</summary>
        public List<string> Files = new List<string>();

        public bool Usable { get { return !string.IsNullOrEmpty(Tab) && !string.IsNullOrEmpty(Property) && Values.Count > 0; } }

        public string Text
        {
            get
            {
                if (!Usable) { return ""; }
                return Tab + " / " + Property + (Contains ? " contains " : " = ") + string.Join(" or ", Values.ToArray())
                    + (Files.Count == 0 ? "" : ", only in files with " + string.Join(" or ", Files.ToArray()));
            }
        }

        public SearchSpec Search()
        {
            var spec = new SearchSpec();
            foreach (string value in Values)
            {
                foreach (string file in Files.Count == 0 ? new List<string> { null } : Files)
                {
                    var group = new List<ConditionSpec>
                    {
                        new ConditionSpec { Category = Tab, Property = Property, Op = Contains ? ConditionOp.Contains : ConditionOp.EqualTo, Value = value }
                    };
                    if (file != null) { group.Add(new ConditionSpec { Category = "Item", Property = "Source File", Op = ConditionOp.Contains, Value = file }); }
                    spec.Groups.Add(group);
                }
            }
            return spec;
        }

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "tab", Tab }, { "property", Property }, { "contains", Contains }, { "values", Values.Cast<object>().ToList() }, { "files", Files.Cast<object>().ToList() }
            };
        }

        public static MatrixFind Read(object value)
        {
            var d = value as Dictionary<string, object>;
            if (d == null) { return new MatrixFind(); }
            Func<string, object> get = key => { object v; return d.TryGetValue(key, out v) ? v : null; };
            Func<string, List<string>> texts = key => (get(key) as List<object> ?? new List<object>()).OfType<string>().Where(t => t.Trim().Length > 0).ToList();
            return new MatrixFind { Tab = get("tab") as string, Property = get("property") as string, Contains = get("contains") is bool && (bool)get("contains"), Values = texts("values"), Files = texts("files") };
        }
    }

    /// <summary>First suggestions for every element of a matrix; the user can change each one.</summary>
    public static class MatrixSuggestions
    {
        public const string ElementTab = "Element";
        public const string CategoryProperty = "Category";

        /// <summary>Model categories of Revit, by their English names. A suggestion only: the item count shows whether it fits.</summary>
        private static readonly string[] Categories =
        {
            "Air Terminals", "Audio Visual Devices", "Cable Tray Fittings", "Cable Trays", "Casework", "Ceilings", "Columns", "Communication Devices",
            "Conduit Fittings", "Conduits", "Curtain Panels", "Curtain Wall Mullions", "Data Devices", "Doors", "Duct Accessories", "Duct Fittings",
            "Duct Insulations", "Duct Linings", "Ducts", "Electrical Equipment", "Electrical Fixtures", "Entourage", "Fire Alarm Devices", "Fire Protection",
            "Flex Ducts", "Flex Pipes", "Floors", "Food Service Equipment", "Furniture", "Furniture Systems", "Generic Models", "Hardscape", "Lighting Devices",
            "Lighting Fixtures", "Mass", "Mechanical Control Devices", "Mechanical Equipment", "Medical Equipment", "Nurse Call Devices", "Parking", "Parts", "Pipe Accessories",
            "Pipe Fittings", "Pipe Insulations", "Pipes", "Planting", "Plumbing Equipment", "Plumbing Fixtures", "Railings", "Ramps", "Roads", "Roofs", "Security Devices",
            "Signage", "Site", "Specialty Equipment", "Sprinklers", "Stairs", "Structural Beam Systems", "Structural Columns", "Structural Connections", "Structural Foundations",
            "Structural Framing", "Structural Rebar", "Structural Stiffeners", "Structural Trusses", "Telephone Devices", "Temporary Structures", "Topography", "Toposolid",
            "Vertical Circulation", "Walls", "Windows", "Wires"
        };

        /// <param name="parameterTab">The tab that holds <paramref name="parameter"/> in the open model; null when it is not there.</param>
        /// <param name="files">The loaded model files with the discipline the user gave them (null when none).</param>
        public static List<MatrixFind> For(ClashMatrix matrix, string parameterTab, string parameter, IList<KeyValuePair<string, string>> files)
        {
            // The matrix's own rule, when it is complete, is used as it is: nothing is added to it below.
            var own = new HashSet<int>();
            var finds = matrix.Elements.Select((e, i) =>
            {
                if (e.Rule != null)
                {
                    var rule = new MatrixFind { Tab = e.Rule.Category, Property = e.Rule.Property, Contains = e.Rule.Contains, Values = { e.Rule.Value } };
                    if (rule.Usable) { own.Add(i); return rule; }
                }
                return parameterTab == null ? new MatrixFind() : ByParameter(parameterTab, parameter, e);
            }).ToList();
            // Each discipline on its own, because "Walls" is a fair name in two of them.
            foreach (string discipline in matrix.Elements.Select(e => e.Discipline).Distinct().ToList())
            {
                var matcher = new MatrixMatcher(Only(matrix, discipline));
                List<string> only = Files(discipline, files);
                foreach (string category in Categories)
                {
                    int i = matcher.Suggest(category);
                    if (i < 0) { continue; }
                    int at = matrix.Elements.IndexOf(Only(matrix, discipline).Elements[i]);
                    MatrixFind find = finds[at];
                    if (own.Contains(at) || find.Usable && (find.Tab != ElementTab || find.Property != CategoryProperty)) { continue; }
                    find.Tab = ElementTab;
                    find.Property = CategoryProperty;
                    find.Values.Add(category);
                    find.Files = only;
                }
            }
            return finds;
        }

        public static MatrixFind ByParameter(string tab, string parameter, MatrixElement element)
        {
            return new MatrixFind { Tab = tab, Property = parameter, Values = { element.Value } };
        }

        private static ClashMatrix Only(ClashMatrix matrix, string discipline)
        {
            var part = new ClashMatrix();
            part.Elements.AddRange(matrix.Elements.Where(e => string.Equals(e.Discipline, discipline, StringComparison.OrdinalIgnoreCase)));
            return part;
        }

        private static List<string> Files(string discipline, IList<KeyValuePair<string, string>> files)
        {
            if (discipline == null || files.Count < 2) { return new List<string>(); }
            return files.Where(f => f.Value != null && Alike(f.Value, discipline)).Select(f => DisciplineMap.ModelName(f.Key)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>"ARC" and "Architecture", "Structure" and "Structural".</summary>
        internal static bool Alike(string a, string b)
        {
            string x = a.Trim(), y = b.Trim();
            int n = Math.Min(x.Length, y.Length);
            return n >= 2 && string.Compare(x, 0, y, 0, Math.Min(n, 6), StringComparison.OrdinalIgnoreCase) == 0;
        }
    }
}
