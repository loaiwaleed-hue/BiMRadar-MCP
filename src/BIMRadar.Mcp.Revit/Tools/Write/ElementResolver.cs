using Autodesk.Revit.DB;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Write
{
    /// <summary>Turns an ID the AI gave (UniqueId or ElementId) into an element of the active document. IDs only, never names.</summary>
    internal static class ElementResolver
    {
        internal static long ValueOf(ElementId id)
        {
#if R24_OR_GREATER
            return id.Value;               // 64-bit from Revit 2024
#else
            return id.IntegerValue;        // 32-bit before 2024
#endif
        }

        internal static ElementId MakeId(long value)
        {
#if R24_OR_GREATER
            return new ElementId(value);
#else
            if (value > int.MaxValue) { return null; } // cannot exist in a 32-bit-id Revit
            return new ElementId((int)value);
#endif
        }

        /// <summary>Null when the element does not exist (missing, deleted, wrong document).</summary>
        internal static Element Find(Document doc, IdRef r)
        {
            if (r.IsUnique) { return doc.GetElement(r.UniqueId); }
            ElementId id = MakeId(r.ElementId);
            return id == null ? null : doc.GetElement(id);
        }

        internal static PlanItem NotFound(IdRef r)
        {
            return new PlanItem
            {
                UniqueId = r.IsUnique ? r.UniqueId : null,
                ElementId = r.IsUnique ? 0 : r.ElementId,
                Error = "Element " + r + " was not found in the active document (wrong ID, deleted, or another document)."
            };
        }

        internal static string LabelOf(Element e)
        {
            string cat = e.Category != null ? e.Category.Name : "(no category)";
            return cat + ": " + e.Name;
        }
    }
}
