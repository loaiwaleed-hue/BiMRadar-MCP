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
                Active = true; // set first: a failure half way must still be cleared by "Show all"
                Grey(doc, roots);
                Highlight(doc, first, second);
                Zoom(doc, model, red, green);
                return null;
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
            LooseCall.Invoke(LooseCall.Get(doc, "ActiveView"), "FocusOnCurrentSelection");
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
