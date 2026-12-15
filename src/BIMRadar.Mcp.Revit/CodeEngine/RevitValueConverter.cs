using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Tools.Write;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>Makes common Revit objects JSON-friendly when a script returns or prints them.</summary>
    internal sealed class RevitValueConverter : IValueConverter
    {
        internal static readonly RevitValueConverter Instance = new RevitValueConverter();

        public bool TryConvert(object value, out object converted)
        {
            converted = null;

            var id = value as ElementId;
            if (id != null) { converted = ElementResolver.ValueOf(id); return true; }

            var element = value as Element;
            if (element != null)
            {
                var d = new Dictionary<string, object>();
                d["elementId"] = ElementResolver.ValueOf(element.Id);
                d["uniqueId"] = element.UniqueId;
                try { d["name"] = element.Name; } catch (Exception) { /* some elements refuse Name */ }
                try { if (element.Category != null) { d["category"] = element.Category.Name; } } catch (Exception) { }
                converted = d;
                return true;
            }

            var xyz = value as XYZ;
            if (xyz != null)
            {
                converted = new Dictionary<string, object> { { "x", xyz.X }, { "y", xyz.Y }, { "z", xyz.Z } };
                return true;
            }

            var uv = value as UV;
            if (uv != null)
            {
                converted = new Dictionary<string, object> { { "u", uv.U }, { "v", uv.V } };
                return true;
            }

            var category = value as Category;
            if (category != null) { converted = category.Name; return true; }

            var document = value as Document;
            if (document != null) { converted = document.Title; return true; }

            return false;
        }
    }
}
