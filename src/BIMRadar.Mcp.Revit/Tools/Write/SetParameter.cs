using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Write
{
    /// <summary>
    /// Sets ONE instance parameter on one or more elements, addressed by ID. The reference write tool: it shows how
    /// a plan is built once (BuildPlan) and then either previewed or applied (Apply) by the shared runner.
    /// </summary>
    internal sealed class SetParameter : WriteTool
    {
        internal const int MaxElements = 500;

        public override string Name { get { return "set_parameter"; } }
        public override string ActionTitle { get { return "Set parameters"; } }

        public override string Description
        {
            get
            {
                return "Sets one INSTANCE parameter to the same value on up to " + MaxElements + " elements. "
                     + "Elements are given by ID only: ElementId integers or UniqueId strings (get them from a read tool); names are not accepted. "
                     + "'parameter' is the parameter name as shown in Revit (or a shared parameter GUID). "
                     + "Units in the value: lengths in mm, areas in m2, volumes in m3, angles in degrees, other numbers as they are; "
                     + "text as a string; Yes/No as true or false. Read-only parameters, type parameters and element-reference parameters are refused. "
                     + "Example: {\"elements\":[12345,\"e3e052f9-0156-11d5-9301-0000863f27ad-0000b1f5\"],\"parameter\":\"Comments\",\"value\":\"checked\"} "
                     + "(first call without dry_run to see the preview).";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "parameter", "value" };
            return new Dictionary<string, object>
            {
                { "elements", new Dictionary<string, object>
                    {
                        { "type", "array" },
                        { "minItems", 1 },
                        { "maxItems", MaxElements },
                        { "items", new Dictionary<string, object> { { "type", new List<object> { "integer", "string" } } } },
                        { "description", "Element IDs: ElementId integers or UniqueId strings. Never names." }
                    }
                },
                { "parameter", new Dictionary<string, object>
                    {
                        { "type", "string" },
                        { "description", "Instance parameter name as shown in Revit, or a shared parameter GUID." }
                    }
                },
                { "value", new Dictionary<string, object>
                    {
                        { "type", new List<object> { "string", "number", "boolean" } },
                        { "description", "New value. Length in mm, area m2, volume m3, angle degrees; text as string; Yes/No as boolean." }
                    }
                }
            };
        }

        private sealed class Change
        {
            internal Parameter Parameter;
            internal object Storage;
            internal string ParameterName;
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);

            List<IdRef> ids = IdRef.ParseList(Get(args, "elements"), MaxElements);
            string parameterName = Get(args, "parameter") as string;
            if (string.IsNullOrWhiteSpace(parameterName))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'parameter' must be the name of an instance parameter.");
            }
            object value = Get(args, "value");
            if (value == null || !(value is string || value is long || value is double || value is bool))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'value' must be a string, a number or true/false.");
            }
            foreach (string key in args.Keys)
            {
                if (key != "elements" && key != "parameter" && key != "value")
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown argument '" + key + "'. Expected: elements, parameter, value, dry_run.");
                }
            }

            Guid sharedGuid;
            bool bySharedGuid = Guid.TryParse(parameterName.Trim(), out sharedGuid);

            var plan = new Plan();
            string unitLabel = null;
            foreach (IdRef r in ids)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r)); continue; }

                var item = new PlanItem
                {
                    UniqueId = e.UniqueId,
                    ElementId = ElementResolver.ValueOf(e.Id),
                    Label = ElementResolver.LabelOf(e)
                };
                plan.Items.Add(item);

                if (e is ElementType)
                {
                    item.Error = "This is a type element. Only instance parameters can be set for now (type parameters come later).";
                    continue;
                }

                Parameter p = bySharedGuid ? e.get_Parameter(sharedGuid) : e.LookupParameter(parameterName);
                if (p == null)
                {
                    item.Error = "Instance parameter '" + parameterName + "' not found on this element (it may be a type parameter).";
                    continue;
                }
                if (p.IsReadOnly)
                {
                    item.Error = "Parameter '" + p.Definition.Name + "' is read-only (built-in or calculated) and cannot be set.";
                    continue;
                }

                try
                {
                    object shown; bool unchanged;
                    object storage = ParameterValues.ToStorage(p, value, out shown, out unchanged);
                    item.Before = ParameterValues.Read(p);
                    item.After = shown;
                    item.Unchanged = unchanged;
                    item.State = new Change { Parameter = p, Storage = storage, ParameterName = p.Definition.Name };
                    if (unitLabel == null) { unitLabel = ParameterValues.Unit(p); }
                }
                catch (ArgumentException ex)
                {
                    item.Error = ex.Message;
                }
            }

            if (unitLabel != null) { plan.Warnings.Add("Numeric values for this parameter are in " + unitLabel + "."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            int set = 0;
            foreach (PlanItem item in plan.Items)
            {
                if (item.Unchanged || item.Error != null) { continue; }
                var c = (Change)item.State;
                if (!ParameterValues.Set(c.Parameter, c.Storage))
                {
                    throw new InvalidOperationException("Revit refused to set '" + c.ParameterName + "' on element " + item.ElementId + ".");
                }
                set++;
            }
            return new Dictionary<string, object> { { "parametersSet", set } };
        }

        private static object Get(Dictionary<string, object> args, string key)
        {
            object v;
            return args.TryGetValue(key, out v) ? v : null;
        }
    }
}
