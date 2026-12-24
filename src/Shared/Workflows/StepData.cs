using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Recipes;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>Small facts about recipes that are workflows, shared by the server, the ribbon and the builder.</summary>
    public static class StepData
    {
        /// <summary>A workflow is a recipe made only of routine steps.</summary>
        public static bool IsWorkflow(RecipeDefinition d)
        {
            if (d == null || d.Steps == null || d.Steps.Count == 0) { return false; }
            foreach (RecipeStep s in d.Steps) { if (!s.IsRoutine) { return false; } }
            return true;
        }

        /// <summary>
        /// The result of a routine run with "value" and "output" at the top. An applied run keeps them under "result";
        /// the nested copy stays. Returns null for null.
        /// </summary>
        public static Dictionary<string, object> Lift(Dictionary<string, object> data)
        {
            if (data == null) { return null; }
            var copy = new Dictionary<string, object>(data);
            object r;
            var inner = data.TryGetValue("result", out r) ? r as Dictionary<string, object> : null;
            if (inner == null) { return copy; }
            foreach (string key in new[] { "value", "output" })
            {
                object v;
                if (!copy.ContainsKey(key) && inner.TryGetValue(key, out v)) { copy[key] = v; }
            }
            return copy;
        }
    }
}
