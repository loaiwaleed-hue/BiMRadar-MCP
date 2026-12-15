using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>Different values per element in one call: a list of {element, parameter, value}. Same rules and conversions as set_parameter.</summary>
    internal sealed class SetParameterBulk : WriteTool
    {
        public override string Name { get { return "set_parameter_bulk"; } }
        public override string ActionTitle { get { return "Set parameters (bulk)"; } }

        public override string Description
        {
            get
            {
                return "Sets INSTANCE parameters with a different value per entry: 'entries' is a list of up to " + ModifyLimits.MaxBulkEntries + " objects {element, parameter, value}. "
                     + "Each entry follows the rules of set_parameter: element by ID only (ElementId integer or UniqueId string); parameter name as shown in Revit (or a shared parameter GUID); "
                     + "lengths in mm, areas in m2, volumes in m3, angles in degrees; text as a string; Yes/No as true or false. Read-only, type and element-reference parameters are refused. "
                     + "One bad entry stops the whole call (nothing changes). The same element and parameter cannot appear twice. "
                     + "Example: {\"entries\":[{\"element\":12345,\"parameter\":\"Mark\",\"value\":\"D01\"},{\"element\":12346,\"parameter\":\"Mark\",\"value\":\"D02\"}]}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "entries" };
            var entry = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "element", Schema.IdValue("ElementId integer or UniqueId string.") },
                        { "parameter", Schema.Str("Instance parameter name as shown in Revit, or a shared parameter GUID.") },
                        { "value", new Dictionary<string, object>
                            {
                                { "type", new List<object> { "string", "number", "boolean" } },
                                { "description", "New value (mm / m2 / m3 / degrees; text; true/false)." }
                            }
                        }
                    }
                },
                { "required", new List<object> { "element", "parameter", "value" } },
                { "additionalProperties", false }
            };
            return new Dictionary<string, object>
            {
                { "entries", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "minItems", 1 }, { "maxItems", ModifyLimits.MaxBulkEntries }, { "items", entry },
                        { "description", "The changes: one {element, parameter, value} per change." }
                    }
                }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "entries" });
            List<BulkEntry> entries = BulkEntry.ParseList(Arg.Get(args, "entries"));

            var plan = new Plan();
            var seen = new HashSet<string>();
            bool numeric = false;
            foreach (BulkEntry en in entries)
            {
                string unit = null;
                PlanItem item = ParameterPlanner.PlanOne(doc, en.Element, en.Parameter, en.Value, ref unit);
                plan.Items.Add(item);
                if (item.Label != null) { item.Label += " [" + en.Parameter + "]"; }
                else { item.Label = "[" + en.Parameter + "]"; }
                if (unit != null) { numeric = true; }

                // The same element reached by ElementId in one entry and by UniqueId in another must not be set twice.
                if (item.Error == null && !seen.Add(item.ElementId + "|" + en.Parameter.ToLowerInvariant()))
                {
                    item.Error = "Entry " + en.Index + ": this element and parameter are already set by an earlier entry (given once by ElementId and once by UniqueId?).";
                }
                else if (item.Error != null)
                {
                    item.Error = "Entry " + en.Index + ": " + item.Error;
                }
            }
            if (numeric) { plan.Warnings.Add("Numeric values are in the unit of the parameter's kind: lengths mm, areas m2, volumes m3, angles degrees."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            return new Dictionary<string, object> { { "parametersSet", ParameterPlanner.Apply(plan) } };
        }
    }
}
