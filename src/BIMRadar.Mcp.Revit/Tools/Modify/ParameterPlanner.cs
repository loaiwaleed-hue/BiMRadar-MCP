using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>One instance-parameter change on one element, shared by set_parameter and set_parameter_bulk so both behave identically.</summary>
    internal static class ParameterPlanner
    {
        private sealed class Change
        {
            internal Parameter Parameter;
            internal object Storage;
            internal string ParameterName;
        }

        /// <summary>Resolves the element and the parameter and checks the value. Problems become the item's Error (the plan then refuses to apply).</summary>
        internal static PlanItem PlanOne(Document doc, IdRef r, string parameterName, object value, ref string unitLabel)
        {
            Element e = ElementResolver.Find(doc, r);
            if (e == null) { return ElementResolver.NotFound(r); }

            var item = new PlanItem
            {
                UniqueId = e.UniqueId,
                ElementId = ElementResolver.ValueOf(e.Id),
                Label = ElementResolver.LabelOf(e)
            };

            if (e is ElementType)
            {
                item.Error = "This is a type element. Only instance parameters can be set for now (type parameters come later).";
                return item;
            }

            Guid sharedGuid;
            bool bySharedGuid = Guid.TryParse(parameterName.Trim(), out sharedGuid);
            Parameter p = bySharedGuid ? e.get_Parameter(sharedGuid) : e.LookupParameter(parameterName);
            if (p == null)
            {
                item.Error = "Instance parameter '" + parameterName + "' not found on this element (it may be a type parameter).";
                return item;
            }
            if (p.IsReadOnly)
            {
                item.Error = "Parameter '" + p.Definition.Name + "' is read-only (built-in or calculated) and cannot be set.";
                return item;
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
            return item;
        }

        /// <summary>Sets every planned value (inside the runner's transaction). Returns how many parameters were set.</summary>
        internal static int Apply(Plan plan)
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
            return set;
        }
    }
}
