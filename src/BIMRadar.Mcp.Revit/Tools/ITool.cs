using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools
{
    /// <summary>A self-describing tool. Run is always called on Revit's API thread, via the dispatcher.</summary>
    internal interface ITool
    {
        string Name { get; }
        string Description { get; }

        /// <summary>JSON Schema (as plain dictionaries) of the "arguments" object.</summary>
        Dictionary<string, object> InputSchema { get; }

        /// <summary>True when the tool never changes the model (no transaction needed).</summary>
        bool ReadOnly { get; }

        /// <summary>read | write | delete | export | run_code. Anything but read is gated by settings.json.</summary>
        PermissionLevel Level { get; }

        /// <summary>True when Ctrl+Z cannot revert it (sync, save-as, link reload, overwriting export): needs confirmation.</summary>
        bool Irreversible { get; }

        object Run(UIApplication app, Dictionary<string, object> arguments);
    }

    /// <summary>A tool that may run longer than the request timeout once started (the server is told, and waits for it).</summary>
    internal interface ILongRunningTool
    {
        int RunTimeoutSeconds { get; }
    }
}
