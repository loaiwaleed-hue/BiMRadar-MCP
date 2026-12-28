using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One loaded model file, and what the searches found out about it.</summary>
    public sealed class MatrixModel
    {
        /// <summary>The loaded file, e.g. an NWC.</summary>
        public string File;
        /// <summary>The discipline the user gave it, or null.</summary>
        public string Discipline;
        /// <summary>'Item / Source File' as an element of it shows it, or null: often another name than the loaded file.</summary>
        public string SourceFile;
        /// <summary>The tab that holds a code parameter, by parameter name; a parameter the model lacks has no entry.</summary>
        public readonly Dictionary<string, string> Tabs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Name { get { return DisciplineMap.ModelName(File); } }

        internal bool Named(string text)
        {
            return Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                || SourceFile != null && SourceFile.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>
    /// How the items of one matrix element are found, as one search. Either one rule (a property with one of some
    /// values, in some of the files), or the element's code in the models that have the parameter and that rule in the
    /// others.
    /// </summary>
    public sealed class MatrixFind
    {
        /// <summary>The rule: tab and property as Navisworks shows them, e.g. Element and Category.</summary>
        public string Tab;
        public string Property;
        public bool Contains;
        public List<string> Values = new List<string>();
        /// <summary>The rule looks only in files whose name contains one of these; empty for all.</summary>
        public List<string> Files = new List<string>();
        /// <summary>The parameter with the matrix codes; null to use the rule alone.</summary>
        public string Parameter;
        /// <summary>The code is looked for only in files whose name contains one of these; empty for all.</summary>
        public List<string> CodeFiles = new List<string>();
        /// <summary>The user wants the rule exactly as written: no code is added to it.</summary>
        public bool RuleOnly;
        /// <summary>
        /// <see cref="Files"/> and <see cref="CodeFiles"/> are whole names of model files, ticked in a list; else parts
        /// of names, as typed.
        /// </summary>
        public bool WholeNames;

        /// <summary>The code of the element. Not saved: it comes from the matrix that is open.</summary>
        public string Code;
        /// <summary>The loaded models. Not saved: they are looked at again every time.</summary>
        public IList<MatrixModel> Models;
        /// <summary>The code parameter to wait for when there is no other way; see <see cref="Waits"/>. Not saved.</summary>
        public string WaitFor;
        /// <summary>The user chose <see cref="WaitFor"/>. Not saved.</summary>
        public bool WaitChosen;

        /// <summary>
        /// May the parameter be named to the user? Only when the user chose one or a loaded model has it: without that
        /// the matrix works by category, and naming it would suggest that it has to be filled.
        /// </summary>
        internal bool MentionsParameter
        {
            get { return !string.IsNullOrEmpty(Parameter) || WaitChosen || !string.IsNullOrEmpty(WaitName) && Loaded.Any(m => m.Tabs.ContainsKey(WaitName)); }
        }

        public bool RuleUsable { get { return !string.IsNullOrEmpty(Tab) && !string.IsNullOrEmpty(Property) && Values.Count > 0; } }

        /// <summary>
        /// Never true for a search without conditions, which would find everything. The same as <see cref="Search"/>
        /// having a group, without building it: the window asks for every test on every count.
        /// </summary>
        public bool Usable
        {
            get
            {
                if (!CodeWanted || !Loaded.Any(HasCode)) { return RuleUsable; }
                if (Loaded.Any(m => HasCode(m) && In(m, CodeFiles))) { return true; }
                if (!RuleUsable) { return false; }
                List<MatrixModel> with = Loaded.Where(HasCode).ToList();
                return RuleFilesBeside(with).Count > 0;
            }
        }

        /// <summary>
        /// Nothing can find the element now: no rule, and no model has the parameter. Its search asks for the code all the
        /// same, so that the set fills up once the codes are there. Never without a code: that would find everything.
        /// </summary>
        public bool Waits { get { return !string.IsNullOrEmpty(WaitFor) && !string.IsNullOrWhiteSpace(Code) && !Usable; } }

        /// <summary>A search with conditions can be made: it finds the element now, or once its code is filled.</summary>
        public bool HasSearch { get { return Usable || Waits; } }

        /// <summary>The parameter a waiting element is searched by.</summary>
        public string WaitName { get { return string.IsNullOrEmpty(Parameter) ? WaitFor : Parameter; } }

        public bool ByCategory
        {
            get { return !Contains && Tab == MatrixSuggestions.ElementTab && Property == MatrixSuggestions.CategoryProperty && Values.Count > 0; }
        }

        private bool CodeWanted { get { return !string.IsNullOrEmpty(Parameter) && !string.IsNullOrEmpty(Code); } }

        /// <summary>Does this model have the parameter this element's code is read from?</summary>
        public bool HasCode(MatrixModel model) { return CodeWanted && model.Tabs.ContainsKey(Parameter); }

        /// <summary>Is this element's code looked for in this model?</summary>
        internal bool AsksCodeIn(MatrixModel model) { return HasCode(model) && In(model, CodeFiles); }

        /// <summary>Is the rule looked for in a model that has no parameter?</summary>
        internal bool RuleAppliesBesideCode { get { return RuleUsable && Loaded.Any(m => !HasCode(m) && In(m, Files)); } }

        /// <summary>The rule in words for a message: "category Walls" or "rule Item / Name contains X".</summary>
        internal string RuleWords
        {
            get { return ByCategory ? "category " + string.Join(" or ", Values.ToArray()) + Only(Files) : "rule " + RuleText; }
        }

        private IList<MatrixModel> Loaded { get { return Models ?? new MatrixModel[0]; } }

        private string RuleText
        {
            get { return Tab + " / " + Property + (Contains ? " contains " : " = ") + string.Join(" or ", Values.ToArray()) + Only(Files); }
        }

        private static string Only(List<string> files)
        {
            return files.Count == 0 ? "" : ", only in files with " + string.Join(" or ", files.ToArray());
        }

        public string Text
        {
            get
            {
                if (Waits) { return MentionsParameter ? WaitName + " = " + Code + Only(CodeFiles) : "no category chosen"; }
                if (!CodeWanted) { return RuleUsable ? RuleText : ""; }
                string code = Parameter + " = " + Code + Only(CodeFiles);
                return RuleUsable ? code + "; in models without " + Parameter + ": " + RuleText : code;
            }
        }

        public SearchSpec Search()
        {
            var spec = new SearchSpec();
            if (Waits)
            {
                foreach (string tab in MatrixSuggestions.ParameterTabs)
                {
                    Groups(spec, new ConditionSpec { Category = tab, Property = WaitName, Op = ConditionOp.EqualTo, Value = Code }, FileLimit(CodeFiles));
                }
                return spec;
            }
            List<MatrixModel> with = Loaded.Where(HasCode).ToList();
            if (with.Count > 0)
            {
                // By tab, not by file: a model added later that has the parameter is found too.
                foreach (string tab in with.Where(m => In(m, CodeFiles)).Select(m => m.Tabs[Parameter]).Distinct(StringComparer.Ordinal))
                {
                    Groups(spec, new ConditionSpec { Category = tab, Property = Parameter, Op = ConditionOp.EqualTo, Value = Code }, FileLimit(CodeFiles));
                }
            }
            if (!RuleUsable) { return spec; }
            List<ConditionSpec> files = FileLimit(Files);
            if (with.Count > 0)
            {
                // Only the models without the parameter: by category it would add wrong elements in the others.
                files = RuleFilesBeside(with);
                if (files.Count == 0) { return spec; }
            }
            foreach (string value in Values)
            {
                Groups(spec, new ConditionSpec { Category = Tab, Property = Property, Op = Contains ? ConditionOp.Contains : ConditionOp.EqualTo, Value = value }, files);
            }
            return spec;
        }

        /// <summary>One OR group per file, or one alone without a file limit.</summary>
        private static void Groups(SearchSpec spec, ConditionSpec what, List<ConditionSpec> files)
        {
            if (files.Count == 0) { spec.Groups.Add(new List<ConditionSpec> { what }); }
            foreach (ConditionSpec file in files) { spec.Groups.Add(new List<ConditionSpec> { what, file }); }
        }

        private bool In(MatrixModel model, List<string> files)
        {
            return files.Count == 0 || (WholeNames ? files.Contains(model.Name, StringComparer.OrdinalIgnoreCase) : files.Any(model.Named));
        }

        /// <summary>The conditions for the models without the parameter that the rule looks in; none when there are none.</summary>
        private List<ConditionSpec> RuleFilesBeside(List<MatrixModel> with)
        {
            // Ticked names: the files that were not ticked are kept out too.
            List<MatrixModel> others = WholeNames ? with.Concat(Loaded.Where(m => !In(m, Files))).ToList() : with;
            return Loaded.Where(m => !HasCode(m) && In(m, Files)).SelectMany(m => FileOf(m, others)).ToList();
        }

        private List<ConditionSpec> FileLimit(List<string> files)
        {
            if (!WholeNames) { return ByName(files); }
            List<MatrixModel> others = Loaded.Where(m => !In(m, files)).ToList();
            var list = new List<ConditionSpec>();
            foreach (string name in files)
            {
                List<ConditionSpec> own = Loaded.Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)).SelectMany(m => FileOf(m, others)).ToList();
                // A file that is not loaded now, or cannot be told apart: never no limit at all.
                if (own.Count == 0) { own.Add(SourceFile(ConditionOp.Contains, name)); }
                list.AddRange(own.Where(c => !list.Any(x => x.Op == c.Op && (string)x.Value == (string)c.Value)).ToList());
            }
            return list;
        }

        /// <summary>The loaded files the rule is limited to, for ticking them; empty when it looks everywhere.</summary>
        public List<string> FilesAmong(IList<MatrixModel> models)
        {
            return Files.Count == 0 ? new List<string>()
                : models.Where(m => In(m, Files)).Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// What the 'Choose category' window makes of one element; null when that leaves nothing to search by. Without a
        /// ticked category a rule of another kind stays.
        /// </summary>
        /// <param name="files">The ticked model files, none for all; null when the ticks were not changed.</param>
        /// <param name="parameter">The code parameter the window offered, or null.</param>
        public static MatrixFind Chosen(MatrixFind before, IList<string> categories, IList<string> files, string parameter, bool useCode)
        {
            var next = before.Copy();
            if (categories.Count > 0)
            {
                next.Tab = MatrixSuggestions.ElementTab;
                next.Property = MatrixSuggestions.CategoryProperty;
                next.Contains = false;
                next.Values = categories.ToList();
            }
            else if (before.ByCategory || !before.RuleUsable)
            {
                next.Tab = null;
                next.Property = null;
                next.Contains = false;
                next.Values = new List<string>();
            }
            if (files != null)
            {
                next.Files = files.ToList();
                next.CodeFiles = files.ToList();
                next.WholeNames = true;
            }
            next.Parameter = useCode ? parameter : null;
            next.RuleOnly = parameter != null && !useCode;
            return next.RuleUsable || !string.IsNullOrEmpty(next.Parameter) ? next : null;
        }

        private static ConditionSpec SourceFile(ConditionOp op, string value)
        {
            return new ConditionSpec { Category = "Item", Property = "Source File", Op = op, Value = value };
        }

        /// <summary>The typed names, and the other name of a loaded file that one of them stands for.</summary>
        private List<ConditionSpec> ByName(List<string> texts)
        {
            var list = new List<ConditionSpec>();
            foreach (string text in texts)
            {
                list.Add(SourceFile(ConditionOp.Contains, text));
                foreach (MatrixModel m in Loaded)
                {
                    if (m.SourceFile == null || m.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 || m.SourceFile.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) { continue; }
                    if (!list.Any(c => c.Op == ConditionOp.EqualTo && (string)c.Value == m.SourceFile)) { list.Add(SourceFile(ConditionOp.EqualTo, m.SourceFile)); }
                }
            }
            return list;
        }

        /// <summary>The conditions for exactly this model: never ones that also fit a model that has the parameter.</summary>
        private static IEnumerable<ConditionSpec> FileOf(MatrixModel model, List<MatrixModel> with)
        {
            bool sourceShared = model.SourceFile != null && with.Any(w => string.Equals(w.SourceFile, model.SourceFile, StringComparison.OrdinalIgnoreCase));
            bool nameShared = with.Any(w => w.Named(model.Name));
            if (!nameShared)
            {
                yield return SourceFile(ConditionOp.Contains, model.Name);
                if (model.SourceFile != null && !sourceShared && model.SourceFile.IndexOf(model.Name, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    yield return SourceFile(ConditionOp.EqualTo, model.SourceFile);
                }
            }
            else if (model.SourceFile != null)
            {
                if (!sourceShared) { yield return SourceFile(ConditionOp.EqualTo, model.SourceFile); }
            }
            else
            {
                // "Tower" is part of "Tower-2": whole names instead.
                yield return SourceFile(ConditionOp.EqualTo, DocumentSummary.FileNameOf(model.File));
                yield return SourceFile(ConditionOp.EqualTo, model.Name + ".rvt");
            }
        }

        /// <summary>
        /// In a few words how the element was found, for the list. <paramref name="found"/> holds the models with
        /// items; null while not counted.
        /// </summary>
        public string How(ICollection<int> found)
        {
            // A waiting element reads like any other without a category: the code is never asked for.
            if (!Usable) { return RuleUsable ? "nothing to search in - double-click" : "choose a category - double-click"; }
            bool code = Loaded.Any(HasCode);
            string rule = !RuleUsable ? null : ByCategory ? "category" : "rule";
            if (found == null) { return code ? (rule == null ? "code" : "code, else " + rule) : ByCategory ? "category" : RuleText; }
            int byCode = found.Count(i => i >= 0 && i < Loaded.Count && HasCode(Loaded[i]));
            int byRule = found.Count - byCode;
            if (found.Count == 0) { return rule == null ? "nothing found by code - double-click to choose a category" : "nothing found by " + (code ? "code or " : "") + rule; }
            if (byCode > 0 && byRule > 0) { return "code in " + Count(byCode) + ", " + rule + " in " + byRule.ToString(CultureInfo.InvariantCulture); }
            return (byCode > 0 ? "code" : ByCategory ? "category" : RuleText) + " in " + Count(found.Count);
        }

        private static string Count(int models) { return models.ToString(CultureInfo.InvariantCulture) + (models == 1 ? " model" : " models"); }

        public MatrixFind Copy()
        {
            MatrixFind copy = Read(ToDictionary());
            copy.Code = Code;
            copy.Models = Models;
            copy.WaitFor = WaitFor;
            copy.WaitChosen = WaitChosen;
            return copy;
        }

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "tab", Tab }, { "property", Property }, { "contains", Contains }, { "values", Values.Cast<object>().ToList() }, { "files", Files.Cast<object>().ToList() },
                { "parameter", Parameter }, { "code_files", CodeFiles.Cast<object>().ToList() }, { "rule_only", RuleOnly }, { "whole_names", WholeNames }
            };
        }

        public static MatrixFind Read(object value)
        {
            var d = value as Dictionary<string, object>;
            if (d == null) { return new MatrixFind(); }
            Func<string, object> get = key => { object v; return d.TryGetValue(key, out v) ? v : null; };
            Func<string, List<string>> texts = key => (get(key) as List<object> ?? new List<object>()).OfType<string>().Where(t => t.Trim().Length > 0).ToList();
            return new MatrixFind
            {
                Tab = get("tab") as string, Property = get("property") as string, Contains = true.Equals(get("contains")), Values = texts("values"), Files = texts("files"),
                Parameter = get("parameter") as string, CodeFiles = texts("code_files"), RuleOnly = true.Equals(get("rule_only")), WholeNames = true.Equals(get("whole_names"))
            };
        }
    }

    /// <summary>
    /// Finds out per loaded model whether it has the code parameter and on which tab, one search per <see cref="Step"/>
    /// and never by walking the tree. The first search of a model also shows the Source File of its elements.
    /// </summary>
    public sealed class MatrixProbe<T>
    {
        private const int Sample = 300;

        private readonly IList<MatrixModel> _models;
        private readonly List<string> _names, _tabs;
        /// <summary>Model number, tab, property: the items of that model that have it.</summary>
        private readonly Func<int, string, string, IEnumerable<T>> _find;
        private readonly Func<T, IList<PropertyRow>> _properties;
        private readonly HashSet<string> _codes;
        /// <summary>Property name to the matrix codes seen in it.</summary>
        private readonly Dictionary<string, HashSet<string>> _holds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        private int _model, _name, _tab = -1;

        /// <summary>
        /// The property in which the models hold codes of the matrix, whatever its name; null when none does. Two
        /// different codes at least: one alone can be a coincidence.
        /// </summary>
        public string Detected
        {
            get { return _holds.Where(h => h.Value.Count >= 2).OrderByDescending(h => h.Value.Count).ThenBy(h => h.Key, StringComparer.OrdinalIgnoreCase).Select(h => h.Key).FirstOrDefault(); }
        }

        public MatrixProbe(IList<MatrixModel> models, IEnumerable<string> names, IEnumerable<string> tabs,
            Func<int, string, string, IEnumerable<T>> find, Func<T, IList<PropertyRow>> properties, IEnumerable<string> codes = null)
        {
            _codes = new HashSet<string>((codes ?? new string[0]).Where(c => !string.IsNullOrWhiteSpace(c)), StringComparer.OrdinalIgnoreCase);
            _models = models;
            _names = names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _tabs = tabs.Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.Ordinal).ToList();
            _find = find;
            _properties = properties;
        }

        /// <summary>Models that are done.</summary>
        public int Done { get { return _model; } }

        /// <summary>Makes one search. False when there is nothing left to do.</summary>
        public bool Step()
        {
            if (_model >= _models.Count) { return false; }
            MatrixModel model = _models[_model];
            if (_tab < 0)
            {
                // Spread over the model: the first ones are often all of one category.
                List<T> all = _find(_model, MatrixSuggestions.ElementTab, MatrixSuggestions.CategoryProperty).ToList();
                int step = Math.Max(1, all.Count / Sample);
                for (int i = 0; i < all.Count; i += step) { Note(model, _properties(all[i])); }
                _name = 0;
                _tab = 0;
            }
            else
            {
                if (_find(_model, _tabs[_tab], _names[_name]).Any()) { model.Tabs[_names[_name]] = _tabs[_tab]; }
                _tab++;
            }
            // On to the next search that still says something new.
            while (_name < _names.Count && (model.Tabs.ContainsKey(_names[_name]) || _tab >= _tabs.Count))
            {
                _name++;
                _tab = 0;
            }
            if (_name >= _names.Count)
            {
                _model++;
                _tab = -1;
            }
            return _model < _models.Count;
        }

        private void Note(MatrixModel model, IList<PropertyRow> rows)
        {
            foreach (PropertyRow row in rows)
            {
                if (model.SourceFile == null && row.Category == "Item" && row.Name == "Source File" && !string.IsNullOrEmpty(row.Value)) { model.SourceFile = row.Value; }
                if (row.Value != null && _codes.Contains(row.Value.Trim()))
                {
                    HashSet<string> held;
                    if (!_holds.TryGetValue(row.Name, out held)) { _holds[row.Name] = held = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
                    held.Add(row.Value.Trim());
                }
                string name = _names.FirstOrDefault(n => string.Equals(n, row.Name, StringComparison.OrdinalIgnoreCase));
                if (name != null && !model.Tabs.ContainsKey(name)) { model.Tabs[name] = row.Category; }
            }
        }
    }

    /// <summary>
    /// The Revit categories in the loaded models, read from the top of the selection tree: in an NWC of a Revit model
    /// they are items of the class 'Category' under the file or under its levels. No search is made, and nothing below a
    /// category is read except one element, for the name its 'Element / Category' property has (the search asks for that,
    /// and it can differ from the name in the tree).
    /// </summary>
    public sealed class MatrixCategories
    {
        public const int MaxItems = 20000;
        private const int MaxDeep = 6;
        private static readonly string[] NotCategories = { "Center line", "Grids", "Levels" };

        /// <summary>Sorted, each once.</summary>
        public readonly List<string> Names = new List<string>();
        /// <summary>No category was found in the tree: the names are the known ones, which may not all exist.</summary>
        public bool Known;
        /// <summary>The limit was reached: the known names are listed too.</summary>
        public bool Partial;

        /// <summary>What is offered when the models cannot be read.</summary>
        public static MatrixCategories Fallback()
        {
            var result = new MatrixCategories { Known = true };
            result.Names.AddRange(MatrixSuggestions.KnownCategories);
            return result;
        }

        /// <param name="roots">The top item of each loaded file; nulls are skipped.</param>
        /// <param name="limit">The most items that are looked at.</param>
        public static MatrixCategories Read<T>(INavisModel<T> model, IEnumerable<T> roots, int limit = MaxItems) where T : class
        {
            // Name in the tree to the value of the property, null while no element showed it.
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int read = 0;
            bool full = false;
            Action<T, int> look = null;
            look = (item, level) =>
            {
                if (item == null || full) { return; }
                foreach (T child in model.Children(item))
                {
                    if (full || ++read > limit) { full = true; return; }
                    if (model.ClassName(child) != MatrixSuggestions.CategoryProperty)
                    {
                        // A level: its children are the categories.
                        if (level == 0) { look(child, 1); }
                        continue;
                    }
                    string name = model.DisplayName(child);
                    if (string.IsNullOrWhiteSpace(name) || NotCategories.Contains(name, StringComparer.OrdinalIgnoreCase)) { continue; }
                    string value;
                    if (found.TryGetValue(name, out value) && value != null) { continue; }
                    value = null;
                    T below = child;
                    for (int deep = 0; below != null && deep < MaxDeep && value == null && read < limit; deep++)
                    {
                        read++;
                        value = model.Properties(below).Where(r => r.Category == MatrixSuggestions.ElementTab && r.Name == MatrixSuggestions.CategoryProperty)
                            .Select(r => r.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                        below = value == null ? model.Children(below).FirstOrDefault() : null;
                    }
                    found[name] = value;
                }
            };
            foreach (T root in roots) { look(root, 0); }

            var result = new MatrixCategories { Known = found.Count == 0, Partial = full };
            IEnumerable<string> names = found.Select(f => f.Value ?? f.Key);
            if (result.Known || result.Partial) { names = names.Concat(MatrixSuggestions.KnownCategories); }
            result.Names.AddRange(names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            return result;
        }
    }

    /// <summary>First suggestions for every element of a matrix; the user can change each one.</summary>
    public static class MatrixSuggestions
    {
        public const string ElementTab = "Element";
        public const string CategoryProperty = "Category";

        /// <summary>The tabs a code parameter is usually on.</summary>
        public static readonly IList<string> ParameterTabs = Array.AsReadOnly(new[]
        {
            ElementTab, "Element Properties", "Revit Type", "Element Type", "Type", "Identity Data", "Data", "Other", "Custom"
        });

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

        /// <summary>The English category names BIMRadar knows.</summary>
        public static IList<string> KnownCategories { get { return Array.AsReadOnly(Categories); } }

        /// <summary>The code parameter to suggest: the first of the matrix's names that a model has, or null.</summary>
        public static string ParameterOf(ClashMatrix matrix, IList<MatrixModel> models)
        {
            return Names(matrix).FirstOrDefault(n => models.Any(m => m.Tabs.ContainsKey(n)));
        }

        /// <summary>
        /// Gives every element the parameter it waits for when it cannot be found otherwise: the one chosen for the
        /// matrix, else the first name in the matrix, else BIMRadar's own. An element's own choice comes first.
        /// </summary>
        public static void Wait(ClashMatrix matrix, IList<MatrixFind> finds, IList<MatrixModel> models, string chosen)
        {
            string name = !string.IsNullOrEmpty(chosen) ? chosen : ParameterOf(matrix, models) ?? Names(matrix).First(n => !string.IsNullOrEmpty(n));
            foreach (MatrixFind find in finds)
            {
                find.WaitFor = name;
                find.WaitChosen = !string.IsNullOrEmpty(chosen);
            }
        }

        /// <summary>The parameter names a matrix's codes are expected under.</summary>
        public static IEnumerable<string> Names(ClashMatrix matrix) { return matrix.Parameters.Concat(new[] { MatrixParameter.DefaultName }); }

        /// <param name="models">The loaded model files, as <see cref="MatrixProbe{T}"/> found them.</param>
        public static List<MatrixFind> For(ClashMatrix matrix, IList<MatrixModel> models)
        {
            string parameter = ParameterOf(matrix, models);
            // The matrix's own rule, when it is complete, is used as it is: nothing is added to it below.
            var own = new HashSet<int>();
            var finds = matrix.Elements.Select((e, i) =>
            {
                MatrixFind rule = OwnRule(e);
                if (rule != null) { own.Add(i); }
                MatrixFind find = rule ?? new MatrixFind { Parameter = parameter };
                find.Code = e.Value;
                find.Models = models;
                return find;
            }).ToList();
            // Each discipline on its own, because "Walls" is a fair name in two of them.
            foreach (string discipline in matrix.Elements.Select(e => e.Discipline).Distinct().ToList())
            {
                var matcher = new MatrixMatcher(Only(matrix, discipline));
                List<string> only = Files(discipline, models);
                foreach (string category in Categories)
                {
                    int i = matcher.Suggest(category);
                    if (i < 0) { continue; }
                    int at = matrix.Elements.IndexOf(Only(matrix, discipline).Elements[i]);
                    MatrixFind find = finds[at];
                    if (own.Contains(at)) { continue; }
                    find.Tab = ElementTab;
                    find.Property = CategoryProperty;
                    find.Values.Add(category);
                    find.Files = only;
                }
            }
            return finds;
        }

        private static MatrixFind OwnRule(MatrixElement e)
        {
            if (e.Rule == null) { return null; }
            var rule = new MatrixFind { Tab = e.Rule.Category, Property = e.Rule.Property, Contains = e.Rule.Contains, Values = { e.Rule.Value } };
            return rule.RuleUsable ? rule : null;
        }

        /// <summary>
        /// What the window shows for an element the user made a choice for earlier. A choice saved by the first version
        /// was one way for all models: a category gets the code added, a code gets the category for the other models.
        /// </summary>
        public static MatrixFind Remembered(MatrixFind known, MatrixFind suggested, MatrixElement element)
        {
            if (known == null || !known.RuleUsable && string.IsNullOrEmpty(known.Parameter)) { return suggested; }
            MatrixFind find = known.Copy();
            if (!known.RuleOnly && string.IsNullOrEmpty(known.Parameter) && OwnRule(element) == null)
            {
                if (known.ByCategory) { find.Parameter = suggested.Parameter; }
                else if (IsOldCode(known, element))
                {
                    find = suggested.Copy();
                    find.Parameter = known.Property;
                    find.CodeFiles = known.Files.ToList();
                    if (known.Files.Count > 0) { find.Files = known.Files.ToList(); }
                }
            }
            // An earlier choice of a parameter that no model has gives way to the one the models do have.
            if (!find.RuleOnly && !string.IsNullOrEmpty(find.Parameter) && !string.IsNullOrEmpty(suggested.Parameter)
                && suggested.Models != null && !suggested.Models.Any(m => m.Tabs.ContainsKey(find.Parameter)))
            {
                find.Parameter = suggested.Parameter;
            }
            find.Code = element.Value;
            find.Models = suggested.Models;
            return find;
        }

        /// <summary>A saved rule that asks for the element's own code.</summary>
        public static bool IsOldCode(MatrixFind known, MatrixElement element)
        {
            return !known.RuleOnly && string.IsNullOrEmpty(known.Parameter) && known.RuleUsable && !known.Contains && known.Tab != "Item"
                && known.Property != CategoryProperty && known.Property != "Name"
                && known.Values.Count == 1 && string.Equals(known.Values[0], element.Value, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Disciplines of the matrix that no loaded model has: their categories are searched in all files.</summary>
        public static List<string> WithoutModel(ClashMatrix matrix, IList<MatrixModel> models)
        {
            if (models.Count < 2) { return new List<string>(); }
            return matrix.Elements.Select(e => e.Discipline).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(d => !models.Any(m => m.Discipline != null && Alike(m.Discipline, d))).ToList();
        }

        private static ClashMatrix Only(ClashMatrix matrix, string discipline)
        {
            var part = new ClashMatrix();
            part.Elements.AddRange(matrix.Elements.Where(e => string.Equals(e.Discipline, discipline, StringComparison.OrdinalIgnoreCase)));
            return part;
        }

        private static List<string> Files(string discipline, IList<MatrixModel> models)
        {
            if (discipline == null || models.Count < 2) { return new List<string>(); }
            return models.Where(m => m.Discipline != null && Alike(m.Discipline, discipline)).Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
