using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Windows;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>
    /// Used by the pyRevit route when the add-in already owns the instance: hides pyRevit's own "Status" button in
    /// BIMRadar > MCP so only the add-in's buttons (ids contain "BIMRadar.Mcp.") stay visible.
    /// pyRevit may build its ribbon after startup.py ran, so this retries from Idling (once per second, up to 90 s)
    /// and unsubscribes itself when done. UI only; it never touches the model.
    /// </summary>
    internal static class PeerButtonHider
    {
        private const string TabTitle = "BIMRadar";
        private const string PanelTitle = "MCP";
        // The add-in's buttons have ids "BIMRadar.Mcp.Start/Stop/Status/Settings"; pyRevit's duplicates have the same titles.
        private const string OwnIdPrefix = "BIMRadar.Mcp.";
        private static readonly string[] PeerTitles = { "Start", "Stop", "Status", "Settings" };
        private static readonly HashSet<string> Hidden = new HashSet<string>();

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
                Hidden.Clear();
                _next = DateTime.MinValue;
                app.Idling += OnIdling;
            }
            Logger.Info(Host.RoutePyRevit, "Another loader owns the instance: will hide pyRevit's duplicate Start/Stop/Status/Settings buttons once they exist.");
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
                Logger.Error(Host.RoutePyRevit, "Hiding the duplicate buttons failed: " + ex.GetType().Name + ": " + ex.Message);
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
                    Logger.Info(Host.RoutePyRevit, "Stopped looking for duplicate buttons after 90 s. Hidden: "
                        + (Hidden.Count == 0 ? "none (no duplicates found, or the add-in's buttons are missing)" : string.Join(", ", Hidden)) + ".");
                }
            }
        }

        /// <returns>true when a duplicate of every button (Start, Stop, Status, Settings) has been hidden.</returns>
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

            foreach (Autodesk.Windows.RibbonPanel panel in tab.Panels)
            {
                if (panel.Source == null || panel.Source.Title != PanelTitle)
                {
                    continue;
                }

                List<Autodesk.Windows.RibbonItem> items = new List<Autodesk.Windows.RibbonItem>();
                Flatten(panel.Source.Items, items);

                // Safety: only hide a duplicate if the add-in's own button is really there.
                bool ownExists = items.Any(i => i.Id != null && i.Id.Contains(OwnIdPrefix));
                if (!ownExists)
                {
                    return false;
                }

                foreach (Autodesk.Windows.RibbonItem item in items)
                {
                    bool isOwn = item.Id != null && item.Id.Contains(OwnIdPrefix);
                    // Settings is hidden only when the add-in shows its own (an older add-in has none, and then pyRevit's is the only one).
                    if (!isOwn && item.IsVisible && Array.IndexOf(PeerTitles, item.Text) >= 0
                        && (item.Text != "Settings" || items.Any(i => i.Id != null && i.Id.Contains(RibbonBuilder.SettingsButtonName))))
                    {
                        item.IsVisible = false;
                        Hidden.Add(item.Text);
                        Logger.Info(Host.RoutePyRevit, "Hid duplicate " + item.Text + " button (id=" + item.Id + ").");
                    }
                }
            }
            return Hidden.Count >= PeerTitles.Length;
        }

        internal static void Flatten(IEnumerable<Autodesk.Windows.RibbonItem> source, List<Autodesk.Windows.RibbonItem> into)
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
