using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>Which settings.json switches a workflow needs, for the whole run and for each step.</summary>
    public static class WorkflowGates
    {
        /// <summary>The audit source of a person using Revit's own ribbon; the only one the switches do not limit.</summary>
        public const string Ribbon = "ribbon";
        /// <summary>The audit source of the AI client.</summary>
        public const string Mcp = "mcp";

        public static bool SkipsSettingsGates(string source) { return source == Ribbon; }

        /// <summary>
        /// The switch that is off, or null. Every run executes code, so it needs allowRunCode; keeping a change in the
        /// model also needs allowWrites (a preview keeps nothing).
        /// </summary>
        public static string MissingSwitch(McpSettings settings, bool skip, bool modifies, bool dryRun)
        {
            if (skip) { return null; }
            if (!settings.AllowRunCode) { return "allowRunCode"; }
            return modifies && !dryRun && !settings.AllowWrites ? "allowWrites" : null;
        }
    }
}
