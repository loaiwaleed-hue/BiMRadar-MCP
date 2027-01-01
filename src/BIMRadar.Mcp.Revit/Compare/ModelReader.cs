using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Shared.Compare;

namespace BIMRadar.Mcp.Revit.Compare
{
    /// <summary>Reads the model elements of a document. Changes nothing.</summary>
    internal static class ModelReader
    {
        internal const string GhostId = "BIMRadar.Compare";
        private const double Mm = 304.8;

        internal static bool IsGhost(Element e)
        {
            var shape = e as DirectShape;
            return shape != null && shape.ApplicationId == GhostId;
        }

        /// <summary>The element ids by unique id come along, for the view and the ghosts.</summary>
        internal static ModelState Read(Document doc, Dictionary<string, ElementId> ids)
        {
            var state = new ModelState { Title = doc.Title, Time = DateTime.Now };
            foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                Category c = e.Category;
                if (c == null || c.CategoryType != CategoryType.Model || e is View || e is RevitLinkInstance || IsGhost(e)) { continue; }
                BoundingBoxXYZ box = e.get_BoundingBox(null);
                if (box == null) { continue; }
                var item = new ElementState { Uid = e.UniqueId, Id = Ids.Of(e.Id), Category = c.Name, Name = e.Name ?? "" };
                item.Box = new[] { box.Min.X * Mm, box.Min.Y * Mm, box.Min.Z * Mm, box.Max.X * Mm, box.Max.Y * Mm, box.Max.Z * Mm };
                Element type = doc.GetElement(e.GetTypeId());
                item.Type = type == null ? "" : type.Name;
                foreach (Parameter p in e.Parameters)
                {
                    // Read-only ones (area, volume) follow the geometry, which is compared on its own.
                    if (p == null || p.IsReadOnly || p.Definition == null) { continue; }
                    string value = Value(doc, p);
                    if (!string.IsNullOrEmpty(value)) { item.Parameters[p.Definition.Name] = value; }
                }
                state.Add(item);
                if (ids != null) { ids[e.UniqueId] = e.Id; }
            }
            return state;
        }

        private static string Value(Document doc, Parameter p)
        {
            switch (p.StorageType)
            {
                case StorageType.String: return p.AsString();
                case StorageType.Integer: return p.HasValue ? p.AsInteger().ToString(CultureInfo.InvariantCulture) : null;
                case StorageType.Double: return p.HasValue ? Math.Round(p.AsDouble(), 4).ToString(CultureInfo.InvariantCulture) : null;
                case StorageType.ElementId:
                    Element named = doc.GetElement(p.AsElementId());
                    return named == null ? null : named.Name;
                default: return null;
            }
        }
    }
}
