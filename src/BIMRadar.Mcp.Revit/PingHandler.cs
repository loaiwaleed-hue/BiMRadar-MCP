using System;
using System.Threading;
using Autodesk.Revit.UI;

namespace BIMRadar.Mcp.Revit
{
    /// <summary>
    /// Minimal external-event handler used by the T1 spike to prove that an ExternalEvent created at
    /// start-up (add-in or pyRevit) really runs on Revit's API thread. It reads nothing from the model.
    /// </summary>
    internal sealed class PingHandler : IExternalEventHandler
    {
        private int _count;
        private string _route = "-";

        internal int Count { get { return _count; } }
        internal string LastRunUtc { get; private set; }
        internal int LastThreadId { get; private set; }

        internal void SetRoute(string route)
        {
            _route = route;
        }

        public void Execute(UIApplication app)
        {
            int n = Interlocked.Increment(ref _count);
            LastThreadId = Thread.CurrentThread.ManagedThreadId;
            LastRunUtc = DateTime.UtcNow.ToString("o");
            Logger.Info(_route, "ExternalEvent handler executed (#" + n + ") on managed thread " + LastThreadId);
        }

        public string GetName()
        {
            return "BIMRadar MCP ping";
        }
    }
}
