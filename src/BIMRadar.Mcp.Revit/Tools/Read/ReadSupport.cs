using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Read
{
    /// <summary>Reading and checking tool arguments. Every problem is an InvalidParams error the AI can act on.</summary>
    internal static class Arg
    {
        internal static object Get(Dictionary<string, object> args, string key)
        {
            object v;
            return args != null && args.TryGetValue(key, out v) ? v : null;
        }

        internal static string Text(Dictionary<string, object> args, string key, bool required)
        {
            object v = Get(args, key);
            if (v == null)
            {
                if (required) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is required."); }
                return null;
            }
            string s = v as string;
            if (s == null || s.Trim().Length == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' must be a non-empty string.");
            }
            return s.Trim();
        }

        internal static bool Flag(Dictionary<string, object> args, string key, bool defaultValue)
        {
            object v = Get(args, key);
            if (v == null) { return defaultValue; }
            if (v is bool) { return (bool)v; }
            throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' must be true or false.");
        }

        internal static int WholeNumber(Dictionary<string, object> args, string key, int defaultValue, int min, int max)
        {
            object v = Get(args, key);
            if (v == null) { return defaultValue; }
            long n;
            if (v is long) { n = (long)v; }
            else if (v is double && Math.Abs((double)v - Math.Round((double)v)) < 1e-9) { n = (long)Math.Round((double)v); }
            else { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' must be a whole number."); }
            if (n < min || n > max)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' must be between " + min + " and " + max + " (got " + n + ").");
            }
            return (int)n;
        }

        /// <summary>Refuses unknown argument names (a typo must never be silently ignored).</summary>
        internal static void Only(Dictionary<string, object> args, ICollection<string> allowed)
        {
            if (args == null) { return; }
            foreach (string key in args.Keys)
            {
                if (!allowed.Contains(key))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown argument '" + key + "'. Expected: " + string.Join(", ", new List<string>(allowed).ToArray()) + ".");
                }
            }
        }

        /// <summary>A required or optional single element reference (ElementId integer or UniqueId string).</summary>
        internal static IdRef? Id(Dictionary<string, object> args, string key, bool required)
        {
            object v = Get(args, key);
            if (v == null)
            {
                if (required) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is required: an ElementId integer or a UniqueId string."); }
                return null;
            }
            return IdRef.Parse(v);
        }
    }

    /// <summary>Small JSON-schema builders so every tool describes its arguments the same way.</summary>
    internal static class Schema
    {
        internal static Dictionary<string, object> Str(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        internal static Dictionary<string, object> Int(string description, int? min = null, int? max = null, int? def = null)
        {
            var d = new Dictionary<string, object> { { "type", "integer" }, { "description", description } };
            if (min.HasValue) { d["minimum"] = min.Value; }
            if (max.HasValue) { d["maximum"] = max.Value; }
            if (def.HasValue) { d["default"] = def.Value; }
            return d;
        }

        internal static Dictionary<string, object> Bool(string description, bool def)
        {
            return new Dictionary<string, object> { { "type", "boolean" }, { "description", description }, { "default", def } };
        }

        /// <summary>An ElementId integer or UniqueId string.</summary>
        internal static Dictionary<string, object> IdValue(string description)
        {
            return new Dictionary<string, object> { { "type", new List<object> { "integer", "string" } }, { "description", description } };
        }

        internal static Dictionary<string, object> IdList(string description, int max)
        {
            return new Dictionary<string, object>
            {
                { "type", "array" }, { "minItems", 1 }, { "maxItems", max },
                { "items", new Dictionary<string, object> { { "type", new List<object> { "integer", "string" } } } },
                { "description", description }
            };
        }

        internal static void AddPaging(Dictionary<string, object> props, int defaultLimit, int maxLimit)
        {
            props["limit"] = Int("Page size (default " + defaultLimit + ", max " + maxLimit + ").", 1, maxLimit, defaultLimit);
            props["offset"] = Int("Items to skip, for the next page (use nextOffset from the previous result).", 0, null, 0);
        }

        internal static Dictionary<string, object> Object(Dictionary<string, object> props, List<object> required)
        {
            var schema = new Dictionary<string, object> { { "type", "object" }, { "properties", props } };
            if (required != null && required.Count > 0) { schema["required"] = required; }
            schema["additionalProperties"] = false;
            return schema;
        }
    }

    /// <summary>Revit stores lengths in feet and areas in square feet; tools talk millimetres and square metres.</summary>
    internal static class Metric
    {
        internal static double Mm(double feet)
        {
            return Math.Round(UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters), 2);
        }

        internal static double M2(double squareFeet)
        {
            return Math.Round(UnitUtils.ConvertFromInternalUnits(squareFeet, UnitTypeId.SquareMeters), 3);
        }

        internal static Dictionary<string, object> PointMm(XYZ p)
        {
            return new Dictionary<string, object> { { "x", Mm(p.X) }, { "y", Mm(p.Y) }, { "z", Mm(p.Z) } };
        }
    }

    /// <summary>ElementId conversions guarded for the 32-bit (2022-2023) and 64-bit (2024+) id types live in ElementResolver; these are the read-side shortcuts.</summary>
    internal static class Ids
    {
        internal static long Of(ElementId id) { return ElementResolver.ValueOf(id); }

        internal static bool IsSet(ElementId id) { return id != null && Of(id) != -1; }

        internal static object OfOrNull(ElementId id) { return IsSet(id) ? (object)Of(id) : null; }
    }

    /// <summary>Maps the category text the AI gives (enum name or display name) to a category of the active document.</summary>
    internal static class CategoryResolver
    {
        internal static BuiltInCategory Resolve(Document doc, string text, out string displayName)
        {
            displayName = null;
            foreach (string candidate in CategoryNames.EnumCandidates(text))
            {
                BuiltInCategory bic;
                if (!Enum.TryParse<BuiltInCategory>(candidate, true, out bic)) { continue; }
                if (!Enum.IsDefined(typeof(BuiltInCategory), bic)) { continue; }
                Category c = TryGet(doc, bic);
                if (c != null) { displayName = c.Name; return bic; }
            }

            string wanted = (text ?? "").Trim();
            foreach (Category c in doc.Settings.Categories)
            {
                if (string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    BuiltInCategory fromId;
                    if (TryBuiltIn(c, out fromId)) { displayName = c.Name; return fromId; }
                }
            }

            throw new RpcException(ErrorCodes.InvalidParams, "Unknown category '" + text
                + "'. Use a BuiltInCategory name such as OST_Walls (or Walls) or the category's display name; list_categories shows what this model has.");
        }

        /// <summary>Built-in categories have negative ids that equal the BuiltInCategory value (valid in every Revit year).</summary>
        internal static bool TryBuiltIn(Category c, out BuiltInCategory bic)
        {
            bic = BuiltInCategory.INVALID;
            long v = Ids.Of(c.Id);
            if (v < int.MinValue || v > int.MaxValue) { return false; }
            bic = (BuiltInCategory)(int)v;
            return Enum.IsDefined(typeof(BuiltInCategory), bic);
        }

        private static Category TryGet(Document doc, BuiltInCategory bic)
        {
            try { return doc.Settings.Categories.get_Item(bic); }
            catch (Exception) { return null; }
        }
    }

    /// <summary>Parameter values for the AI: contract values (mm, m2, true/false) for filtering, display strings for reading.</summary>
    internal static class ParamValue
    {
        /// <summary>The value as set_parameter would expect it (lengths in mm). Null when the parameter has no value.</summary>
        internal static object Contract(Parameter p)
        {
            if (p == null || !p.HasValue) { return null; }
            if (p.StorageType == StorageType.ElementId) { return p.AsValueString(); }
            return ParameterValues.Read(p);
        }

        /// <summary>What Revit shows in the Properties palette (project units), as text.</summary>
        internal static string Display(Parameter p)
        {
            if (p == null || !p.HasValue) { return null; }
            string s = null;
            try { s = p.AsValueString(); } catch (Exception) { }
            if (string.IsNullOrEmpty(s))
            {
                switch (p.StorageType)
                {
                    case StorageType.String: s = p.AsString(); break;
                    case StorageType.Integer: s = p.AsInteger().ToString(CultureInfo.InvariantCulture); break;
                    case StorageType.Double: s = p.AsDouble().ToString("R", CultureInfo.InvariantCulture); break;
                    case StorageType.ElementId: s = Ids.Of(p.AsElementId()).ToString(CultureInfo.InvariantCulture); break;
                }
            }
            return s;
        }

        /// <summary>Instance parameter first, then the same name on the element's type.</summary>
        internal static Parameter Find(Document doc, Element e, string name, Dictionary<long, Element> typeCache)
        {
            Parameter p = e.LookupParameter(name);
            if (p != null) { return p; }
            ElementId tid = e.GetTypeId();
            if (!Ids.IsSet(tid)) { return null; }
            long key = Ids.Of(tid);
            Element type;
            if (!typeCache.TryGetValue(key, out type))
            {
                type = doc.GetElement(tid);
                typeCache[key] = type;
            }
            return type == null ? null : type.LookupParameter(name);
        }
    }

    /// <summary>The shape of every list result: items for one page plus total / truncated / nextOffset.</summary>
    internal static class Listing
    {
        internal static Dictionary<string, object> Page(string key, IList<object> all, Dictionary<string, object> args, int defaultLimit, int maxLimit, Dictionary<string, object> extra = null)
        {
            PageWindow page = PageWindow.Create(args, all.Count, defaultLimit, maxLimit);
            var items = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++) { items.Add(all[i]); }
            var result = new Dictionary<string, object>();
            if (extra != null) { foreach (var kv in extra) { result[kv.Key] = kv.Value; } }
            page.AddTo(result);
            result[key] = items;
            return result;
        }
    }

    /// <summary>Base of the tools that only read. They never open a transaction and never change the model.</summary>
    internal abstract class ReadTool : ITool
    {
        public abstract string Name { get; }
        public abstract string Description { get; }
        public virtual bool ReadOnly { get { return true; } }
        public PermissionLevel Level { get { return PermissionLevel.Read; } }
        public bool Irreversible { get { return false; } }

        /// <summary>The tool's arguments as JSON-schema properties.</summary>
        protected abstract Dictionary<string, object> Properties(out List<object> required);

        public Dictionary<string, object> InputSchema
        {
            get
            {
                List<object> required;
                Dictionary<string, object> props = Properties(out required);
                return Schema.Object(props, required);
            }
        }

        protected abstract object Execute(UIApplication app, Document doc, Dictionary<string, object> args);

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            UIDocument uidoc = app.ActiveUIDocument;
            if (uidoc == null)
            {
                throw new ToolException(ErrorCodes.NoDocument, "No document is open in Revit. Open a project and try again.");
            }
            List<object> required;
            Arg.Only(arguments, Properties(out required).Keys);
            return Execute(app, uidoc.Document, arguments ?? new Dictionary<string, object>());
        }
    }
}
