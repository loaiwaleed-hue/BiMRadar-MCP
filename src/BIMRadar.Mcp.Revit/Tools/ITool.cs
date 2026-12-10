using System.Collections.Generic;
using Autodesk.Revit.UI;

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

        object Run(UIApplication app, Dictionary<string, object> arguments);
    }
}
