using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>
    /// The ONE "Routines" dropdown of the BIMRadar tab (panel MCP), for both delivery routes. It never adds a button per routine: the dropdown lists the routines of
    /// the personal and the team store, grouped, with "Manage..." as the last row. The layout comes from <see cref="RoutineMenuBuilder"/>; this class owns the
    /// current layout, creates the dropdown once for the route that owns the instance, and refreshes it at startup and whenever the Manage window changes something.
    /// Nothing here needs Claude, the MCP server or the pipe: the dropdown works when the listener is stopped.
    /// </summary>
    public static class RoutinesRibbon
    {
        internal const string PulldownName = "BIMRadar.Mcp.Routines";
        internal const string PyRevitItemId = "BIMRadar.Pyrevit.RoutinesMenu";

        private static readonly object Gate = new object();
        private static readonly RoutineService Service = new RoutineService();
        private static readonly WorkflowService Workflows = new WorkflowService();
        private static volatile RoutineMenu _menu = RoutineMenu.Empty(RoutineMenu.DefaultSlots);
        private static IRoutineSurface _surface;
        private static UiActionQueue _queue;
        private static string _status = "not created (the ribbon has not been set up yet)";
        private static int _warmed;

        /// <summary>The layout the dropdown shows right now. A click looks its row up here, at click time.</summary>
        internal static RoutineMenu CurrentMenu { get { return _menu; } }

        /// <summary>One line for the Status dialog.</summary>
        internal static string StatusLine { get { lock (Gate) { return _status; } } }

        private static void SetStatus(string s) { lock (Gate) { _status = s; } }

        // ------------------------------------------------------------------ add-in route

        /// <summary>
        /// Called by the add-in route once the MCP panel exists (OnStartup). Creates the pulldown unless the pyRevit route owns the instance (then that route shows
        /// its own, and exactly one dropdown exists). Never throws.
        /// </summary>
        internal static void AttachAddin(UIControlledApplication app, RibbonPanel panel, string dllPath)
        {
            try
            {
                if (Host.PeerOwnsInstance)
                {
                    SetStatus("not added by the add-in: the pyRevit route owns this Revit session and shows the dropdown");
                    Logger.Info(Host.RouteAddin, "Routines dropdown: the pyRevit route owns the instance; not adding a second dropdown.");
                    return;
                }
                if (panel.GetItems().Any(i => i.Name == PulldownName))
                {
                    SetStatus("add-in route: dropdown already present");
                    return;
                }

                _queue = UiActionQueue.TryCreate(Host.RouteAddin);
                ApiRoutinesSurface surface = ApiRoutinesSurface.Create(panel, dllPath);
                lock (Gate) { _surface = surface; }
                SetStatus(surface.Description + "; waiting for the first refresh");
                Logger.Info(Host.RouteAddin, "Routines dropdown created (" + RoutineMenu.DefaultSlots + " routine rows + More + Manage).");

                if (_queue != null) { RefreshInBackground(); }
                else { RefreshNow(); }   // no external event: read the stores here (OnStartup is an API context)
            }
            catch (Exception ex)
            {
                SetStatus("add-in route: FAILED (" + ex.GetType().Name + ": " + ex.Message + ")");
                Logger.Error(Host.RouteAddin, "Routines dropdown setup threw: " + ex);
            }
        }

        // ------------------------------------------------------------------ pyRevit route

        /// <summary>
        /// Called from the pyRevit extension's startup script (after Host.Start). Adds the same dropdown to the BIMRadar / MCP panel that pyRevit builds, through
        /// Autodesk.Windows, unless the add-in already owns the instance (then its dropdown is the one). pyRevit may build its ribbon after the startup script
        /// ran, and rebuilds it on Reload, so this retries from Idling for up to 90 seconds and adds the dropdown again when it has disappeared. Never throws.
        /// </summary>
        public static void AttachPyRevit(UIApplication app)
        {
            try
            {
                if (Host.PeerOwnsInstance)
                {
                    SetStatus("not added by pyRevit: the add-in owns this Revit session and shows the dropdown");
                    Logger.Info(Host.RoutePyRevit, "Routines dropdown: the add-in owns the instance; not adding a second dropdown.");
                    return;
                }
                if (_queue == null) { _queue = UiActionQueue.TryCreate(Host.RoutePyRevit); }
                PyRevitAttacher.Schedule(app);
            }
            catch (Exception ex)
            {
                SetStatus("pyRevit route: FAILED (" + ex.GetType().Name + ": " + ex.Message + ")");
                Logger.Error(Host.RoutePyRevit, "Routines dropdown setup threw: " + ex);
            }
        }

        /// <summary>Called by <see cref="PyRevitAttacher"/> on the API thread when the dropdown item was added to pyRevit's panel.</summary>
        internal static void SurfaceAttached(IRoutineSurface surface)
        {
            lock (Gate) { _surface = surface; }
            SetStatus(surface.Description);
            Logger.Info(Host.RoutePyRevit, "Routines dropdown added to the BIMRadar / MCP panel.");
            ApplyMenu(_menu);
            if (_queue != null) { RefreshInBackground(); }
            else { RefreshNow(); }
        }

        /// <summary>The dropdown could not be added (or is not needed because another route has it): recorded for the Status dialog.</summary>
        internal static void SurfaceFailed(string why) { SetStatus(why); }

        internal static UiActionQueue Queue { get { return _queue; } }

        // ------------------------------------------------------------------ refresh

        /// <summary>
        /// Reads both stores and redraws the dropdown, on the calling thread. Only for code that is already on Revit's API thread (the Manage window, a slot command).
        /// </summary>
        internal static void RefreshNow()
        {
            try { ApplyMenu(BuildMenu()); }
            catch (Exception ex) { Logger.Error("routines", "Refreshing the Routines dropdown failed: " + ex); }
        }

        /// <summary>Reads the stores on a worker thread (a team folder on a slow share must not block Revit) and redraws the dropdown on the API thread afterwards.</summary>
        internal static void RefreshInBackground()
        {
            UiActionQueue q = _queue;
            if (q == null) { return; }
            Task.Run(() =>
            {
                try
                {
                    RoutineMenu menu = BuildMenu();
                    q.Post(app => ApplyMenu(menu));
                }
                catch (Exception ex) { Logger.Error("routines", "Reading the routine stores failed: " + ex.Message); }
            });
        }

        /// <summary>Routines and workflows of both stores. Only reads files, so any thread may call it.</summary>
        private static RoutineMenu BuildMenu()
        {
            return RoutineMenuBuilder.Build(Service.List(), Workflows.List(), RoutineMenu.DefaultSlots);
        }

        /// <summary>Makes <paramref name="menu"/> the current layout and draws it. API thread only.</summary>
        private static void ApplyMenu(RoutineMenu menu)
        {
            IRoutineSurface surface;
            lock (Gate) { surface = _surface; }
            _menu = menu;
            if (surface != null)
            {
                try { surface.Apply(menu); }
                catch (Exception ex) { Logger.Error("routines", "Drawing the Routines dropdown failed: " + ex); }
            }
            if (menu.ShownRoutines + menu.ShownWorkflows > 0 && System.Threading.Interlocked.Exchange(ref _warmed, 1) == 0)
            {
                RoutineService.WarmUp();   // load the compiler in the background so the first click is not slow
            }
            Logger.Info("routines", "Routines dropdown: " + menu.ShownRoutines + " routine(s) and " + menu.ShownWorkflows + " workflow(s) shown" + (menu.NotShown > 0 ? ", " + menu.NotShown + " more in Manage" : "") + ".");
        }
    }
}
