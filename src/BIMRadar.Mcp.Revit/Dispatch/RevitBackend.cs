using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Dispatch
{
    /// <summary>Connects the pipe session (Shared) to the tool registry and the dispatcher.</summary>
    internal sealed class RevitBackend : IToolBackend
    {
        private readonly Dispatcher _dispatcher;
        private readonly Func<Dictionary<string, object>> _info;
        private readonly Func<int> _timeoutMs;

        internal RevitBackend(Dispatcher dispatcher, Func<Dictionary<string, object>> info, Func<int> timeoutMs)
        {
            _dispatcher = dispatcher;
            _info = info;
            _timeoutMs = timeoutMs;
        }

        public IList<object> ListTools()
        {
            return ToolRegistry.Describe();
        }

        public object CallTool(string name, Dictionary<string, object> arguments)
        {
            ITool tool = ToolRegistry.Find(name);
            if (tool == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Unknown tool '" + name + "'. Use tools/list to see the available tools.");
            }
            // Write tools are gated (and audited) by the WriteRunner itself. Any other tool above 'read' is gated here,
            // before it is even queued, so a disabled tool never reaches Revit's API thread.
            if (!(tool is IWriteTool))
            {
                string denied = PermissionGate.Check(tool.Name, tool.Level, SafetyService.Settings());
                if (denied != null) { throw new RpcException(ErrorCodes.Disabled, denied); }
            }
            return _dispatcher.Execute(tool, arguments, _timeoutMs());
        }

        public Dictionary<string, object> ServerInfo()
        {
            return _info();
        }
    }
}
