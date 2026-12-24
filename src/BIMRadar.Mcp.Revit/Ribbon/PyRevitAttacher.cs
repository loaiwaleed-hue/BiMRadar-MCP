using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Windows;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>
    /// pyRevit route only. Adds the Routines dropdown to the "MCP" panel of the "BIMRadar" tab once pyRevit has built them, retrying from Idling (once a second,
    /// up to 90 s) because pyRevit may build its ribbon after its startup script ran. Also adds it again after a pyRevit Reload (which rebuilds the tab and drops our item).
    /// De-duplication: if another dropdown named like the add-in's is already in the tab, nothing is added, so only one Routines button ever shows.
    /// UI only; it never touches the model.
    /// </summary>
    internal static class PyRevitAttacher
    {
        private const string TabTitle = "BIMRadar";
        private const string PanelTitle = "MCP";

        private static readonly object Gate = new object();
        private static bool _scheduled;
        private static Autodesk.Revit.UI.UIApplication _app;
        private static DateTime _deadline;
        private static DateTime _next;

        internal static void Schedule(Autodesk.Revit.UI.UIApplication app)
        {
            lock (Gate)
            {
                if (_scheduled) { _deadline = DateTime.UtcNow.AddSeconds(90); return; }
                _scheduled = true;
                _app = app;
                _deadline = DateTime.UtcNow.AddSeconds(90);
                _next = DateTime.MinValue;
                app.Idling += OnIdling;
            }
            Logger.Info(Host.RoutePyRevit, "Routines dropdown: waiting for pyRevit's BIMRadar / MCP panel to add it.");
        }

        private static void OnIdling(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            if (now < _next) { return; }
            _next = now.AddSeconds(1);

            bool done = false;
            try { done = TryAttach(); }
            catch (Exception ex) { Logger.Error(Host.RoutePyRevit, "Adding the Routines dropdown failed: " + ex.GetType().Name + ": " + ex.Message); }

            if (done || now > _deadline)
            {
                lock (Gate)
                {
                    try { _app.Idling -= OnIdling; } catch (Exception) { }
                    _scheduled = false;
                    _app = null;
                }
                if (!done)
                {
                    RoutinesRibbon.SurfaceFailed("pyRevit route: the BIMRadar / MCP panel was not found within 90 s, so no dropdown was added");
                    Logger.Error(Host.RoutePyRevit, "Gave up adding the Routines dropdown: panel '" + PanelTitle + "' of tab '" + TabTitle + "' not found within 90 s.");
                }
            }
        }

        /// <returns>true when the dropdown is in place (added now, already there, or another route's is there).</returns>
        private static bool TryAttach()
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            if (ribbon == null) { return false; }
            RibbonTab tab = ribbon.Tabs.FirstOrDefault(t => t.Title == TabTitle || t.Name == TabTitle);
            if (tab == null) { return false; }

            foreach (Autodesk.Windows.RibbonPanel panel in tab.Panels)
            {
                if (panel.Source == null || panel.Source.Title != PanelTitle) { continue; }

                var items = new List<Autodesk.Windows.RibbonItem>();
                PeerButtonHider.Flatten(panel.Source.Items, items);

                // the add-in's dropdown (API pulldown, id contains its name) wins: one Routines button only
                if (items.Any(i => i.Id != null && i.Id.Contains(RoutinesRibbon.PulldownName)))
                {
                    RoutinesRibbon.SurfaceFailed("not added by pyRevit: the add-in's dropdown is already in the BIMRadar / MCP panel");
                    return true;
                }
                // ours is already there (a second startup call without a pyRevit reload)
                if (items.Any(i => i.Id == RoutinesRibbon.PyRevitItemId)) { PinsRibbon.AttachPyRevit(RoutinesRibbon.Queue); return true; }

                var drop = AdWindowsRoutinesSurface.CreateDropdown();
                var queue = RoutinesRibbon.Queue;
                if (queue == null)
                {
                    RoutinesRibbon.SurfaceFailed("pyRevit route: Revit would not create the external event the dropdown needs, so it was not added");
                    return true;
                }
                panel.Source.Items.Add(drop);
                RoutinesRibbon.SurfaceAttached(new AdWindowsRoutinesSurface(drop, queue));
                PinsRibbon.AttachPyRevit(queue);
                return true;
            }
            return false;
        }
    }
}
