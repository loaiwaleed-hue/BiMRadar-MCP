using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Questions both the server and the Navisworks panel ask a Revit session.</summary>
    internal static class RevitQueries
    {
        /// <summary>Arguments of query_elements that list the Revit link instances of the active document.</summary>
        internal static Dictionary<string, object> LinkArguments()
        {
            return new Dictionary<string, object> { { "category", "OST_RvtLinks" }, { "limit", 500L } };
        }

        /// <summary>The linked file names in a query_elements reply to <see cref="LinkArguments"/>, each once.</summary>
        internal static List<string> LinkNames(Dictionary<string, object> reply)
        {
            var names = new List<string>();
            object raw;
            var elements = reply != null && reply.TryGetValue("elements", out raw) ? raw as List<object> : null;
            if (elements == null) { return names; }
            foreach (Dictionary<string, object> e in elements.OfType<Dictionary<string, object>>())
            {
                object label;
                string name = DocumentNames.LinkFileName(e.TryGetValue("label", out label) ? label as string : null);
                if (name != null && !names.Contains(name)) { names.Add(name); }
            }
            return names;
        }
    }
}
