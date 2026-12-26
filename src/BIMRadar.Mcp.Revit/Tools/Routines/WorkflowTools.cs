using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Revit.Tools.RoutineTools
{
    /// <summary>
    /// run_workflow: the Revit side of <see cref="McpWorkflow"/>. The run itself is the ribbon's (WorkflowService), with
    /// source=Mcp, so the settings gates apply. run_recipe calls it for a recipe made only of routine steps.
    /// </summary>
    internal sealed class RunWorkflow : ITool, ILongRunningTool
    {
        private static readonly WorkflowService Workflows = new WorkflowService();

        public string Name { get { return McpWorkflow.ToolName; } }
        public bool ReadOnly { get { return false; } }
        public PermissionLevel Level { get { return PermissionLevel.RunCode; } }
        public bool Irreversible { get { return false; } }

        /// <summary>Many steps on a large model take minutes; the server waits this long instead of reporting a failure.</summary>
        public int RunTimeoutSeconds { get { return 600; } }

        public string Description
        {
            get
            {
                return "Runs a saved workflow (a recipe made only of routine steps, see list_recipes) in the open Revit session as ONE undo step 'BIMRadar: <name>': "
                     + "one Ctrl+Z reverts every step, and a failing step rolls all of them back, naming the step and the line. run_recipe uses this for such recipes. "
                     + "'parameters' answers the workflow's ask-at-start values. dry_run defaults to true: every step runs, later steps see earlier results, and everything is rolled back. "
                     + "Every call needs the switch '" + Switches.RunCode + "'; applying changes also needs '" + Switches.Writes + "'. Risky calls are refused unless acknowledge_risks=true. "
                     + "Waits up to " + RunTimeoutSeconds + " s. If it times out or the connection is lost, do NOT run it again: check Revit's Undo list first.";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["id"] = Schema.Str("The recipe id (from list_recipes).");
                props["store"] = RoutineToolSupport.StoreProperty("Needed only when the same id exists in both stores.");
                props["parameters"] = new Dictionary<string, object> { { "type", "object" }, { "description", "Ask-at-start values by name (see get_recipe). length_mm is millimetres." } };
                props["dry_run"] = Schema.Bool("true (default): run every step, then roll everything back. false: apply as one undo step.", true);
                props["acknowledge_risks"] = Schema.Bool("Set true only after the user has seen the refusal listing risky calls and agreed.", false);
                return new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "required", new List<object> { "id" } }, { "additionalProperties", false } };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            return McpWorkflow.Run(arguments, new Environment(app));
        }

        private sealed class Environment : IMcpWorkflowEnvironment
        {
            private readonly UIApplication _app;

            internal Environment(UIApplication app) { _app = app; }

            public McpSettings Settings() { return SafetyService.Settings(); }
            public RecipeEntry Find(string id, string store) { return Workflows.Get(id, store); }
            public WorkflowPlan Prepare(RecipeDefinition recipe) { return Workflows.Prepare(recipe); }

            public string Risks(WorkflowStepPlan step)
            {
                IList<DangerFinding> findings = DangerScan.Scan(step.Routine.Definition.Code);
                return findings.Count > 0 ? DangerScan.Describe(findings) : "";
            }

            public WorkflowReport Execute(WorkflowPlan plan, Dictionary<string, object> answers, bool testRun, bool acknowledgeRisks)
            {
                WorkflowService.WorkflowRun run = Workflows.Start(plan, answers, _app, testRun, RoutineRunSource.Mcp, acknowledgeRisks);
                try { return run.RunAll(); }
                finally { if (!run.Done) { run.Abort(); } }   // never leave the group open
            }

            public void Refused(string id, bool dryRun, string status, string summary)
            {
                var args = new Dictionary<string, object> { { "workflow_id", id }, { "source", WorkflowGates.Mcp } };
                SafetyService.Audit(RoutineToolSupport.ModelTitle(_app), McpWorkflow.ToolName, args, dryRun, status, summary, null);
            }
        }
    }
}
