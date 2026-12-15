using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Modify;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.CreateTools
{
    /// <summary>Small helpers shared by the create tools. Lengths arrive in millimetres and leave as feet (Revit's internal unit).</summary>
    internal static class CreateHelp
    {
        internal static double Ft(double mm) { return UnitMath.MmToFeet(mm); }

        internal static XYZ Xyz(Pt p, double zFeet) { return new XYZ(Ft(p.X), Ft(p.Y), zFeet); }

        internal static Dictionary<string, object> Dict(params object[] keyValues)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < keyValues.Length; i += 2) { d[(string)keyValues[i]] = keyValues[i + 1]; }
            return d;
        }

        internal static object Mm(double feet) { return Math.Round(UnitMath.FeetToMm(feet), 2); }

        internal static string NameOf(Element e)
        {
            try { return e.Name; } catch (Exception) { return null; }
        }

        /// <summary>The level named by <paramref name="key"/> (an ElementId or UniqueId). Null when it is optional and not given.</summary>
        internal static Level LevelArg(Document doc, Dictionary<string, object> args, string key, bool required)
        {
            IdRef? r = Arg.Id(args, key, required);
            if (!r.HasValue) { return null; }
            Level lv = ElementResolver.Find(doc, r.Value) as Level;
            if (lv == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' " + r.Value + " is not a level of the active document. list_levels shows the level ids.");
            }
            return lv;
        }

        /// <summary>An element of class T given by id; null when the argument is absent; an InvalidParams error when it is something else.</summary>
        internal static T Optional<T>(Document doc, Dictionary<string, object> args, string key, string what) where T : Element
        {
            IdRef? r = Arg.Id(args, key, false);
            if (!r.HasValue) { return null; }
            T e = ElementResolver.Find(doc, r.Value) as T;
            if (e == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' " + r.Value + " is not " + what + " of the active document. Use the list tools to get ids.");
            }
            return e;
        }

        internal static T Required<T>(Document doc, Dictionary<string, object> args, string key, string what) where T : Element
        {
            if (Arg.Get(args, key) == null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is required: the id of " + what + "."); }
            return Optional<T>(doc, args, key, what);
        }

        /// <summary>The document's default type of a group (walls, floors ...), or the first type of that class when no default is set; null when there is none.</summary>
        internal static T DefaultType<T>(Document doc, ElementTypeGroup group) where T : ElementType
        {
            ElementId id = doc.GetDefaultElementTypeId(group);
            T t = Ids.IsSet(id) ? doc.GetElement(id) as T : null;
            if (t != null) { return t; }
            return new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<T>().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }

        /// <summary>The default family type of a category (columns, title blocks ...), or null.</summary>
        internal static FamilySymbol DefaultSymbol(Document doc, BuiltInCategory category)
        {
            ElementId id = doc.GetDefaultFamilyTypeId(new ElementId(category));
            return Ids.IsSet(id) ? doc.GetElement(id) as FamilySymbol : null;
        }

        internal static bool IsCategory(Element e, BuiltInCategory bic)
        {
            return e.Category != null && Ids.Of(e.Category.Id) == (long)(int)bic;
        }

        internal static void EnsureActive(Document doc, FamilySymbol symbol)
        {
            if (!symbol.IsActive)
            {
                symbol.Activate();
                doc.Regenerate();
            }
        }

        internal static string TypeLabel(ElementType t)
        {
            var sym = t as FamilySymbol;
            return sym != null ? sym.FamilyName + " : " + t.Name : t.Name;
        }

        /// <summary>A name from the arguments, cleaned with the same rules as rename_element. Null when not given.</summary>
        internal static string OptionalName(Dictionary<string, object> args, string key)
        {
            object raw = Arg.Get(args, key);
            if (raw == null) { return null; }
            string problem;
            string name = NameRules.Clean(raw, out problem);
            if (name == null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "': " + problem + "."); }
            return name;
        }

        internal static string RequiredName(Dictionary<string, object> args, string key)
        {
            string name = OptionalName(args, key);
            if (name == null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is required."); }
            return name;
        }

        /// <summary>Records an error on the item (blocks applying) or a warning, depending on how the name clashes with the ones in use.</summary>
        internal static void CheckNameFree(Plan plan, PlanItem item, IEnumerable<string> existing, string name, string what)
        {
            switch (NameClashes.Check(existing, name))
            {
                case NameClash.Exact:
                    item.Error = "A " + what + " named '" + name + "' already exists. Choose another name.";
                    break;
                case NameClash.CaseOnly:
                    plan.Warnings.Add("Another " + what + " has the same name except for letter case; Revit may refuse the name. If it does, the whole call is rolled back.");
                    break;
            }
        }

        internal static Plan NewPlan(string label, object after, object state)
        {
            var plan = new Plan();
            plan.Items.Add(new PlanItem { Label = label, Before = null, After = after, State = state });
            plan.State = state;
            return plan;
        }

        internal static Dictionary<string, object> Describe(Element e)
        {
            var d = new Dictionary<string, object>();
            d["elementId"] = Ids.Of(e.Id);
            d["uniqueId"] = e.UniqueId;
            if (e.Category != null) { d["category"] = e.Category.Name; }
            string n = NameOf(e);
            if (!string.IsNullOrEmpty(n)) { d["name"] = n; }
            return d;
        }

        /// <summary>The standard create result: every new element with its ids (bounded), and the first one's ids at the top level for convenience.</summary>
        internal static Dictionary<string, object> Result(IList<Element> created, Dictionary<string, object> extra)
        {
            var result = new Dictionary<string, object>();
            var list = new List<object>();
            foreach (Element e in created)
            {
                if (list.Count >= IdList.MaxInResult) { result["createdTruncated"] = true; break; }
                list.Add(Describe(e));
            }
            result["createdCount"] = created.Count;
            result["created"] = list;
            if (created.Count == 1)
            {
                result["elementId"] = Ids.Of(created[0].Id);
                result["uniqueId"] = created[0].UniqueId;
            }
            if (extra != null) { foreach (var kv in extra) { result[kv.Key] = kv.Value; } }
            return result;
        }

        internal static bool SetParam(Element e, BuiltInParameter bip, double value)
        {
            Parameter p = e.get_Parameter(bip);
            return p != null && !p.IsReadOnly && p.Set(value);
        }

        internal static bool SetParam(Element e, BuiltInParameter bip, ElementId value)
        {
            Parameter p = e.get_Parameter(bip);
            return p != null && !p.IsReadOnly && p.Set(value);
        }

        internal static bool SetParam(Element e, BuiltInParameter bip, int value)
        {
            Parameter p = e.get_Parameter(bip);
            return p != null && !p.IsReadOnly && p.Set(value);
        }

        /// <summary>Sets a parameter and fails the whole call (rollback) with a clear message when Revit refuses it.</summary>
        internal static void MustSet(Element e, BuiltInParameter bip, double value, string what)
        {
            if (!SetParam(e, bip, value)) { throw new RpcException(ErrorCodes.ToolFailed, "Revit would not accept " + what + " on the new element."); }
        }

        internal static void MustSet(Element e, BuiltInParameter bip, ElementId value, string what)
        {
            if (!SetParam(e, bip, value)) { throw new RpcException(ErrorCodes.ToolFailed, "Revit would not accept " + what + " on the new element."); }
        }

        /// <summary>The bounding box of an element in model coordinates as min and max in mm; null when it has none.</summary>
        internal static KeyValuePair<Vec3, Vec3>? BoxMm(Element e)
        {
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            if (bb == null) { return null; }
            return new KeyValuePair<Vec3, Vec3>(Modify.Units.ToVec(bb.Min), Modify.Units.ToVec(bb.Max));
        }

        /// <summary>The view family types of one family, by name.</summary>
        internal static List<ViewFamilyType> ViewTypes(Document doc, ViewFamily family)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .Where(t => t.ViewFamily == family).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The given view family type (checked to be of one of the families) or the first one of the preferred family.</summary>
        internal static ViewFamilyType PickViewType(Document doc, Dictionary<string, object> args, string key, ViewFamily preferred, ICollection<ViewFamily> allowed, string what)
        {
            ViewFamilyType given = Optional<ViewFamilyType>(doc, args, key, "a view family type");
            if (given != null)
            {
                if (!allowed.Contains(given.ViewFamily))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is a " + given.ViewFamily + " view type; " + what + " needs one of: " + string.Join(", ", allowed.Select(a => a.ToString()).ToArray()) + ".");
                }
                return given;
            }
            ViewFamilyType found = ViewTypes(doc, preferred).FirstOrDefault();
            if (found == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "The model has no " + preferred + " view type. Pass '" + key + "' (list_element_types with category OST_Views may help) or add one in Revit.");
            }
            return found;
        }

        /// <summary>Names of the views of one view type (templates excluded).</summary>
        internal static List<string> ViewNames(Document doc, ViewType type)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => !v.IsTemplate && v.ViewType == type).Select(v => v.Name).ToList();
        }
    }

    /// <summary>Base of the create tools: an unknown argument is an error, and each tool derives its argument list from its schema.</summary>
    internal abstract class CreateTool : WriteTool
    {
        protected void CheckArgs(Dictionary<string, object> args)
        {
            List<object> required;
            Arg.Only(args, ArgumentProperties(out required).Keys);
        }
    }
}
