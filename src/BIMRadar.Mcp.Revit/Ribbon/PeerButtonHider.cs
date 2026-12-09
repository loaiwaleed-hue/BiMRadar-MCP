using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Windows;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>
    /// Used by the pyRevit route when the add-in already owns the instance: hides pyRevit's own "Status" button in
    /// BIMRadar > MCP so only the add-in's button (id contains "BIMRadar.Mcp.Status") stays visible.
    /// pyRevit may build its ribbon after startup.py ran, so this retries from Idling (once per second, up to 90 s)
    /// and unsubscribes itself when done. UI only; it never touches the model.
    /// </summary>
    internal static class PeerButtonHider
    {
        private const string TabTitle = "BIMRadar";
        private const string PanelTitle = "MCP";
        private const string OwnIdMarker = RibbonBuilder.StatusButtonName; // "BIMRadar.Mcp.Status"

        private static readonly object Gate = new object();
        private static bool _scheduled;
        private static Autodesk.Revit.UI.UIApplication _app;
        private static DateTime _deadline;
        private static DateTime _next;

        internal static void Schedule(Autodesk.Revit.UI.UIApplication app)
        {
            lock (Gate)
            {
                if (_scheduled)
                {
                    return;
                }
                _scheduled = true;
                _app = app;
                _deadline = DateTime.UtcNow.AddSeconds(90);
                _next = DateTime.MinValue;
                app.Idling += OnIdling;
            }
            Logger.Info(Host.RoutePyRevit, "Another loader owns the instance: will hide pyRevit's duplicate Status button once it exists.");
        }

        private static void OnIdling(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            if (now < _next)
            {
                return;
            }
            _next = now.AddSeconds(1);

            bool done = false;
            try
            {
                done = TryHide();
            }
            catch (Exception ex)
            {
                Logger.Error(Host.RoutePyRevit, "Hiding peer Status button failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            if (done || now > _deadline)
            {
                lock (Gate)
                {
                    try { _app.Idling -= OnIdling; } catch { }
                    _scheduled = false;
                    _app = null;
                }
                if (!done)
                {
                    Logger.Info(Host.RoutePyRevit, "Gave up looking for a duplicate Status button (none found or add-in button missing); nothing hidden.");
                }
            }
        }

        /// <returns>true when at least one duplicate was hidden.</returns>
        private static bool TryHide()
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            if (ribbon == null)
            {
                return false;
            }

            RibbonTab tab = ribbon.Tabs.FirstOrDefault(t => t.Title == TabTitle || t.Name == TabTitle);
            if (tab == null)
            {
                return false;
            }

            int hidden = 0;
            foreach (Autodesk.Windows.RibbonPanel panel in tab.Panels)
            {
                if (panel.Source == null || panel.Source.Title != PanelTitle)
                {
                    continue;
                }

                List<Autodesk.Windows.RibbonItem> items = new List<Autodesk.Windows.RibbonItem>();
                Flatten(panel.Source.Items, items);

                // Safety: only hide a duplicate if the add-in's own button is really there.
                bool ownExists = items.Any(i => i.Id != null && i.Id.Contains(OwnIdMarker));
                if (!ownExists)
                {
                    return false;
                }

                foreach (Autodesk.Windows.RibbonItem item in items)
                {
                    bool isOwn = item.Id != null && item.Id.Contains(OwnIdMarker);
                    if (!isOwn && item.Text == "Status" && item.IsVisible)
                    {
                        item.IsVisible = false;
                        hidden++;
                        Logger.Info(Host.RoutePyRevit, "Hid duplicate Status button (id=" + item.Id + ").");
                    }
                }
            }
            return hidden > 0;
        }

        private static void Flatten(IEnumerable<Autodesk.Windows.RibbonItem> source, List<Autodesk.Windows.RibbonItem> into)
        {
            foreach (Autodesk.Windows.RibbonItem item in source)
            {
                into.Add(item);
                RibbonRowPanel row = item as RibbonRowPanel;
                if (row != null)
                {
                    Flatten(row.Items, into);
                }
            }
        }
    }
}
