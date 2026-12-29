using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Navisworks.Pure;
using Autodesk.Navisworks.Api;
using Application = Autodesk.Navisworks.Api.Application;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// What a card does to the 3D view: zoom, item 1 red, item 2 green, the rest grey and see-through. Only
    /// TEMPORARY overrides (never saved with the file). The members are called by name (docs/verification/N3.md).
    /// Main thread only.
    /// </summary>
    internal sealed class NavisFocus
    {
        private const double OthersTransparency = 0.85;

        /// <summary>True while our overrides are on screen: only then is anything reset.</summary>
        internal bool Active { get; private set; }

        /// <summary>Returns null, or what could not be done in plain words.</summary>
        internal string Show(Document doc, IList<ModelItem> red, IList<ModelItem> green)
        {
            try
            {
                Clear();
                var model = new NavisModel(doc);
                var roots = Collection(model.Roots);
                var first = Collection(red);
                var second = Collection(green);
                Active = true; // set first: a failure half way must still be cleared by "Reset view"
                Grey(doc, roots);
                Highlight(doc, first, second);
                Zoom(doc, model, red, green);
                return Hidden(red, green);
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clashes panel: showing the clash failed: " + ex.Message);
                return "Could not show this in the 3D view: " + ex.Message;
            }
        }

        /// <summary>Returns null, or why the colours could not be removed (already logged).</summary>
        internal string Clear()
        {
            if (!Active) { return null; }
            Active = false;
            try
            {
                Document doc = Application.ActiveDocument;
                if (doc != null && !doc.IsClear) { LooseCall.Invoke(doc.Models, "ResetAllTemporaryMaterials"); }
                return null;
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Clashes panel: resetting the colours failed: " + ex.Message);
                return ex.Message;
            }
        }

        /// <summary>Grey and see-through, temporary.</summary>
        internal static void Grey(Document doc, ModelItemCollection items) { Paint(doc, items, 0.55, 0.60, 0.65, OthersTransparency); }

        /// <summary>Item 1 red, item 2 green, temporary. Green first, so that an item on both sides ends up red.</summary>
        internal static void Highlight(Document doc, ModelItemCollection red, ModelItemCollection green)
        {
            Paint(doc, green, 0, 1, 0, 0);
            Paint(doc, red, 1, 0, 0, 0);
        }

        /// <summary>Zooms to the items by selecting them: the caller puts the selection back.</summary>
        internal static void Focus(Document doc, NavisModel model, IList<ModelItem> items)
        {
            model.Select(items);
            try { ZoomBox(doc, Collection(items)); }
            catch (Exception ex)
            {
                // Seen live: FocusOnCurrentSelection can leave the camera far away, so it is only the second choice.
                Logger.Error("nw", "Zooming to the box failed: " + ex.Message);
                LooseCall.Invoke(LooseCall.Get(doc, "ActiveView"), "FocusOnCurrentSelection");
            }
        }

        /// <summary>Moves the camera so that the items fill about half of the view; the direction of looking stays, but upright.</summary>
        /// <param name="corner">Look from the corner above instead.</param>
        private static void ZoomBox(Document doc, ModelItemCollection items, bool corner = false)
        {
            object box = LooseCall.Invoke(items, "BoundingBox");
            var min = (Point3D)LooseCall.Get(box, "Min");
            var max = (Point3D)LooseCall.Get(box, "Max");
            double x = (max.X - min.X) / 2, y = (max.Y - min.Y) / 2, z = (max.Z - min.Z) / 2, more = Math.Max(x, Math.Max(y, z)) * 0.5;
            if (!(more > 0)) { throw new InvalidOperationException("the items have no size."); }
            ZoomBox(doc, Activator.CreateInstance(box.GetType(), Point(min.X - more, min.Y - more, min.Z - more), Point(max.X + more, max.Y + more, max.Z + more)), corner, -0.9);
        }

        /// <summary>Looks from the corner above at a place, so far away that <paramref name="half"/> on every side is seen. False when it failed (logged).</summary>
        internal static bool At(Document doc, double x, double y, double z, double half)
        {
            try
            {
                Type type = typeof(Application).Assembly.GetType("Autodesk.Navisworks.Api.BoundingBox3D", true);
                ZoomBox(doc, Activator.CreateInstance(type, Point(x - half, y - half, z - half), Point(x + half, y + half, z + half)), true, -0.55);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Looking at a clash point failed: " + ex.Message);
                return false;
            }
        }

        internal static void Transparent(Document doc, ModelItemCollection items, double transparency)
        {
            LooseCall.Invoke(doc.Models, "OverrideTemporaryTransparency", items, transparency);
        }

        private static void ZoomBox(Document doc, object larger, bool corner, double down)
        {
            object current = LooseCall.Get(doc, "CurrentViewpoint");
            object view = LooseCall.Invoke(current, "CreateCopy");
            Level(view, corner, down);
            LooseCall.Invoke(view, "ZoomBox", larger);
            LooseCall.Invoke(current, "CopyFrom", view);
        }

        /// <summary>Takes a tilt off the camera, as Clash Detective or an orbit leaves it. A help only: without it the zoom still works.</summary>
        private static void Level(object view, bool corner, double down)
        {
            try
            {
                Type vector = typeof(Application).Assembly.GetType("Autodesk.Navisworks.Api.Vector3D", true);
                if (corner) { LooseCall.Invoke(view, "AlignDirection", Activator.CreateInstance(vector, 1.0, 1.0, down)); }
                LooseCall.Invoke(view, "AlignUp", Activator.CreateInstance(vector, 0.0, 0.0, 1.0));
            }
            catch (Exception ex) { Logger.Error("nw", "Setting the camera upright failed: " + ex.Message); }
        }

        private static object Point(double x, double y, double z) { return Activator.CreateInstance(typeof(Point3D), x, y, z); }

        /// <summary>The whole model in view, without our colours.</summary>
        internal string WholeModel(Document doc)
        {
            string problem = Clear();
            try { ZoomBox(doc, Collection(new NavisModel(doc).Roots), true); }
            catch (Exception ex)
            {
                Logger.Error("nw", "Showing the whole model failed: " + ex.Message);
                problem = problem ?? ex.Message;
            }
            return problem;
        }

        /// <summary>A sentence when elements of the clash are hidden in Navisworks, else null.</summary>
        private static string Hidden(IList<ModelItem> red, IList<ModelItem> green)
        {
            int hidden = 0;
            foreach (IList<ModelItem> side in new[] { red, green })
            {
                foreach (ModelItem item in side)
                {
                    object value;
                    string problem;
                    if (LooseMember.TryRead(item, "IsHidden", out value, out problem) && true.Equals(value)) { hidden++; }
                }
            }
            return hidden == 0 ? null : (hidden == 1 ? "1 element of this clash is" : hidden + " elements of this clash are") + " hidden in Navisworks. Use Home > Unhide All, or turn off Hide Other in Clash Detective.";
        }

        private static void Paint(Document doc, ModelItemCollection items, double r, double g, double b, double transparency)
        {
            if (items.Count == 0) { return; }
            Type type = typeof(Application).Assembly.GetType("Autodesk.Navisworks.Api.Color", true);
            object color = Activator.CreateInstance(type, r, g, b);
            LooseCall.Invoke(doc.Models, "OverrideTemporaryColor", items, color);
            LooseCall.Invoke(doc.Models, "OverrideTemporaryTransparency", items, transparency);
        }

        /// <summary>
        /// Zooms by selecting the items, focusing on the selection, and putting the user's selection back (a
        /// selection left in place would hide the red and green under the selection colour).
        /// </summary>
        private static void Zoom(Document doc, NavisModel model, IList<ModelItem> red, IList<ModelItem> green)
        {
            var before = new List<ModelItem>(model.Selection);
            var shown = new List<ModelItem>(red);
            shown.AddRange(green);
            if (shown.Count == 0) { return; }
            try { Focus(doc, model, shown); }
            finally { model.Select(before); }
        }

        internal static ModelItemCollection Collection(IEnumerable<ModelItem> items)
        {
            var collection = new ModelItemCollection();
            foreach (ModelItem item in items) { collection.Add(item); }
            return collection;
        }
    }
}
