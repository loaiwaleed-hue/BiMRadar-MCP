using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Dispatch
{
    /// <summary>
    /// Runs tool calls on Revit's API thread. Pipe threads enqueue a work item and raise ONE ExternalEvent;
    /// the event handler drains the queue. Each request has a timeout: if Revit never gets to it (modal dialog,
    /// running command) the item is abandoned so it cannot run later, and the caller gets a clear "busy" error.
    /// </summary>
    internal sealed class Dispatcher : IExternalEventHandler
    {
        private const int Pending = 0, Running = 1, Abandoned = 2;

        private sealed class WorkItem
        {
            internal ITool Tool;
            internal Dictionary<string, object> Args;
            internal object Result;
            internal RpcException Error;
            internal int State; // Pending -> Running | Abandoned
            internal readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private readonly ConcurrentQueue<WorkItem> _queue = new ConcurrentQueue<WorkItem>();
        private ExternalEvent _event;
        private string _route = "-";
        private long _served;

        /// <summary>Text for the Status dialog: "created OK", "FAILED: ..." or "disposed".</summary>
        internal string State { get; private set; }

        internal long RequestsServed { get { return Interlocked.Read(ref _served); } }

        internal Dispatcher()
        {
            State = "not created";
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

            // Anything still queued will never run: release the waiting pipe threads.
            WorkItem item;
            while (_queue.TryDequeue(out item))
            {
                if (Interlocked.CompareExchange(ref item.State, Abandoned, Pending) == Pending)
                {
                    item.Error = new RpcException(ErrorCodes.InternalError, "BIMRadar MCP was stopped.");
                    item.Done.Set();
                }
            }
        }

        /// <summary>Called from a pipe thread. Blocks until the tool finished on the API thread or the timeout hits.</summary>
        internal object Execute(ITool tool, Dictionary<string, object> args, int timeoutMs)
        {
            ExternalEvent ev = _event;
            if (ev == null)
            {
                throw new RpcException(ErrorCodes.InternalError, "Revit ExternalEvent is not available (" + State + ").");
            }

            var item = new WorkItem { Tool = tool, Args = args };
            _queue.Enqueue(item);

            ExternalEventRequest request;
            try
            {
                request = ev.Raise();
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref item.State, Abandoned, Pending);
                throw new RpcException(ErrorCodes.InternalError, "Could not raise the Revit ExternalEvent: " + ex.Message);
            }

            if (request == ExternalEventRequest.Denied)
            {
                Interlocked.CompareExchange(ref item.State, Abandoned, Pending);
                throw BusyError(timeoutMs);
            }

            if (!item.Done.Wait(timeoutMs))
            {
                if (Interlocked.CompareExchange(ref item.State, Abandoned, Pending) == Pending)
                {
                    throw BusyError(timeoutMs);
                }
                // It had already started on the API thread but is still running.
                throw new RpcException(ErrorCodes.Timeout,
                    "Tool '" + tool.Name + "' started but did not finish within " + (timeoutMs / 1000) + " s.");
            }

            if (item.Error != null) { throw item.Error; }
            return item.Result;
        }

        private static RpcException BusyError(int timeoutMs)
        {
            return new RpcException(ErrorCodes.Busy,
                "Revit is busy (a modal dialog is open or a command is running); the request did not start within "
                + (timeoutMs / 1000) + " s. Close the dialog or wait for the command to finish, then retry.");
        }

        // IExternalEventHandler - runs on Revit's API thread.
        public void Execute(UIApplication app)
        {
            WorkItem item;
            while (_queue.TryDequeue(out item))
            {
                if (Interlocked.CompareExchange(ref item.State, Running, Pending) != Pending)
                {
                    continue; // abandoned by a timed-out caller
                }

                try
                {
                    item.Result = item.Tool.Run(app, item.Args);
                }
                catch (ToolException te)
                {
                    item.Error = new RpcException(te.Code, te.Message);
                }
                catch (Exception ex)
                {
                    Logger.Error(_route, "Tool '" + item.Tool.Name + "' failed: " + ex);
                    item.Error = new RpcException(ErrorCodes.ToolFailed, "Tool '" + item.Tool.Name + "' failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    Interlocked.Increment(ref _served);
                    item.Done.Set();
                }
            }
        }

        public string GetName()
        {
            return "BIMRadar MCP dispatcher";
        }
    }
}
