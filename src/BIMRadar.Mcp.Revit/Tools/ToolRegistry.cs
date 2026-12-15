using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Revit.Tools.Read;

namespace BIMRadar.Mcp.Revit.Tools
{
    /// <summary>All tools the server can offer. tools/list is built from this, so tools describe themselves.</summary>
    internal static class ToolRegistry
    {
        private static readonly List<ITool> Tools = new List<ITool>
        {
            new GetProjectInfo()
        };

        internal static ITool Find(string name)
        {
            return Tools.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
        }

        /// <summary>One dictionary per tool: name, description, inputSchema, readOnly.</summary>
        internal static IList<object> Describe()
        {
            var list = new List<object>();
            foreach (ITool t in Tools)
            {
                var d = new Dictionary<string, object>();
                d["name"] = t.Name;
                d["description"] = t.Description;
                d["inputSchema"] = t.InputSchema;
                d["readOnly"] = t.ReadOnly;
                list.Add(d);
            }
            return list;
        }
    }
}
