using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.ViewTools
{
    /// <summary>Which view a view tool works on, and whether that view can take the change.</summary>
    internal static class ViewTarget
    {
        /// <summary>Most elements one view-state call may name (previews list every element, so the size is bounded).</summary>
        internal const int MaxElements = 1000;

        /// <summary>view_id when given, else the active view.</summary>
        internal static View Resolve(Document doc, Dictionary<string, object> args)
        {
            IdRef? r = Arg.Id(args, "view_id", false);
            if (r.HasValue)
            {
                Element e = ElementResolver.Find(doc, r.Value);
                var v = e as View;
                if (v == null)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'view_id' " + r.Value + " is not a view of the active document. Use list_views to get view ids.");
                }
                return v;
            }
            View active = doc.ActiveView;
            if (active == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "There is no active view. Pass view_id (see list_views).");
            }
            return active;
        }

        /// <summary>Null when elements can be hidden / isolated / coloured in this view; otherwise the reason.</summary>
        internal static string Problem(View v)
        {
            if (v.IsTemplate) { return "View '" + v.Name + "' is a view template. Choose a real view (list_views)."; }
            if (v is ViewSheet) { return "View '" + v.Name + "' is a sheet; elements cannot be hidden or coloured on a sheet. Choose the view placed on it."; }
            if (v is ViewSchedule) { return "View '" + v.Name + "' is a schedule; it has no element graphics to change."; }
            return null;
        }

        internal static View ResolveUsable(Document doc, Dictionary<string, object> args)
        {
            View v = Resolve(doc, args);
            string problem = Problem(v);
            if (problem != null) { throw new RpcException(ErrorCodes.InvalidParams, problem); }
            return v;
        }

        internal static Dictionary<string, object> Describe(View v)
        {
            return new Dictionary<string, object> { { "id", Ids.Of(v.Id) }, { "name", v.Name }, { "type", v.ViewType.ToString() } };
        }

        internal static PlanItem ItemFor(Element e)
        {
            return new PlanItem { UniqueId = e.UniqueId, ElementId = Ids.Of(e.Id), Label = ElementResolver.LabelOf(e) };
        }

        /// <summary>Resolves the element ids into plan items; missing ids and element types are item errors (the plan then refuses to apply).</summary>
        internal static List<KeyValuePair<PlanItem, Element>> ResolveElements(Document doc, Plan plan, IList<IdRef> refs)
        {
            var found = new List<KeyValuePair<PlanItem, Element>>();
            foreach (IdRef r in refs)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r)); continue; }
                PlanItem item = ItemFor(e);
                plan.Items.Add(item);
                if (e is ElementType)
                {
                    item.Error = "This is a type, not an element in a view.";
                    continue;
                }
                found.Add(new KeyValuePair<PlanItem, Element>(item, e));
            }
            return found;
        }
    }

    /// <summary>What a view-state plan needs at apply time.</summary>
    internal sealed class ViewPlanState
    {
        internal View View;
        internal List<ElementId> ElementIds = new List<ElementId>();
    }

    /// <summary>
    /// Temporarily isolates elements in a view (Revit's Temporary Hide/Isolate mode). It is a view mode, not a model change, but Revit
    /// needs a transaction for it, so it runs through the shared write helper like every other state change (see docs/decisions/T5-view-state.md).
    /// </summary>
    internal sealed class IsolateElements : WriteTool
    {
        public override string Name { get { return "isolate_elements"; } }
        public override string ActionTitle { get { return "Isolate elements"; } }

        public override string Description
        {
            get
            {
                return "Temporarily isolates elements in a view: only the given elements (and nothing else) stay visible, like Revit's Temporary Hide/Isolate. "
                     + "Undo it with reset_isolate. Elements are given by ID only (ElementId integers or UniqueId strings), at most " + ViewTarget.MaxElements + ". "
                     + "view_id is optional (default: the active view). Every element must be visible in that view. Replaces an isolate that is already active. "
                     + "Groups: include the group's members as well. Example: {\"elements\":[12345,12346]}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements" };
            return new Dictionary<string, object>
            {
                { "elements", Schema.IdList("Element IDs to keep visible: ElementId integers or UniqueId strings.", ViewTarget.MaxElements) },
                { "view_id", Schema.IdValue("View to isolate in (default: the active view).") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "view_id" });
            List<IdRef> refs = IdRef.ParseList(Arg.Get(args, "elements"), ViewTarget.MaxElements);
            View view = ViewTarget.ResolveUsable(doc, args);

            var plan = new Plan();
            List<KeyValuePair<PlanItem, Element>> found = ViewTarget.ResolveElements(doc, plan, refs);

            var usable = new List<KeyValuePair<PlanItem, Element>>();
            foreach (var kv in found)
            {
                if (kv.Value.Category == null) { kv.Key.Error = "This element has no category and cannot be isolated."; continue; }
                usable.Add(kv);
            }

            if (usable.Count > 0)
            {
                var idList = usable.Select(kv => kv.Value.Id).ToList();
                var visible = new HashSet<long>(new FilteredElementCollector(doc, view.Id).WherePasses(new ElementIdSetFilter(idList)).ToElementIds().Select(id => Ids.Of(id)));
                foreach (var kv in usable)
                {
                    if (!visible.Contains(kv.Key.ElementId))
                    {
                        kv.Key.Error = "Not visible in view '" + view.Name + "' (hidden, on another level or outside the view range), so it cannot be isolated there.";
                        continue;
                    }
                    kv.Key.Before = "visible";
                    kv.Key.After = "isolated";
                }
            }

            var state = new ViewPlanState { View = view };
            foreach (var kv in usable) { if (kv.Key.Error == null) { state.ElementIds.Add(kv.Value.Id); } }
            plan.State = state;
            plan.Warnings.Add("View: " + view.Name + " (" + view.ViewType + "). A temporary isolate is a view mode: reset it with reset_isolate.");
            if (view.IsTemporaryHideIsolateActive()) { plan.Warnings.Add("A temporary hide/isolate is already active in this view; it will be replaced."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var state = (ViewPlanState)plan.State;
            if (state.View.IsTemporaryHideIsolateActive()) { state.View.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate); }
            state.View.IsolateElementsTemporary(state.ElementIds);
            return new Dictionary<string, object> { { "isolated", state.ElementIds.Count }, { "view", ViewTarget.Describe(state.View) } };
        }
    }

    /// <summary>Ends the temporary hide/isolate mode of a view.</summary>
    internal sealed class ResetIsolate : WriteTool
    {
        public override string Name { get { return "reset_isolate"; } }
        public override string ActionTitle { get { return "Reset isolate"; } }

        public override string Description
        {
            get
            {
                return "Ends Revit's Temporary Hide/Isolate mode in a view, so everything is visible again as before isolate_elements. "
                     + "view_id is optional (default: the active view). Does nothing when no temporary isolate is active. Example: {} or {\"view_id\":12345}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object> { { "view_id", Schema.IdValue("View to reset (default: the active view).") } };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "view_id" });
            View view = ViewTarget.ResolveUsable(doc, args);

            bool active = view.IsTemporaryHideIsolateActive();
            var plan = new Plan();
            plan.Items.Add(new PlanItem
            {
                UniqueId = view.UniqueId, ElementId = Ids.Of(view.Id), Label = "View: " + view.Name,
                Before = active ? "temporary hide/isolate active" : "no temporary hide/isolate",
                After = "no temporary hide/isolate",
                Unchanged = !active
            });
            plan.State = new ViewPlanState { View = view };
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var state = (ViewPlanState)plan.State;
            state.View.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
            return new Dictionary<string, object> { { "view", ViewTarget.Describe(state.View) } };
        }
    }

    /// <summary>Shared logic of hide_elements and unhide_elements (permanent, per view, until undone or unhidden).</summary>
    internal abstract class VisibilityTool : WriteTool
    {
        protected abstract bool Hiding { get; }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements" };
            return new Dictionary<string, object>
            {
                { "elements", Schema.IdList("Element IDs: ElementId integers or UniqueId strings.", ViewTarget.MaxElements) },
                { "view_id", Schema.IdValue("View to change (default: the active view).") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "view_id" });
            List<IdRef> refs = IdRef.ParseList(Arg.Get(args, "elements"), ViewTarget.MaxElements);
            View view = ViewTarget.ResolveUsable(doc, args);

            var plan = new Plan();
            var state = new ViewPlanState { View = view };
            foreach (var kv in ViewTarget.ResolveElements(doc, plan, refs))
            {
                PlanItem item = kv.Key;
                Element e = kv.Value;
                bool hidden = e.IsHidden(view);
                item.Before = hidden ? "hidden" : "visible";
                item.After = Hiding ? "hidden" : "visible";
                if (Hiding && !hidden && !e.CanBeHidden(view))
                {
                    item.Error = "This element cannot be hidden in view '" + view.Name + "' (for example a group, a constraint or a link).";
                    continue;
                }
                if (hidden == Hiding) { item.Unchanged = true; continue; }
                state.ElementIds.Add(e.Id);
            }
            plan.State = state;
            plan.Warnings.Add("View: " + view.Name + " (" + view.ViewType + "). " + (Hiding
                ? "The elements stay hidden in this view until unhide_elements (or undo)."
                : "Only elements hidden one by one are revealed; categories or filters that hide them stay as they are."));
            return plan;
        }
    }

    internal sealed class HideElements : VisibilityTool
    {
        public override string Name { get { return "hide_elements"; } }
        public override string ActionTitle { get { return "Hide elements"; } }
        protected override bool Hiding { get { return true; } }

        public override string Description
        {
            get
            {
                return "Hides elements in a view permanently (Revit's Hide in View > Elements) until unhide_elements or Undo. "
                     + "Elements are given by ID only (ElementId integers or UniqueId strings), at most " + ViewTarget.MaxElements + ". "
                     + "view_id is optional (default: the active view). Elements that are already hidden are skipped. Example: {\"elements\":[12345]}.";
            }
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var state = (ViewPlanState)plan.State;
            state.View.HideElements(state.ElementIds);
            return new Dictionary<string, object> { { "hidden", state.ElementIds.Count }, { "view", ViewTarget.Describe(state.View) } };
        }
    }

    internal sealed class UnhideElements : VisibilityTool
    {
        public override string Name { get { return "unhide_elements"; } }
        public override string ActionTitle { get { return "Unhide elements"; } }
        protected override bool Hiding { get { return false; } }

        public override string Description
        {
            get
            {
                return "Reveals elements that were hidden in a view with hide_elements (or Revit's Hide in View > Elements). "
                     + "Elements are given by ID only (ElementId integers or UniqueId strings), at most " + ViewTarget.MaxElements + ". "
                     + "view_id is optional (default: the active view). Elements that are not hidden are skipped. Example: {\"elements\":[12345]}.";
            }
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var state = (ViewPlanState)plan.State;
            state.View.UnhideElements(state.ElementIds);
            return new Dictionary<string, object> { { "unhidden", state.ElementIds.Count }, { "view", ViewTarget.Describe(state.View) } };
        }
    }
}
