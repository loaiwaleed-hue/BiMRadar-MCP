using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Read
{
    /// <summary>Finds element instances of one category, with optional type / level / view / parameter filters, paged.</summary>
    internal sealed class QueryElements : ReadTool
    {
        internal const int DefaultLimit = 200;
        internal const int MaxLimit = 2000;
        internal const int MaxParameters = 20;

        public override string Name { get { return "query_elements"; } }

        public override string Description
        {
            get
            {
                return "Finds element instances of ONE category and returns id, uniqueId, a label and the parameters you ask for. "
                     + "category: BuiltInCategory name (OST_Walls, Walls) or display name. "
                     + "Optional filters, all combined with AND: type_id (from list_element_types), level_id (from list_levels), "
                     + "view_id (only elements visible in that view), parameter_filter {parameter, op, value} with op equals | contains | gt | lt | empty | not_empty "
                     + "(text compares ignore case; numbers use the same units as set_parameter: lengths in mm, areas in m2; gt/lt are numeric; instance parameters first, then the type's). "
                     + "parameters: names of parameters to return for each element (max " + MaxParameters + "). "
                     + "Paged: limit (default " + DefaultLimit + ", max " + MaxLimit + ") and offset; the result has total, truncated and nextOffset. "
                     + "Example: {\"category\":\"Doors\",\"level_id\":311,\"parameter_filter\":{\"parameter\":\"Fire Rating\",\"op\":\"empty\"},\"parameters\":[\"Mark\"]}. Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = new List<object> { "category" };
            var props = new Dictionary<string, object>
            {
                { "category", Schema.Str("BuiltInCategory name (OST_Doors or Doors) or the category's display name.") },
                { "type_id", Schema.IdValue("Only instances of this type (ElementId or UniqueId of the type).") },
                { "level_id", Schema.IdValue("Only elements on this level (ElementId or UniqueId of the level).") },
                { "view_id", Schema.IdValue("Only elements visible in this view (ElementId or UniqueId of the view).") },
                { "parameter_filter", new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "description", "One parameter condition: parameter name, op (equals, contains, gt, lt, empty, not_empty) and value (omit for empty / not_empty)." },
                        { "properties", new Dictionary<string, object>
                            {
                                { "parameter", Schema.Str("Parameter name as shown in Revit.") },
                                { "op", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "equals", "contains", "gt", "lt", "empty", "not_empty" } } } },
                                { "value", new Dictionary<string, object> { { "type", new List<object> { "string", "number", "boolean" } } } }
                            }
                        },
                        { "required", new List<object> { "parameter", "op" } },
                        { "additionalProperties", false }
                    }
                },
                { "parameters", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "maxItems", MaxParameters },
                        { "items", new Dictionary<string, object> { { "type", "string" } } },
                        { "description", "Parameter names to return for each element (instance first, then type)." }
                    }
                }
            };
            Schema.AddPaging(props, DefaultLimit, MaxLimit);
            return props;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            string displayName;
            BuiltInCategory bic = CategoryResolver.Resolve(doc, Arg.Text(args, "category", true), out displayName);

            // Validate everything before touching the model.
            ElementId typeId = ResolveId(doc, Arg.Id(args, "type_id", false), "type_id", false);
            ElementId levelId = ResolveId(doc, Arg.Id(args, "level_id", false), "level_id", false);
            ElementId viewId = ResolveId(doc, Arg.Id(args, "view_id", false), "view_id", true);
            object filterRaw = Arg.Get(args, "parameter_filter");
            ParamCondition condition = filterRaw == null ? null : ParamCondition.Parse(filterRaw);
            List<string> wantedParams = ParameterNames(args);
            PageWindow.Create(args, 0, DefaultLimit, MaxLimit); // limit / offset problems are reported before the scan

            FilteredElementCollector collector = viewId != null ? new FilteredElementCollector(doc, viewId) : new FilteredElementCollector(doc);
            collector = collector.OfCategory(bic).WhereElementIsNotElementType();

            bool needElements = typeId != null || levelId != null || condition != null;
            var matching = new List<long>();
            var typeCache = new Dictionary<long, Element>();
            if (!needElements)
            {
                foreach (ElementId id in collector.ToElementIds()) { matching.Add(Ids.Of(id)); }
            }
            else
            {
                long typeValue = typeId != null ? Ids.Of(typeId) : 0;
                long levelValue = levelId != null ? Ids.Of(levelId) : 0;
                foreach (Element e in collector)
                {
                    bool ok = true;
                    if (ok && typeId != null) { ok = Ids.Of(e.GetTypeId()) == typeValue; }
                    if (ok && levelId != null)
                    {
                        ElementId lv = LevelOf(e);
                        ok = lv != null && Ids.Of(lv) == levelValue;
                    }
                    if (ok && condition != null) { ok = ConditionHolds(doc, e, condition, typeCache); }
                    if (ok) { matching.Add(Ids.Of(e.Id)); }
                    else { e.Dispose(); }
                }
            }
            matching.Sort();

            PageWindow page = PageWindow.Create(args, matching.Count, DefaultLimit, MaxLimit);
            var items = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                Element e = doc.GetElement(ElementResolver.MakeId(matching[i]));
                if (e == null) { continue; }
                var d = new Dictionary<string, object>();
                d["id"] = Ids.Of(e.Id);
                d["uniqueId"] = e.UniqueId;
                d["label"] = ElementResolver.LabelOf(e);
                if (wantedParams.Count > 0)
                {
                    var values = new Dictionary<string, object>();
                    foreach (string name in wantedParams)
                    {
                        object v = ParamValue.Contract(ParamValue.Find(doc, e, name, typeCache));
                        values[name] = v is string ? TextLimit.Cap((string)v, 300) : v;
                    }
                    d["parameters"] = values;
                }
                items.Add(d);
            }

            var result = new Dictionary<string, object>();
            result["category"] = displayName;
            result["builtInCategory"] = bic.ToString();
            page.AddTo(result);
            result["elements"] = items;
            return result;
        }

        private static List<string> ParameterNames(Dictionary<string, object> args)
        {
            var names = new List<string>();
            object raw = Arg.Get(args, "parameters");
            if (raw == null) { return names; }
            var list = raw as List<object>;
            if (list == null) { throw new RpcException(ErrorCodes.InvalidParams, "'parameters' must be an array of parameter names."); }
            if (list.Count > MaxParameters) { throw new RpcException(ErrorCodes.InvalidParams, "At most " + MaxParameters + " parameters per call."); }
            foreach (object o in list)
            {
                string s = o as string;
                if (string.IsNullOrWhiteSpace(s)) { throw new RpcException(ErrorCodes.InvalidParams, "'parameters' must contain non-empty names."); }
                if (!names.Contains(s.Trim())) { names.Add(s.Trim()); }
            }
            return names;
        }

        /// <summary>Resolves an ID argument to an element of the active document; a missing element is a clear error, not an empty result.</summary>
        private static ElementId ResolveId(Document doc, IdRef? r, string argName, bool mustBeView)
        {
            if (!r.HasValue) { return null; }
            Element e = ElementResolver.Find(doc, r.Value);
            if (e == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + argName + "' " + r.Value + " was not found in the active document.");
            }
            if (mustBeView && !(e is View))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + argName + "' " + r.Value + " is not a view.");
            }
            return e.Id;
        }

        /// <summary>The level an element sits on: its LevelId, else the usual level parameters.</summary>
        internal static ElementId LevelOf(Element e)
        {
            ElementId id = e.LevelId;
            if (Ids.IsSet(id)) { return id; }
            BuiltInParameter[] candidates =
            {
                BuiltInParameter.FAMILY_LEVEL_PARAM, BuiltInParameter.SCHEDULE_LEVEL_PARAM, BuiltInParameter.WALL_BASE_CONSTRAINT
            };
            foreach (BuiltInParameter bip in candidates)
            {
                Parameter p = e.get_Parameter(bip);
                if (p != null && p.StorageType == StorageType.ElementId && Ids.IsSet(p.AsElementId())) { return p.AsElementId(); }
            }
            return null;
        }

        private static bool ConditionHolds(Document doc, Element e, ParamCondition condition, Dictionary<long, Element> typeCache)
        {
            Parameter p = ParamValue.Find(doc, e, condition.Parameter, typeCache);
            if (condition.Matches(ParamValue.Contract(p))) { return true; }
            // Enumerated integer parameters show a text in Revit ("Bearing"); let equals / contains match what the user sees.
            if (p != null && p.StorageType != StorageType.String
                && (condition.Op == FilterOp.EqualTo || condition.Op == FilterOp.Contains))
            {
                string shown = ParamValue.Display(p);
                return shown != null && condition.Matches(shown);
            }
            return false;
        }
    }

    /// <summary>One element in full: category, type, level, location, bounding box and all parameters.</summary>
    internal sealed class GetElement : ReadTool
    {
        internal const int MaxParametersPerKind = 400;
        internal const int MaxValueLength = 300;

        public override string Name { get { return "get_element"; } }

        public override string Description
        {
            get
            {
                return "Returns one element by ID (ElementId integer or UniqueId): category, family and type, level, location summary in mm, "
                     + "bounding box in mm (model coordinates) and ALL instance and type parameters as the display strings Revit shows "
                     + "(values longer than " + MaxValueLength + " characters are cut; at most " + MaxParametersPerKind + " parameters per kind, 'truncated' says if some were left out). Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = new List<object> { "element" };
            return new Dictionary<string, object> { { "element", Schema.IdValue("ElementId integer or UniqueId string of the element.") } };
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            IdRef r = Arg.Id(args, "element", true).Value;
            Element e = ElementResolver.Find(doc, r);
            if (e == null)
            {
                throw new ToolException(ErrorCodes.ToolFailed, "Element " + r + " was not found in the active document (wrong ID, deleted, or another document).");
            }

            var d = new Dictionary<string, object>();
            d["id"] = Ids.Of(e.Id);
            d["uniqueId"] = e.UniqueId;
            d["isType"] = e is ElementType;
            d["category"] = e.Category != null ? e.Category.Name : null;
            d["name"] = e.Name;

            ElementType type = e as ElementType;
            if (type == null)
            {
                ElementId tid = e.GetTypeId();
                if (Ids.IsSet(tid)) { type = doc.GetElement(tid) as ElementType; }
            }
            d["family"] = type != null ? type.FamilyName : null;
            d["type"] = type != null ? type.Name : null;
            d["typeId"] = type != null && !(e is ElementType) ? (object)Ids.Of(type.Id) : null;

            ElementId lvId = QueryElements.LevelOf(e);
            Level level = lvId != null ? doc.GetElement(lvId) as Level : null;
            d["level"] = level != null ? level.Name : null;
            d["levelId"] = level != null ? (object)Ids.Of(level.Id) : null;

            d["location"] = LocationSummary(e);
            d["boundingBox"] = Box(e);

            bool cutInstance = false, cutType = false;
            d["instanceParameters"] = e is ElementType ? new List<object>() : Parameters(e, out cutInstance);
            d["typeParameters"] = type != null ? Parameters(type, out cutType) : new List<object>();
            d["truncated"] = cutInstance || cutType;
            return d;
        }

        private static List<object> Parameters(Element e, out bool cut)
        {
            var rows = new List<KeyValuePair<string, Dictionary<string, object>>>();
            foreach (Parameter p in e.Parameters)
            {
                string name = p.Definition != null ? p.Definition.Name : null;
                if (string.IsNullOrEmpty(name)) { continue; }
                var row = new Dictionary<string, object>();
                row["name"] = name;
                row["value"] = TextLimit.Cap(ParamValue.Display(p), MaxValueLength);
                row["readOnly"] = p.IsReadOnly;
                rows.Add(new KeyValuePair<string, Dictionary<string, object>>(name, row));
            }
            rows.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
            cut = rows.Count > MaxParametersPerKind;
            var list = new List<object>();
            for (int i = 0; i < rows.Count && i < MaxParametersPerKind; i++) { list.Add(rows[i].Value); }
            return list;
        }

        private static Dictionary<string, object> LocationSummary(Element e)
        {
            var d = new Dictionary<string, object>();
            Location loc = e.Location;
            var point = loc as LocationPoint;
            var curve = loc as LocationCurve;
            if (point != null)
            {
                d["kind"] = "point";
                d["pointMm"] = Metric.PointMm(point.Point);
            }
            else if (curve != null && curve.Curve != null)
            {
                d["kind"] = "curve";
                d["startMm"] = Metric.PointMm(curve.Curve.GetEndPoint(0));
                d["endMm"] = Metric.PointMm(curve.Curve.GetEndPoint(1));
                d["lengthMm"] = Metric.Mm(curve.Curve.Length);
            }
            else
            {
                d["kind"] = "none";
            }
            return d;
        }

        private static Dictionary<string, object> Box(Element e)
        {
            BoundingBoxXYZ box = null;
            try { box = e.get_BoundingBox(null); } catch (Exception) { }
            if (box == null) { return null; }
            return new Dictionary<string, object> { { "minMm", Metric.PointMm(box.Min) }, { "maxMm", Metric.PointMm(box.Max) } };
        }
    }
}
