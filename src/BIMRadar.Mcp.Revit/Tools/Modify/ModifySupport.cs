using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>Millimetres at the tool boundary, feet inside Revit.</summary>
    internal static class Units
    {
        internal static double ToFeet(double mm) { return UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters); }
        internal static double ToMm(double feet) { return UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters); }
        internal static XYZ ToXyz(Vec3 mm) { return new XYZ(ToFeet(mm.X), ToFeet(mm.Y), ToFeet(mm.Z)); }
        internal static Vec3 ToVec(XYZ p) { return new Vec3(ToMm(p.X), ToMm(p.Y), ToMm(p.Z)); }
    }

    /// <summary>What the move / rotate / mirror / copy tools know about the elements they were given.</summary>
    internal static class ModifyTargets
    {
        /// <summary>
        /// Resolves the ids into plan items. Missing ids, types, views and (when <paramref name="mustBeUnpinned"/>) pinned elements
        /// become item errors, so the plan refuses to apply. The same element given twice (by ElementId and by UniqueId) is used once.
        /// </summary>
        internal static List<KeyValuePair<PlanItem, Element>> Resolve(Document doc, Plan plan, IList<IdRef> refs, bool mustBeUnpinned, string action)
        {
            var found = new List<KeyValuePair<PlanItem, Element>>();
            var seen = new HashSet<long>();
            foreach (IdRef r in refs)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r)); continue; }
                long id = ElementResolver.ValueOf(e.Id);
                if (!seen.Add(id)) { continue; }

                var item = new PlanItem { UniqueId = e.UniqueId, ElementId = id, Label = ElementResolver.LabelOf(e) };
                plan.Items.Add(item);
                if (e is ElementType) { item.Error = "This is a type, not a placed element; it cannot be " + action + "."; continue; }
                if (e is View) { item.Error = "Views cannot be " + action + " with this tool."; continue; }
                if (mustBeUnpinned && e.Pinned) { item.Error = "The element is pinned; unpin it in Revit first (pinned elements cannot be " + action + ")."; continue; }
                found.Add(new KeyValuePair<PlanItem, Element>(item, e));
            }
            return found;
        }

        /// <summary>A reference point of the element in mm: its location point, the middle of its location curve, or the centre of its bounding box. Null when it has none.</summary>
        internal static Vec3? Position(Element e)
        {
            try
            {
                Location loc = e.Location;
                var lp = loc as LocationPoint;
                if (lp != null) { return Units.ToVec(lp.Point); }
                var lc = loc as LocationCurve;
                if (lc != null && lc.Curve != null) { return Units.ToVec(lc.Curve.Evaluate(0.5, true)); }
            }
            catch (Exception) { /* fall through to the bounding box */ }
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            if (bb == null) { return null; }
            return Units.ToVec((bb.Min + bb.Max) * 0.5);
        }

        internal static object PositionOrNull(Vec3? p) { return p.HasValue ? p.Value.ToDict() : null; }

        internal static List<ElementId> IdsOf(IEnumerable<KeyValuePair<PlanItem, Element>> found)
        {
            var ids = new List<ElementId>();
            foreach (var kv in found) { ids.Add(kv.Value.Id); }
            return ids;
        }

        internal static Dictionary<string, object> VectorSchema(string description)
        {
            var axis = new Dictionary<string, object> { { "type", "number" } };
            return new Dictionary<string, object>
            {
                { "type", "object" },
                { "description", description },
                { "properties", new Dictionary<string, object> { { "x", axis }, { "y", axis }, { "z", axis } } },
                { "additionalProperties", false }
            };
        }

        /// <summary>The element list shared by all these tools (1..MaxElements ids).</summary>
        internal static List<IdRef> ParseElements(Dictionary<string, object> args)
        {
            return IdRef.ParseList(Arg.Get(args, "elements"), ModifyLimits.MaxElements);
        }

        internal static Dictionary<string, object> ElementsSchema()
        {
            return Schema.IdList("Element IDs: ElementId integers or UniqueId strings. Never names.", ModifyLimits.MaxElements);
        }
    }
}
