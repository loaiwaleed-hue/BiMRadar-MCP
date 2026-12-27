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
            foreach (CodeRow row in rows.Values)
            {
                row.Systems = systems[row].Count;
                row.System = string.Join(", ", systems[row].OrderBy(s => s).ToArray());
                ReadCurrent(doc, row, parameter, onTypes);
            }
            return rows.Values.OrderBy(r => r.Category).ThenBy(r => r.Family).ThenBy(r => r.Type).ThenBy(r => r.System).ToList();
        }

        private static void ReadCurrent(Document doc, CodeRow row, string parameter, bool onTypes)
        {
            if (string.IsNullOrEmpty(parameter)) { return; }
            if (onTypes) { row.Current = row.NoType ? null : Text(doc.GetElement(row.TypeId), parameter); return; }
            bool first = true;
            foreach (ElementId id in row.Instances)
            {
                string value = Text(doc.GetElement(id), parameter);
                if (first) { row.Current = value; first = false; }
                else if (value != row.Current) { row.Mixed = true; return; }
            }
        }

        private static string Text(Element e, string parameter)
        {
            Parameter p = e == null ? null : e.LookupParameter(parameter);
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

        /// <summary>A second parameter with the name of a built-in one could not be told apart in Navisworks.</summary>
        private bool IsRevits(Document doc, CodeRow row)
        {
            Element e = doc.GetElement(_onTypes ? row.TypeId : row.Instances[0]);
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
            Guid? guid = Bind(app.Application, doc, _values.Select(v => v.Key.CategoryId).ToList());
            doc.Regenerate();
            int filled = 0, kept = 0, owned = 0, refused = 0;
            foreach (var kv in _values)
            {
                foreach (ElementId id in _onTypes ? new List<ElementId> { kv.Key.TypeId } : kv.Key.Instances)
                {
                    Element e = doc.GetElement(id);
                    if (e == null) { continue; }
                    Parameter p = (guid.HasValue ? e.get_Parameter(guid.Value) : null) ?? e.LookupParameter(_parameter);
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

        /// <summary>Makes sure the parameter is there for these categories. Returns its GUID when it is a shared one we made or found.</summary>
        private Guid? Bind(Autodesk.Revit.ApplicationServices.Application app, Document doc, IList<ElementId> categories)
        {
            List<Category> wanted = categories.Select(id => Ids.Of(id)).Distinct().Select(id => Category.GetCategory(doc, ElementResolver.MakeId(id))).Where(c => c != null && c.AllowsBoundParameters).ToList();
            Definition existing;
            ElementBinding binding = MatrixCodes.Binding(doc, _parameter, out existing);
            if (binding != null)
            {
                bool added = false;
                foreach (Category c in wanted) { if (!binding.Categories.Contains(c)) { binding.Categories.Insert(c); added = true; } }
                if (added && !Put(doc, existing, binding, true)) { throw new InvalidOperationException("Revit did not accept the parameter for more categories."); }
                return null;
            }

            CategorySet set = app.Create.NewCategorySet();
            foreach (Category c in wanted) { set.Insert(c); }
            ElementBinding fresh = _onTypes ? (ElementBinding)app.Create.NewTypeBinding(set) : app.Create.NewInstanceBinding(set);

            // The definition the user's own shared parameter file or the model has wins, so that there is one GUID per name.
            ExternalDefinition own = FromCurrentFile(app);
            if (own != null)
            {
                if (!Put(doc, own, fresh, false)) { throw new InvalidOperationException("Revit did not accept the parameter '" + _parameter + "'."); }
                AllowInGroups(doc);
                return own.GUID;
            }
            SharedParameterElement known = new FilteredElementCollector(doc).OfClass(typeof(SharedParameterElement)).Cast<SharedParameterElement>()
                .FirstOrDefault(p => string.Equals(p.Name, _parameter, StringComparison.OrdinalIgnoreCase));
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
                Definition made = file.Groups.Create("BIMRadar").Definitions.Create(options);
                if (!Put(doc, made, fresh, false)) { throw new InvalidOperationException("Revit did not accept the parameter '" + _parameter + "'."); }
            }
            finally
            {
                app.SharedParametersFilename = before ?? "";
                try { File.Delete(temp); } catch (Exception) { }
            }
            AllowInGroups(doc);
            return guid;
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

        private ExternalDefinition FromCurrentFile(Autodesk.Revit.ApplicationServices.Application app)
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
                        if (string.Equals(d.Name, _parameter, StringComparison.OrdinalIgnoreCase) && MatrixCodes.IsText(d)) { return d as ExternalDefinition; }
                    }
                }
            }
            catch (Exception ex) { Logger.Error(Host.LastRoute, "Reading the shared parameter file: " + ex.Message); }
            return null;
        }

        private static bool Put(Document doc, Definition definition, ElementBinding binding, bool again)
        {
#if R24_OR_GREATER
            ForgeTypeId group = GroupTypeId.IdentityData;
#else
            BuiltInParameterGroup group = BuiltInParameterGroup.PG_IDENTITY_DATA;
#endif
            return again ? doc.ParameterBindings.ReInsert(definition, binding, group) : doc.ParameterBindings.Insert(definition, binding, group);
        }
    }
}
