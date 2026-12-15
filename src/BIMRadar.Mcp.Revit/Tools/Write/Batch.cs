using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Shared;
using Autodesk.Revit.DB;

namespace BIMRadar.Mcp.Revit.Tools.Write
{
    /// <summary>
    /// Runs several write tools as ONE undo step and ONE all-or-nothing change. dry_run applies to the whole batch.
    /// Every step is planned against the model as it is NOW (before the batch starts), so a step cannot depend on
    /// what an earlier step creates.
    /// </summary>
    internal sealed class Batch : ITool
    {
        internal const int MaxSteps = 25;

        public string Name { get { return "batch"; } }
        public bool ReadOnly { get { return false; } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        public string Description
        {
            get
            {
                return "Runs up to " + MaxSteps + " write tool calls together as ONE undo step; if any step fails everything is rolled back. "
                     + "'calls' is a list of {tool, arguments}; only write tools are allowed and 'dry_run' must not appear inside a step: "
                     + "the batch's own dry_run (default true) decides for all steps. All steps are planned against the current model, "
                     + "so a step cannot use something an earlier step creates. "
                     + "Example: {\"calls\":[{\"tool\":\"set_parameter\",\"arguments\":{\"elements\":[12345],\"parameter\":\"Comments\",\"value\":\"a\"}},"
                     + "{\"tool\":\"set_parameter\",\"arguments\":{\"elements\":[12346],\"parameter\":\"Mark\",\"value\":\"B1\"}}]}";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var step = new Dictionary<string, object>
                {
                    { "type", "object" },
                    { "properties", new Dictionary<string, object>
                        {
                            { "tool", new Dictionary<string, object> { { "type", "string" }, { "description", "Name of a write tool, for example set_parameter." } } },
                            { "arguments", new Dictionary<string, object> { { "type", "object" }, { "description", "That tool's arguments (without dry_run)." } } }
                        }
                    },
                    { "required", new List<object> { "tool" } }
                };
                return new Dictionary<string, object>
                {
                    { "type", "object" },
                    { "properties", new Dictionary<string, object>
                        {
                            { "calls", new Dictionary<string, object>
                                {
                                    { "type", "array" }, { "minItems", 1 }, { "maxItems", MaxSteps }, { "items", step }
                                }
                            },
                            { "dry_run", new Dictionary<string, object>
                                {
                                    { "type", "boolean" }, { "default", true },
                                    { "description", "true (default): preview every step, change nothing. false: apply all steps as one undo step." }
                                }
                            }
                        }
                    },
                    { "required", new List<object> { "calls" } },
                    { "additionalProperties", false }
                };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Document doc = WriteTool.RequireDocument(app);

            object callsObj;
            var calls = arguments.TryGetValue("calls", out callsObj) ? callsObj as List<object> : null;
            if (calls == null || calls.Count == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'calls' must be a non-empty list of {tool, arguments}.");
            }
            if (calls.Count > MaxSteps)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Too many steps (" + calls.Count + "); at most " + MaxSteps + " per batch.");
            }
            foreach (string key in arguments.Keys)
            {
                if (key != "calls" && key != "dry_run")
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown argument '" + key + "'. Expected: calls, dry_run.");
                }
            }

            var steps = new List<WriteStep<UIApplication>>();
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i] as Dictionary<string, object>;
                object toolObj;
                string toolName = c != null && c.TryGetValue("tool", out toolObj) ? toolObj as string : null;
                if (toolName == null)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Step " + (i + 1) + ": needs a string 'tool'.");
                }
                var tool = ToolRegistry.Find(toolName) as IWriteTool;
                if (tool == null)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Step " + (i + 1) + ": '" + toolName + "' is not a write tool that can be batched.");
                }

                var stepArgs = new Dictionary<string, object>();
                object a;
                if (c.TryGetValue("arguments", out a) && a != null)
                {
                    stepArgs = a as Dictionary<string, object>;
                    if (stepArgs == null) { throw new RpcException(ErrorCodes.InvalidParams, "Step " + (i + 1) + ": 'arguments' must be an object."); }
                }
                if (stepArgs.ContainsKey("dry_run"))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Step " + (i + 1) + ": do not set dry_run inside a step; set it once on the batch.");
                }
                steps.Add(new WriteStep<UIApplication> { Op = tool, Arguments = stepArgs });
            }

            return SafetyService.Runner.Execute(app, new RevitUndoScope(doc), doc.Title, Name, arguments,
                "Batch (" + steps.Count + " step" + (steps.Count == 1 ? "" : "s") + ")", steps);
        }
    }
}
