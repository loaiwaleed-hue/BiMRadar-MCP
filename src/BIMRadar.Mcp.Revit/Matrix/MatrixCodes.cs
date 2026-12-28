using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Revit.Matrix
{
    /// <summary>Elements of one type (and, for instance values, of one system) that get the same code.</summary>
    internal sealed class CodeRow
    {
        internal string Category;
        internal string Family;
        internal string Type;
        /// <summary>The pipe or duct system type; several are joined.</summary>
        internal string System;
        internal int Systems;
        internal ElementId CategoryId;
        internal ElementId TypeId;
        internal readonly List<ElementId> Instances = new List<ElementId>();
        /// <summary>What the parameter holds now; null when it is not there or empty.</summary>
        internal string Current;
        internal bool Mixed;
        /// <summary>The different values that are there, without the empty one.</summary>
        internal readonly HashSet<string> Values = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>True when something other than this code is there: kept unless the user replaces it.</summary>
        internal bool HoldsOther(string code) { return Values.Any(v => v != code); }
        /// <summary>Elements without a type can only be filled on the instance.</summary>
        internal bool NoType { get { return !Ids.IsSet(TypeId); } }
    }

    /// <summary>The parameter as the model has it already.</summary>
    internal sealed class CodeParameter
    {
        internal bool Exists;
        internal bool OnTypes;
        internal bool IsText;
    }

    /// <summary>Reads the model for the window. API context only.</summary>
    internal static class MatrixCodes
    {
        private static readonly HashSet<int> Skipped = new HashSet<int>(new[]
        {
            BuiltInCategory.OST_Rooms, BuiltInCategory.OST_Areas, BuiltInCategory.OST_MEPSpaces, BuiltInCategory.OST_HVAC_Zones, BuiltInCategory.OST_Lines, BuiltInCategory.OST_Cameras,
            BuiltInCategory.OST_RvtLinks, BuiltInCategory.OST_ProjectInformation, BuiltInCategory.OST_Materials, BuiltInCategory.OST_PipingSystem, BuiltInCategory.OST_DuctSystem,
            BuiltInCategory.OST_ElectricalCircuit, BuiltInCategory.OST_IOSModelGroups, BuiltInCategory.OST_Assemblies, BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_DetailComponents,
            BuiltInCategory.OST_Sheets, BuiltInCategory.OST_PipeCurvesCenterLine, BuiltInCategory.OST_DuctCurvesCenterLine
        }.Select(c => (int)c));

        internal static List<CodeRow> Rows(Document doc, string parameter, bool onTypes)
        {
            var rows = new Dictionary<string, CodeRow>(StringComparer.Ordinal);
            var systems = new Dictionary<CodeRow, HashSet<string>>();
            foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                Category c = e.Category;
                if (c == null || c.CategoryType != CategoryType.Model || e.ViewSpecific || Skipped.Contains((int)Ids.Of(c.Id)) || !c.AllowsBoundParameters) { continue; }
                ElementId typeId = e.GetTypeId();
                if (!Ids.IsSet(typeId) && e.get_BoundingBox(null) == null) { continue; }
                string system = SystemOf(e);
                string key = Ids.Of(c.Id).ToString(CultureInfo.InvariantCulture) + "|" + Ids.Of(typeId).ToString(CultureInfo.InvariantCulture) + "|" + (onTypes ? "" : system);
                CodeRow row;
                if (!rows.TryGetValue(key, out row))
                {
                    var type = Ids.IsSet(typeId) ? doc.GetElement(typeId) as ElementType : null;
                    rows[key] = row = new CodeRow { Category = c.Name, CategoryId = c.Id, TypeId = typeId, Family = type == null ? "" : type.FamilyName, Type = type == null ? "(no type)" : type.Name };
                    systems[row] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }
                row.Instances.Add(e.Id);
                if (system.Length > 0) { systems[row].Add(system); }
            }
            Func<Element, Parameter> find = Reader(doc, parameter);
            foreach (CodeRow row in rows.Values)
            {
                row.Systems = systems[row].Count;
                row.System = string.Join(", ", systems[row].OrderBy(s => s).ToArray());
                ReadCurrent(doc, row, find, onTypes);
            }
            return rows.Values.OrderBy(r => r.Category).ThenBy(r => r.Family).ThenBy(r => r.Type).ThenBy(r => r.System).ToList();
        }

        /// <summary>The project parameter that already holds codes of this matrix, whatever its name; null when none does.</summary>
        internal static string Detect(Document doc, ClashMatrix matrix)
        {
            const int most = 1500;
            var finder = new CodeFinder(matrix.Elements.Select(e => e.Code));
            if (!finder.HasCodes) { return null; }
            var names = new List<Definition>();
            DefinitionBindingMapIterator bindings = doc.ParameterBindings.ForwardIterator();
            while (bindings.MoveNext())
            {
                if (bindings.Key != null && IsText(bindings.Key)) { names.Add(bindings.Key); }
            }
            if (names.Count == 0) { return null; }
            Action<Element> look = e =>
            {
                foreach (Definition d in names)
                {
                    Parameter p = e.get_Parameter(d);
                    if (p != null && p.StorageType == StorageType.String) { finder.See(d.Name, p.AsString()); }
                }
            };
            List<Element> all = new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e => e.Category != null && e.Category.CategoryType == CategoryType.Model).ToList();
            // Only the types that are used: a model can hold many thousands more.
            foreach (ElementId id in all.Select(e => e.GetTypeId()).Where(Ids.IsSet).Distinct().Take(most))
            {
                Element type = doc.GetElement(id);
                if (type != null) { look(type); }
            }
            // Instances spread over the model: a big one has too many to read them all.
            for (int i = 0; i < all.Count; i += Math.Max(1, all.Count / 500)) { look(all[i]); }
            return finder.Best;
        }

        /// <summary>Whether the model's parameter of this name can hold the codes.</summary>
        internal static CheckParameter State(Document doc, string name)
        {
            if (Count(doc, name) > 1) { return CheckParameter.SeveralOfOneName; }
            CodeParameter there = Find(doc, name);
            return !there.Exists ? CheckParameter.Missing : there.IsText ? CheckParameter.Fine : CheckParameter.NotText;
        }

        /// <summary>The rows for <see cref="ModelCheck"/>, with what every element of them holds now.</summary>
        /// <param name="rows">Each row and its chosen matrix element, -1 for none.</param>
        internal static List<CheckRow> CheckRows(Document doc, IEnumerable<KeyValuePair<CodeRow, int>> rows, string parameter, bool onTypes)
        {
            Func<Element, Parameter> find = Reader(doc, parameter);
            var list = new List<CheckRow>();
            foreach (var kv in rows)
            {
                CodeRow row = kv.Key;
                var check = new CheckRow { Category = row.Category, Type = row.Family.Length == 0 || row.Family == row.Type ? row.Type : row.Family + " : " + row.Type, System = row.System, NoType = row.NoType, Element = kv.Value };
                var parts = new Dictionary<string, CheckPart>(StringComparer.Ordinal);
                // On types every element of the row shows the value of the type.
                string shared = onTypes && !row.NoType && find != null ? Text(doc.GetElement(row.TypeId), find) : null;
                foreach (ElementId id in row.Instances)
                {
                    string value = onTypes ? shared : find == null ? null : Text(doc.GetElement(id), find);
                    CheckPart part;
                    if (!parts.TryGetValue(value ?? "", out part))
                    {
                        parts[value ?? ""] = part = new CheckPart { Value = value };
                        check.Parts.Add(part);
                    }
                    part.Elements.Add(Ids.Of(id));
                }
                list.Add(check);
            }
            return list;
        }

        /// <summary>
        /// How the parameter is found on an element. Never by its name: a family or Revit itself can have another one of
        /// the same name. Null when there is no name.
        /// </summary>
        private static Func<Element, Parameter> Reader(Document doc, string parameter)
        {
            if (string.IsNullOrEmpty(parameter)) { return null; }
            Definition definition;
            if (Binding(doc, parameter, out definition) != null) { return e => e.get_Parameter(definition); }
            // Not in the project yet: only a family that carries the very same shared parameter has a value that will be seen.
            Guid guid = SharedGuid(doc, parameter);
            return e => e.get_Parameter(guid);
        }

        /// <summary>The GUID the parameter gets when it is added: the user's shared parameter file, the model, the name.</summary>
        internal static Guid SharedGuid(Document doc, string name)
        {
            ExternalDefinition own = FromCurrentFile(doc.Application, name);
            if (own != null) { return own.GUID; }
            SharedParameterElement known = Known(doc, name);
            return known != null ? known.GuidValue : MatrixParameter.GuidOf(name);
        }

        internal static SharedParameterElement Known(Document doc, string name)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(SharedParameterElement)).Cast<SharedParameterElement>()
                .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        internal static ExternalDefinition FromCurrentFile(Autodesk.Revit.ApplicationServices.Application app, string name)
        {
            try
            {
                if (string.IsNullOrEmpty(app.SharedParametersFilename) || !File.Exists(app.SharedParametersFilename)) { return null; }
                DefinitionFile file = app.OpenSharedParameterFile();
                if (file == null) { return null; }
                foreach (DefinitionGroup group in file.Groups)
                {
                    foreach (Definition d in group.Definitions)
                    {
                        if (string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase) && IsText(d)) { return d as ExternalDefinition; }
                    }
                }
            }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "Reading the shared parameter file: " + ex.Message); }
            return null;
        }

        private static void ReadCurrent(Document doc, CodeRow row, Func<Element, Parameter> find, bool onTypes)
        {
            if (find == null) { return; }
            if (onTypes)
            {
                row.Current = row.NoType ? null : Text(doc.GetElement(row.TypeId), find);
                if (row.Current != null) { row.Values.Add(row.Current); }
                return;
            }
            bool first = true;
            foreach (ElementId id in row.Instances)
            {
                string value = Text(doc.GetElement(id), find);
                if (value != null) { row.Values.Add(value); }
                if (first) { row.Current = value; first = false; }
                else if (value != row.Current) { row.Mixed = true; }
            }
        }

        private static string Text(Element e, Func<Element, Parameter> find)
        {
            Parameter p = e == null ? null : find(e);
            string s = p == null || p.StorageType != StorageType.String ? null : p.AsString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        private static string SystemOf(Element e)
        {
            foreach (BuiltInParameter id in new[] { BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM, BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM })
            {
                Parameter p = e.get_Parameter(id);
                string s = p == null ? null : p.AsValueString();
                if (!string.IsNullOrEmpty(s)) { return s; }
            }
            return "";
        }

        /// <summary>The project parameter of this name, if the model has one.</summary>
        internal static CodeParameter Find(Document doc, string name)
        {
            Definition definition;
            ElementBinding binding = Binding(doc, name, out definition);
            if (binding == null) { return new CodeParameter(); }
            return new CodeParameter { Exists = true, OnTypes = binding is TypeBinding, IsText = IsText(definition) };
        }

        internal static bool IsText(Definition d) { return d.GetDataType() == SpecTypeId.String.Text; }

        /// <summary>How many project parameters have this name.</summary>
        internal static int Count(Document doc, string name)
        {
            int n = 0;
            DefinitionBindingMapIterator i = doc.ParameterBindings.ForwardIterator();
            while (i.MoveNext()) { if (i.Key != null && string.Equals(i.Key.Name, name, StringComparison.OrdinalIgnoreCase)) { n++; } }
            return n;
        }

        internal static ElementBinding Binding(Document doc, string name, out Definition definition)
        {
            DefinitionBindingMapIterator i = doc.ParameterBindings.ForwardIterator();
            while (i.MoveNext())
            {
                if (i.Key != null && string.Equals(i.Key.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    definition = i.Key;
                    return i.Current as ElementBinding;
                }
            }
            definition = null;
            return null;
        }
    }

    /// <summary>Adds the shared parameter where it is missing and writes the matrix codes. One undo step.</summary>
    internal sealed class FillMatrixCodes : IWriteOp<UIApplication>
    {
        private readonly string _parameter;
        private readonly bool _onTypes;
        private readonly bool _replace;
        private readonly IList<KeyValuePair<CodeRow, string>> _values;

        /// <param name="values">The rows to fill (on types: only rows that have one) and the code for each.</param>
        /// <param name="replace">Also where the parameter holds something else already.</param>
        internal FillMatrixCodes(string parameter, bool onTypes, IList<KeyValuePair<CodeRow, string>> values, bool replace)
        {
            _parameter = parameter;
            _onTypes = onTypes;
            _values = values;
            _replace = replace;
        }

        public string Name { get { return "fill_matrix_codes"; } }
        public string ActionTitle { get { return "Clash matrix codes"; } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        public Plan BuildPlan(UIApplication app, Dictionary<string, object> arguments)
        {
            Document doc = WriteTool.RequireDocument(app);
            if (MatrixCodes.Count(doc, _parameter) > 1)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "The model has several parameters called '" + _parameter + "', so it is not clear which one to fill. Choose another name.");
            }
            CodeParameter there = MatrixCodes.Find(doc, _parameter);
            if (there.Exists && !there.IsText) { throw new RpcException(ErrorCodes.ToolFailed, "The model has a parameter '" + _parameter + "', but it is not a text parameter. Choose another name."); }
            if (there.Exists && there.OnTypes != _onTypes)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "The model has the parameter '" + _parameter + "' already, on " + (there.OnTypes ? "types" : "instances") + ". Use it that way, or choose another name.");
            }
            if (!there.Exists && _values.Any(v => IsRevits(doc, v.Key)))
            {
                throw new RpcException(ErrorCodes.ToolFailed, "'" + _parameter + "' is a parameter of Revit itself. Choose another name.");
            }
            SharedParameterElement held = there.Exists ? null : MatrixCodes.Known(doc, _parameter);
            if (held != null && !MatrixCodes.IsText(held.GetDefinition()))
            {
                throw new RpcException(ErrorCodes.ToolFailed, "The model has a shared parameter '" + _parameter + "' already, but it is not a text parameter. Choose another name.");
            }
            var plan = new Plan();
            foreach (var kv in _values)
            {
                CodeRow row = kv.Key;
                bool kept = (row.Current != null || row.Mixed) && row.Current != kv.Value && !_replace;
                plan.Items.Add(new PlanItem
                {
                    ElementId = Ids.Of(row.TypeId), Label = row.Category + ": " + row.Family + " - " + row.Type + (row.System.Length == 0 || _onTypes ? "" : " (" + row.System + ")"),
                    Before = row.Mixed ? "several values" : row.Current ?? "", After = kept ? row.Current ?? "several values" : kv.Value,
                    Unchanged = kept && !row.Mixed || row.Current == kv.Value && !row.Mixed, State = kv.Value
                });
            }
            return plan;
        }

        /// <summary>
        /// A second parameter with the name of a built-in one could not be told apart in Navisworks. Types and elements
        /// are both looked at, because Navisworks shows them on the same item.
        /// </summary>
        private bool IsRevits(Document doc, CodeRow row)
        {
            return IsRevits(row.NoType ? null : doc.GetElement(row.TypeId)) || IsRevits(doc.GetElement(row.Instances[0]));
        }

        private bool IsRevits(Element e)
        {
            if (e == null) { return false; }
            foreach (Parameter p in e.GetParameters(_parameter))
            {
                var definition = p.Definition as InternalDefinition;
                if (definition != null && definition.BuiltInParameter != BuiltInParameter.INVALID) { return true; }
            }
            return false;
        }

        public Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            Document doc = app.ActiveUIDocument.Document;
            Bind(app.Application, doc, _values.Select(v => v.Key.CategoryId).ToList());
            doc.Regenerate();
            Definition bound;
            if (MatrixCodes.Binding(doc, _parameter, out bound) == null) { throw new InvalidOperationException("The parameter '" + _parameter + "' is not in the model after adding it."); }
            int filled = 0, kept = 0, owned = 0, refused = 0;
            foreach (var kv in _values)
            {
                foreach (ElementId id in _onTypes ? new List<ElementId> { kv.Key.TypeId } : kv.Key.Instances)
                {
                    Element e = doc.GetElement(id);
                    if (e == null) { continue; }
                    Parameter p = e.get_Parameter(bound);
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.String) { refused++; continue; }
                    string now = p.AsString();
                    if (now == kv.Value) { continue; }
                    if (!string.IsNullOrWhiteSpace(now) && !_replace) { kept++; continue; }
                    if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, id) == CheckoutStatus.OwnedByOtherUser) { owned++; continue; }
                    if (p.Set(kv.Value)) { filled++; } else { refused++; }
                }
            }
            return new Dictionary<string, object>
            {
                { "parameter", _parameter }, { "onTypes", _onTypes }, { "filled", filled }, { "keptOtherValue", kept }, { "ownedByOthers", owned }, { "refused", refused }
            };
        }

        /// <summary>Makes sure the parameter is there for these categories.</summary>
        private void Bind(Autodesk.Revit.ApplicationServices.Application app, Document doc, IList<ElementId> categories)
        {
            List<Category> wanted = categories.Select(id => Ids.Of(id)).Distinct().Select(id => Category.GetCategory(doc, ElementResolver.MakeId(id))).Where(c => c != null && c.AllowsBoundParameters).ToList();
            Definition existing;
            ElementBinding binding = MatrixCodes.Binding(doc, _parameter, out existing);
            if (binding != null)
            {
                bool added = false;
                foreach (Category c in wanted) { if (!binding.Categories.Contains(c)) { binding.Categories.Insert(c); added = true; } }
                // ReInsert needs a group: the one the parameter is in, or it would be moved.
                if (added && !doc.ParameterBindings.ReInsert(existing, binding, existing.GetGroupTypeId())) { throw new InvalidOperationException("Revit did not accept the parameter for more categories."); }
                return;
            }

            CategorySet set = app.Create.NewCategorySet();
            foreach (Category c in wanted) { set.Insert(c); }
            ElementBinding fresh = _onTypes ? (ElementBinding)app.Create.NewTypeBinding(set) : app.Create.NewInstanceBinding(set);

            // The definition the user's own shared parameter file or the model has wins, so that there is one GUID per name.
            ExternalDefinition own = MatrixCodes.FromCurrentFile(app, _parameter);
            if (own != null)
            {
                if (!Put(doc, own, fresh)) { throw new InvalidOperationException("Revit did not accept the parameter '" + _parameter + "'."); }
                AllowInGroups(doc);
                return;
            }
            SharedParameterElement known = MatrixCodes.Known(doc, _parameter);
            Guid guid = known != null ? known.GuidValue : MatrixParameter.GuidOf(_parameter);

            // Revit takes a new shared parameter only from a file: a temporary one, and then the user's file again.
            string before = app.SharedParametersFilename, temp = Path.Combine(Path.GetTempPath(), "bimradar-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(temp, "");
                app.SharedParametersFilename = temp;
                DefinitionFile file = app.OpenSharedParameterFile();
                if (file == null) { throw new InvalidOperationException("Revit could not open a temporary shared parameter file."); }
                var options = new ExternalDefinitionCreationOptions(known != null ? known.Name : _parameter, SpecTypeId.String.Text)
                {
                    GUID = guid, Description = "Code of the clash matrix, used by the search sets in Navisworks."
                };
                Definition made = file.Groups.Create("Clash").Definitions.Create(options);
                if (!Put(doc, made, fresh)) { throw new InvalidOperationException("Revit did not accept the parameter '" + _parameter + "'."); }
            }
            finally
            {
                app.SharedParametersFilename = before ?? "";
                try { File.Delete(temp); } catch (Exception) { }
            }
            AllowInGroups(doc);
        }

        /// <summary>Without this Revit refuses different instance values inside model groups.</summary>
        private void AllowInGroups(Document doc)
        {
            if (_onTypes) { return; }
            Definition d;
            MatrixCodes.Binding(doc, _parameter, out d);
            var definition = d as InternalDefinition;
            if (definition == null) { return; }
            try { definition.SetAllowVaryBetweenGroups(doc, true); }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { Logger.Error(Host.LastRoute, "Matrix parameter in groups: " + ex.Message); }
        }

        private static bool Put(Document doc, Definition definition, ElementBinding binding)
        {
            return doc.ParameterBindings.Insert(definition, binding, GroupTypeId.IdentityData);
        }
    }
}
