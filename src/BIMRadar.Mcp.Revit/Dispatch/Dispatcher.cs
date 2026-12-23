using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Dispatch
{
    /// <summary>
    /// Runs tool calls on Revit's API thread. Any number of pipe threads (one per connected client) may call
    /// <see cref="Execute(ITool, Dictionary{string, object}, int)"/> concurrently: the Shared SerialQueue puts the
    /// requests in ONE queue and ONE ExternalEvent drains it on the API thread, so Revit API use stays strictly
    /// one tool at a time. Timeouts and the "busy" error are handled by the queue.
    /// </summary>
    internal sealed class Dispatcher : IExternalEventHandler
    {
        private readonly SerialQueue<UIApplication> _queue;
        private ExternalEvent _event;
        private string _route = "-";

        /// <summary>Text for the Status dialog: "created OK", "FAILED: ..." or "disposed".</summary>
        internal string State { get; private set; }

        internal long RequestsServed { get { return _queue.Served; } }

        internal Dispatcher()
        {
            State = "not created";
            _queue = new SerialQueue<UIApplication>(RaiseEvent, msg => Logger.Error(_route, msg));
        }

        /// <summary>Creates the ExternalEvent. Must be called in a valid Revit API context (startup, command, event).</summary>
        internal void Initialize(string route)
        {
            _route = route;
            try
            {
                _event = ExternalEvent.Create(this);
                State = "created OK";
                Logger.Info(_route, "ExternalEvent.Create succeeded (dispatcher).");
            }
            catch (Exception ex)
            {
                _event = null;
                State = "FAILED: " + ex.GetType().Name + ": " + ex.Message;
                Logger.Error(_route, "ExternalEvent.Create FAILED: " + ex);
            }
        }

        internal void Shutdown()
        {
            try { if (_event != null) { _event.Dispose(); } }
            catch (Exception ex) { Logger.Error(_route, "ExternalEvent dispose failed: " + ex.Message); }
            _event = null;
            State = "disposed";
            _queue.Shutdown("BIMRadar MCP was stopped.");
        }

        private RaiseResult RaiseEvent()
        {
            ExternalEvent ev = _event;
            if (ev == null)
            {
                throw new InvalidOperationException("ExternalEvent is not available (" + State + ").");
            }
            // Accepted/Pending/TimedOut: the request is in the queue and the (possibly already pending) event will drain it.
            // Denied: the event handler failed before, Revit refuses to run it.
            return ev.Raise() == ExternalEventRequest.Denied ? RaiseResult.Denied : RaiseResult.Accepted;
        }

        /// <summary>Called from a pipe thread. Blocks until the tool finished on the API thread or the timeout hits.</summary>
        internal object Execute(ITool tool, Dictionary<string, object> args, int timeoutMs)
        {
            var slow = tool as ILongRunningTool;
            int runMs = slow == null ? 0 : slow.RunTimeoutSeconds * 1000;
            return _queue.Submit(tool.Name, app =>
            {
                try
                {
                    return tool.Run(app, args);
                }
                catch (ToolException te)
                {
                    throw new RpcException(te.Code, te.Message);
                }
            }, timeoutMs, runMs);
        }

        // IExternalEventHandler - runs on Revit's API thread.
        public void Execute(UIApplication app)
        {
            _queue.Drain(app);
        }

        public string GetName()
        {
            return "BIMRadar MCP dispatcher";
        }
    }
}
