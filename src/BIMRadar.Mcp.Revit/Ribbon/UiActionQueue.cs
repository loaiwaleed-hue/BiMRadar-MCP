using System;
using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace BIMRadar.Mcp.Revit.Ribbon
{
    /// <summary>
    /// Runs small actions on Revit's API thread, on request from any thread (a click on a pyRevit-route dropdown item, or a ribbon refresh worked out in the
    /// background). Revit only allows API calls inside an API context, so the work is queued and an <see cref="ExternalEvent"/> is raised; Revit calls
    /// <see cref="Execute"/> when it is ready. Must be created in an API context (add-in OnStartup, pyRevit startup script).
    /// </summary>
    internal sealed class UiActionQueue : IExternalEventHandler
    {
        private readonly ConcurrentQueue<Action<UIApplication>> _queue = new ConcurrentQueue<Action<UIApplication>>();
        private readonly string _route;
        private ExternalEvent _event;

        private UiActionQueue(string route) { _route = route; }

        /// <summary>Null (with the reason logged) when Revit refuses to create the event here.</summary>
        internal static UiActionQueue TryCreate(string route)
        {
            var q = new UiActionQueue(route);
            try
            {
                q._event = ExternalEvent.Create(q);
                return q;
            }
            catch (Exception ex)
            {
                Logger.Error(route, "Routines: ExternalEvent could not be created (" + ex.GetType().Name + ": " + ex.Message + ").");
                return null;
            }
        }

        internal void Post(Action<UIApplication> action)
        {
            _queue.Enqueue(action);
            try { _event.Raise(); }
            catch (Exception ex) { Logger.Error(_route, "Routines: raising the UI event failed (" + ex.GetType().Name + ": " + ex.Message + ")."); }
        }

        public void Execute(UIApplication app)
        {
            // Several Raise calls can collapse into one Execute, so run everything that is waiting.
            Action<UIApplication> action;
            while (_queue.TryDequeue(out action))
            {
                try { action(app); }
                catch (Exception ex) { Logger.Error(_route, "Routines: a queued UI action failed: " + ex); }
            }
        }

        public string GetName() { return "BIMRadar Routines"; }
    }
}
