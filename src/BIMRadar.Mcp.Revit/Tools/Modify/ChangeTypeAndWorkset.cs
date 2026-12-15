using System;
using System.Collections.Generic;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>Changes the type of elements to one given type (set_element_type).</summary>
    internal sealed class ChangeType : WriteTool
    {
        private sealed class State { internal ElementId TypeId; internal List<ElementId> Ids = new List<ElementId>(); }

        public override string Name { get { return "change_type"; } }
        public override string ActionTitle { get { return "Change type"; } }

        public override string Description
        {
            get
            {
                return "Changes the type of up to " + ModifyLimits.MaxElements + " elements to ONE target type (type_id, from list_element_types). "
                     + "The type must be valid for EVERY element (same category / family rules as Revit's Type Selector); elements it does not fit are listed in the preview and block the apply. "
                     + "An inactive family type is activated first. Rarely (for example a wall type applied to a curtain panel) Revit creates a NEW element for the changed one: the result lists old and new ids. "
                     + "Example: {\"elements\":[12345,12346],\"type_id\":4321}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "type_id" };
            return new Dictionary<string, object>
            {
                { "elements", ModifyTargets.ElementsSchema() },
                { "type_id", Schema.IdValue("The target type: ElementId integer or UniqueId string (see list_element_types).") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "type_id" });
            List<IdRef> refs = ModifyTargets.ParseElements(args);
            IdRef typeRef = Arg.Id(args, "type_id", true).Value;

            var target = ElementResolver.Find(doc, typeRef) as ElementType;
            if (target == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'type_id' " + typeRef + " is not a type of the active document. Use list_element_types to get type ids.");
            }
            string targetText = (target.Category != null ? target.Category.Name : "(no category)") + ": " + FamilyAndName(target);

            var plan = new Plan();
            var state = new State { TypeId = target.Id };
            var seen = new HashSet<long>();
            foreach (IdRef r in refs)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r)); continue; }
                long id = ElementResolver.ValueOf(e.Id);
                if (!seen.Add(id)) { continue; }
                var item = new PlanItem { UniqueId = e.UniqueId, ElementId = id, Label = ElementResolver.LabelOf(e) };
                plan.Items.Add(item);

                if (e is ElementType) { item.Error = "This is a type, not a placed element."; continue; }
                if (!e.CanHaveTypeAssigned()) { item.Error = "This element has no changeable type."; continue; }

                Element current = doc.GetElement(e.GetTypeId());
                item.Before = current != null ? FamilyAndName(current as ElementType) : null;
                item.After = FamilyAndName(target);
                if (e.GetTypeId() == target.Id) { item.Unchanged = true; continue; }
                if (!e.IsValidType(target.Id))
                {
                    item.Error = "The type '" + targetText + "' is not valid for this element (its current type is '" + item.Before
                        + "'). Pick a type of the same category and kind; list_element_types shows the choices.";
                    continue;
                }
                state.Ids.Add(e.Id);
            }
            plan.State = state;
            plan.Warnings.Add("In rare cases Revit replaces the element by a new one (new id); the result lists old and new ids. Later steps of a batch refer to the ids as they are NOW.");
            return plan;
        }

        private static string FamilyAndName(ElementType t)
        {
            if (t == null) { return null; }
            string family = null;
            try { family = t.FamilyName; } catch (Exception) { }
            return string.IsNullOrEmpty(family) ? t.Name : family + " : " + t.Name;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;

            var symbol = doc.GetElement(s.TypeId) as FamilySymbol;
            if (symbol != null && !symbol.IsActive)
            {
                symbol.Activate();
                doc.Regenerate();
            }

            var changes = new List<object>();
            foreach (ElementId id in s.Ids)
            {
                Element e = doc.GetElement(id);
                if (e == null) { throw new InvalidOperationException("Element " + ElementResolver.ValueOf(id) + " disappeared while changing types."); }
                ElementId after = e.ChangeTypeId(s.TypeId);
                changes.Add(new Dictionary<string, object>
                {
                    { "from", ElementResolver.ValueOf(id) },
                    { "to", Ids.IsSet(after) ? Ids.Of(after) : ElementResolver.ValueOf(id) }
                });
            }
            return new Dictionary<string, object> { { "changed", changes.Count }, { "ids", changes } };
        }
    }

    /// <summary>Moves elements to another user workset. Only for workshared documents.</summary>
    internal sealed class SetWorkset : WriteTool
    {
        private sealed class State { internal int WorksetValue; internal List<ElementId> Ids = new List<ElementId>(); }

        public override string Name { get { return "set_workset"; } }
        public override string ActionTitle { get { return "Set workset"; } }

        public override string Description
        {
            get
            {
                return "Moves up to " + ModifyLimits.MaxElements + " elements to a user workset of a WORKSHARED model (refused clearly when the model is not workshared). "
                     + "workset_id is the workset's number; the preview always lists the user worksets (number, name, open, editable) and an unknown number is refused with that list. "
                     + "Elements owned by another user, types and elements without a workset are refused. Example: {\"elements\":[12345],\"workset_id\":7}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "workset_id" };
            return new Dictionary<string, object>
            {
                { "elements", ModifyTargets.ElementsSchema() },
                { "workset_id", Schema.Int("Number of the target user workset (the preview lists them; any wrong number is refused with the list).", 0) }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "workset_id" });
            if (!doc.IsWorkshared)
            {
                throw new RpcException(ErrorCodes.InvalidParams,
                    "This model is not workshared, so it has no worksets (Collaborate > Collaborate > Worksets turns worksharing on). Nothing was changed.");
            }
            List<IdRef> refs = ModifyTargets.ParseElements(args);
            object wsRaw = Arg.Get(args, "workset_id");

            var worksets = new List<Workset>(new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets());
            var listing = new StringBuilder();
            for (int i = 0; i < worksets.Count && i < 50; i++)
            {
                Workset w = worksets[i];
                if (i > 0) { listing.Append("; "); }
                listing.Append(w.Id.IntegerValue).Append(" = ").Append(w.Name).Append(w.IsOpen ? "" : " (closed)").Append(w.IsEditable ? "" : " (not editable by you)");
            }
            if (worksets.Count > 50) { listing.Append("; ... " + (worksets.Count - 50) + " more"); }

            Workset target = null;
            if (wsRaw != null)
            {
                int wanted = MmArgs.Whole(wsRaw, "workset_id", 0, int.MaxValue);
                foreach (Workset w in worksets) { if (w.Id.IntegerValue == wanted) { target = w; break; } }
            }
            if (target == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'workset_id' is not a user workset of this model. User worksets: " + listing + ".");
            }
            if (!target.IsOpen)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Workset '" + target.Name + "' is closed; open it in Revit first (Worksets dialog).");
            }
            if (!target.IsEditable && !string.IsNullOrEmpty(target.Owner) && !string.Equals(target.Owner, doc.Application.Username, StringComparison.OrdinalIgnoreCase))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Workset '" + target.Name + "' is owned by '" + target.Owner + "'; ask them to relinquish it first.");
            }

            var plan = new Plan();
            var state = new State { WorksetValue = target.Id.IntegerValue };
            var seen = new HashSet<long>();
            foreach (IdRef r in refs)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r)); continue; }
                long id = ElementResolver.ValueOf(e.Id);
                if (!seen.Add(id)) { continue; }
                var item = new PlanItem { UniqueId = e.UniqueId, ElementId = id, Label = ElementResolver.LabelOf(e) };
                plan.Items.Add(item);

                if (e is ElementType) { item.Error = "Types have no workset."; continue; }
                Parameter p = e.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                if (p == null || p.IsReadOnly) { item.Error = "This element has no workset that can be changed."; continue; }

                Workset current = doc.GetWorksetTable().GetWorkset(e.WorksetId);
                item.Before = current != null ? current.Name : null;
                item.After = target.Name;
                if (e.WorksetId.IntegerValue == target.Id.IntegerValue) { item.Unchanged = true; continue; }

                CheckoutStatus status = WorksharingUtils.GetCheckoutStatus(doc, e.Id);
                if (status == CheckoutStatus.OwnedByOtherUser)
                {
                    item.Error = "Another user has this element checked out; it cannot be changed until they relinquish it.";
                    continue;
                }
                state.Ids.Add(e.Id);
            }
            plan.Warnings.Add("User worksets: " + listing + ".");
            plan.State = state;
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            foreach (ElementId id in s.Ids)
            {
                Element e = doc.GetElement(id);
                Parameter p = e == null ? null : e.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                if (p == null || !p.Set(s.WorksetValue))
                {
                    throw new InvalidOperationException("Revit refused to move element " + ElementResolver.ValueOf(id) + " to the workset (it may be owned by another user).");
                }
            }
            return new Dictionary<string, object> { { "moved", s.Ids.Count } };
        }
    }
}
