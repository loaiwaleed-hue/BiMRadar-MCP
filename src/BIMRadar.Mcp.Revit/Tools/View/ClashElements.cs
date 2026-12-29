using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Revit.Tools.ViewTools
{
    /// <summary>
    /// The elements of this model that Navisworks means. Pieces that Revit draws from a type, such as the balusters of a
    /// railing, carry the id of the TYPE in the NWC (seen live, 2026-12-28): then the element at the clash is looked up. The mullions of
    /// a curtain wall even carry a hidden type per length that no element has; then the name decides.
    /// </summary>
    internal static class ClashElements
    {
        private const double NearMm = 100, ByNameMm = 3000;

        /// <summary>The box around the clash points in internal coordinates (feet), read in two ways, best first.</summary>
        internal static List<double[]> Points(Document doc, double[] min, double[] max)
        {
            var points = new List<double[]>();
            if (min == null || max == null) { return points; }
            Func<double, double> feet = ShowClashView.Feet;
            double[] given = { feet(min[0]), feet(min[1]), feet(min[2]), feet(max[0]), feet(max[1]), feet(max[2]) };
            // Navisworks files are normally exported in shared coordinates; the second reading is for internal ones.
            Transform toInternal = doc.ActiveProjectLocation.GetTotalTransform();
            points.Add(ClashBox.Transform(given, (x, y, z) =>
            {
                XYZ p = toInternal.OfPoint(new XYZ(x, y, z));
                return new[] { p.X, p.Y, p.Z };
            }));
            points.Add(given);
            return points;
        }

        /// <param name="missing">How many are not in this model.</param>
        internal static List<Element> Find(Document doc, IEnumerable<IdRef> ids, IList<double[]> points, out int missing)
        {
            var found = new List<Element>();
            var seen = new HashSet<long>();
            missing = 0;
            foreach (IdRef r in ids)
            {
                Element e = ElementResolver.Find(doc, r);
                List<Element> here = e == null ? new List<Element>() : e is ElementType ? Placed(doc, e, points) : new List<Element> { e };
                if (here.Count == 0) { missing++; }
                found.AddRange(here.Where(x => seen.Add(Ids.Of(x.Id))));
            }
            return found;
        }

        /// <summary>The elements of a type that touch the clash; for balusters the railing they stand in.</summary>
        private static List<Element> Placed(Document doc, Element type, IList<double[]> points)
        {
            bool baluster = type.Category != null && Ids.Of(type.Category.Id) == (long)BuiltInCategory.OST_StairsRailingBaluster;
            foreach (double[] p in points)
            {
                double[] box = ClashBox.Grow(p, ShowClashView.Feet(NearMm), ShowClashView.Feet(NearMm));
                var near = new BoundingBoxIntersectsFilter(new Outline(new XYZ(box[0], box[1], box[2]), new XYZ(box[3], box[4], box[5])));
                var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(near);
                List<Element> found = baluster ? all.OfClass(typeof(Railing)).ToList() : all.Where(e => e.GetTypeId() == type.Id).ToList();
                // Only close to the clash: over a larger box, equal names would mark elements that do not clash.
                if (found.Count == 0 && !baluster && type.Category != null && Enumerable.Range(0, 3).All(k => p[k + 3] - p[k] <= ShowClashView.Feet(ByNameMm)))
                {
                    found = all.Where(e => e.Category != null && e.Category.Id == type.Category.Id && e.Name == type.Name).ToList();
                }
                if (found.Count > 0) { return found; }
            }
            return new List<Element>();
        }
    }
}
