using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Shared.Compare;

namespace BIMRadar.Mcp.Revit.Compare
{
    /// <summary>
    /// The 'BIMRadar Compare' 3D view: everything faint, added blue, changed orange, and a red see-through copy of each
    /// deleted element. No element of the model is edited; the copies are removed by <see cref="Clear"/>.
    /// </summary>
    internal static class CompareView
    {
        internal const string ViewName = "BIMRadar Compare";

        /// <summary>One undo step. Returns, by unique id, what to show for each change.</summary>
        internal static Dictionary<string, ElementId> Make(UIDocument ui, IList<ElementChange> changes,
            Dictionary<string, ElementId> now, Document old, bool ghosts)
        {
            Document doc = ui.Document;
            var shown = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            View3D view;
            using (var t = new Transaction(doc, "BIMRadar compare"))
            {
                t.Start();
                RemoveGhosts(doc);
                view = Find(doc);
                if (view == null)
                {
                    ViewFamilyType type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                        .First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                    view = View3D.CreateIsometric(doc, type.Id);
                    view.Name = ViewName;
                    view.DisplayStyle = DisplayStyle.ShadingWithEdges;
                    view.DetailLevel = ViewDetailLevel.Fine;
                }
                ElementId solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                    .Where(f => f.GetFillPattern().IsSolidFill).Select(f => f.Id).FirstOrDefault() ?? ElementId.InvalidElementId;
                Reset(doc, view);
                var faint = new OverrideGraphicSettings();
                faint.SetHalftone(true);
                faint.SetSurfaceTransparency(80);
                foreach (Category c in doc.Settings.Categories)
                {
                    try { view.SetCategoryOverrides(c.Id, faint); }
                    catch (Autodesk.Revit.Exceptions.ApplicationException) { } // some categories take no overrides
                }
                OverrideGraphicSettings blue = Paint(solid, new Color(0, 110, 255), 0);
                OverrideGraphicSettings orange = Paint(solid, new Color(255, 140, 0), 0);
                OverrideGraphicSettings red = Paint(solid, new Color(230, 20, 40), 55);
                foreach (ElementChange c in changes)
                {
                    ElementId id;
                    if (c.Kind == ChangeKind.Deleted)
                    {
                        if (!ghosts) { continue; }
                        id = Ghost(doc, old, c.Element);
                        if (id == null) { continue; }
                        view.SetElementOverrides(id, red);
                    }
                    else
                    {
                        if (!now.TryGetValue(c.Element.Uid, out id)) { continue; }
                        view.SetElementOverrides(id, c.Kind == ChangeKind.Added ? blue : orange);
                    }
                    shown[c.Element.Uid] = id;
                }
                t.Commit();
            }
            ui.ActiveView = view;
            return shown;
        }

        internal static void Clear(Document doc)
        {
            using (var t = new Transaction(doc, "BIMRadar compare clear"))
            {
                t.Start();
                RemoveGhosts(doc);
                View3D view = Find(doc);
                if (view != null) { Reset(doc, view); }
                t.Commit();
            }
        }

        internal static bool HasGhosts(Document doc) { return Ghosts(doc).Count > 0; }

        /// <summary>Inside a transaction.</summary>
        internal static void RemoveGhosts(Document doc)
        {
            List<ElementId> ids = Ghosts(doc);
            if (ids.Count > 0) { doc.Delete(ids); }
        }

        private static List<ElementId> Ghosts(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Where(ModelReader.IsGhost).Select(e => e.Id).ToList();
        }

        private static View3D Find(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate && v.Name == ViewName);
        }

        private static void Reset(Document doc, View3D view)
        {
            var plain = new OverrideGraphicSettings();
            foreach (Element e in new FilteredElementCollector(doc, view.Id))
            {
                try { view.SetElementOverrides(e.Id, plain); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
            foreach (Category c in doc.Settings.Categories)
            {
                try { view.SetCategoryOverrides(c.Id, plain); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
        }

        private static OverrideGraphicSettings Paint(ElementId solid, Color color, int transparency)
        {
            var o = new OverrideGraphicSettings();
            o.SetHalftone(false);
            o.SetSurfaceTransparency(transparency);
            o.SetProjectionLineColor(color);
            o.SetSurfaceForegroundPatternColor(color);
            o.SetCutForegroundPatternColor(color);
            if (solid != ElementId.InvalidElementId)
            {
                o.SetSurfaceForegroundPatternId(solid);
                o.SetCutForegroundPatternId(solid);
            }
            return o;
        }

        /// <summary>The shape from the older model when it is open and gives solids, else its box.</summary>
        private static ElementId Ghost(Document doc, Document old, ElementState e)
        {
            var solids = new List<GeometryObject>();
            Element was = old == null ? null : old.GetElement(e.Uid);
            if (was != null) { Solids(was.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Medium }), solids); }
            DirectShape shape = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            shape.ApplicationId = ModelReader.GhostId;
            shape.ApplicationDataId = e.Uid;
            shape.Name = "Deleted " + e.Id;
            try
            {
                if (solids.Count > 0 && shape.IsValidShape(solids)) { shape.SetShape(solids); return shape.Id; }
                Solid box = Box(e.Box);
                if (box != null) { shape.SetShape(new List<GeometryObject> { box }); return shape.Id; }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { Logger.Error(Host.RouteAddin, "Compare ghost of " + e.Id + ": " + ex.Message); }
            doc.Delete(shape.Id);
            return null;
        }

        private static void Solids(GeometryElement geometry, List<GeometryObject> into)
        {
            if (geometry == null) { return; }
            foreach (GeometryObject g in geometry)
            {
                var solid = g as Solid;
                if (solid != null && solid.Faces.Size > 0 && solid.Volume > 1e-9) { into.Add(solid); }
                var instance = g as GeometryInstance;
                if (instance != null) { Solids(instance.GetInstanceGeometry(), into); }
            }
        }

        private static Solid Box(double[] mm)
        {
            const double f = 1 / 304.8, least = 0.02; // a flat box cannot be extruded
            double x0 = mm[0] * f, y0 = mm[1] * f, z0 = mm[2] * f;
            double x1 = Math.Max(mm[3] * f, x0 + least), y1 = Math.Max(mm[4] * f, y0 + least), z1 = Math.Max(mm[5] * f, z0 + least);
            var corners = new[] { new XYZ(x0, y0, z0), new XYZ(x1, y0, z0), new XYZ(x1, y1, z0), new XYZ(x0, y1, z0) };
            var lines = new List<Curve>();
            for (int i = 0; i < 4; i++) { lines.Add(Line.CreateBound(corners[i], corners[(i + 1) % 4])); }
            return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { CurveLoop.Create(lines) }, XYZ.BasisZ, z1 - z0);
        }
    }
}
