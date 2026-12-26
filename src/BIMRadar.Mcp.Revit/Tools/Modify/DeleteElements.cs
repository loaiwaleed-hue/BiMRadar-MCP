using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>
    /// Deletes elements. Permission level DELETE (needs allowWrites and allowDelete). Revit also deletes whatever depends on them
    /// (hosted doors, tags, dimensions, instances of a deleted type, views of a deleted level ...); the preview lists those too.
    /// </summary>
    internal sealed class DeleteElements : WriteTool
    {
        private sealed class State
        {
            internal List<ElementId> Requested = new List<ElementId>();
            internal HashSet<long> Expected = new HashSet<long>();   // requested + dependents the preview showed
            internal bool Exact;                                    // true when the dependents come from a dry deletion, false when from the dependency query
            internal bool AcceptExtra;                              // the user agreed to more than the preview could list (dependency query only)
        }

        public override string Name { get { return "delete_elements"; } }
        public override string ActionTitle { get { return "Delete elements"; } }
        public override PermissionLevel Level { get { return PermissionLevel.Delete; } }

        public override string Description
        {
            get
            {
                return "Deletes up to " + ModifyLimits.MaxElements + " elements by ID. DANGEROUS: Revit also deletes everything that depends on them (hosted doors and windows, tags, dimensions, "
                     + "instances of a deleted type, views of a deleted level ...). The preview lists those dependent elements too ('ALSO DELETED' rows, at most " + ModifyLimits.MaxListedDependents
                     + " listed, the rest counted) and says how many extra elements will go; always show that count to the user before applying. "
                     + "Applying needs the switches '" + Switches.Delete + "' and '" + Switches.Writes + "' (" + Switches.Where + "). It is one undo step in this session, but a deleted element is not recoverable once the model is saved and closed, so treat it as hard to reverse. "
                     + "If Revit would delete more than the preview showed, the apply is cancelled, nothing changes and the extra ids are returned. In a workshared model the preview can miss some: look those ids up, show them to the user, "
                     + "and only if they agree apply again with accept_extra=true. Example: {\"elements\":[12345,12346]}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements" };
            return new Dictionary<string, object> { { "elements", ModifyTargets.ElementsSchema() },
                { "accept_extra", Schema.Bool("Workshared models only: true lets Revit delete more than the preview listed. Use it only after a cancelled apply, when the user has seen the extra elements and agreed.", false) } };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "accept_extra" });
            List<IdRef> refs = ModifyTargets.ParseElements(args);

            var plan = new Plan();
            var state = new State { AcceptExtra = Arg.Flag(args, "accept_extra", false) };
            var seen = new HashSet<long>();
            ElementId activeView = doc.ActiveView != null ? doc.ActiveView.Id : null;

            foreach (IdRef r in refs)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r)); continue; }
                long id = ElementResolver.ValueOf(e.Id);
                if (!seen.Add(id)) { continue; }
                var item = new PlanItem { UniqueId = e.UniqueId, ElementId = id, Label = ElementResolver.LabelOf(e), Before = "exists", After = "deleted" };
                plan.Items.Add(item);
                if (activeView != null && e.Id == activeView) { item.Error = "This is the active view; Revit cannot delete it. Open another view first."; continue; }
                state.Requested.Add(e.Id);
                state.Expected.Add(id);
            }

            if (state.Requested.Count > 0 && plan.ErrorCount == 0)
            {
                ICollection<ElementId> all = Dependents(doc, state.Requested, plan, out state.Exact);
                var extra = new List<Element>();
                foreach (ElementId id in all)
                {
                    long v = ElementResolver.ValueOf(id);
                    if (!state.Expected.Add(v)) { continue; }
                    Element e = doc.GetElement(id);
                    if (e != null) { extra.Add(e); }
                }

                var categories = new List<string>();
                int listed = 0;
                foreach (Element e in extra)
                {
                    categories.Add(e.Category != null ? e.Category.Name : null);
                    if (listed >= ModifyLimits.MaxListedDependents) { continue; }
                    listed++;
                    plan.Items.Add(new PlanItem
                    {
                        UniqueId = e.UniqueId,
                        ElementId = ElementResolver.ValueOf(e.Id),
                        Label = "ALSO DELETED (depends on a requested element): " + ElementResolver.LabelOf(e),
                        Before = "exists",
                        After = "deleted"
                    });
                }

                int pinned = 0;
                foreach (ElementId rid in state.Requested) { Element re = doc.GetElement(rid); if (re != null && re.Pinned) { pinned++; } }
                if (pinned > 0) { plan.Warnings.Add(pinned + " of the requested element(s) are PINNED; Revit deletes pinned elements without any warning."); }

                int requested = state.Requested.Count;
                string head = "WARNING, DELETE: " + requested + " requested element(s) and " + extra.Count + " EXTRA dependent element(s) will be deleted, " + (requested + extra.Count) + " in total.";
                if (extra.Count > 0) { head += " Extra: " + DeleteSummary.ByCategory(categories, 8) + "."; }
                plan.Warnings.Add(head);
                if (extra.Count > listed)
                {
                    plan.Warnings.Add("Only the first " + listed + " dependent elements are listed above; " + (extra.Count - listed) + " more are not shown.");
                }
                plan.Warnings.Add(state.Exact
                    ? "The dependent elements were found by asking Revit to delete and then rolling that back, so they are what Revit will really delete."
                    : "The dependent elements come from Revit's dependency query and may be incomplete; Revit may delete more than listed here. After applying, the result reports the real number.");
                plan.Warnings.Add("Hard to reverse: one Ctrl+Z restores everything in this session, but once the model is saved and closed (or synced) the elements are gone. Confirm with the user before applying.");
            }
            plan.State = state;
            return plan;
        }

        /// <summary>The requested elements plus everything Revit would delete with them.</summary>
        private static ICollection<ElementId> Dependents(Document doc, List<ElementId> requested, Plan plan, out bool exact)
        {
            // A workshared model must not be touched at all by a preview: even a rolled-back deletion could ask the central model
            // for ownership of the elements. There the (cheaper, less complete) dependency query is used.
            if (!doc.IsWorkshared)
            {
                try
                {
                    using (var t = new Transaction(doc, "BIMRadar: delete preview (rolled back)"))
                    {
                        if (t.Start() == TransactionStatus.Started)
                        {
                            try
                            {
                                ICollection<ElementId> deleted = doc.Delete(requested);
                                exact = true;
                                return new List<ElementId>(deleted);
                            }
                            finally
                            {
                                if (t.HasStarted()) { t.RollBack(); }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    plan.Warnings.Add("The dry deletion could not be done (" + ex.Message + "); dependents come from the dependency query instead.");
                }
            }

            exact = false;
            var set = new HashSet<long>();
            var result = new List<ElementId>();
            foreach (ElementId id in requested)
            {
                set.Add(ElementResolver.ValueOf(id));
                result.Add(id);
            }
            foreach (ElementId id in requested)
            {
                Element e = doc.GetElement(id);
                if (e == null) { continue; }
                try
                {
                    foreach (ElementId d in e.GetDependentElements(null))
                    {
                        if (set.Add(ElementResolver.ValueOf(d))) { result.Add(d); }
                    }
                }
                catch (Exception) { /* some elements have no dependency information */ }
            }
            return result;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            ICollection<ElementId> deleted = doc.Delete(s.Requested);

            var actual = new List<long>();
            foreach (ElementId id in deleted) { actual.Add(ElementResolver.ValueOf(id)); }

            List<long> unexpected = DeleteSummary.Unexpected(s.Expected, actual);
            // Throwing here rolls the whole write back, so nothing is deleted.
            if (unexpected.Count > 0 && (s.Exact || !s.AcceptExtra))
            {
                string text = "Revit would delete " + unexpected.Count + " more element(s) than the preview showed (ids: "
                    + string.Join(", ", unexpected.GetRange(0, Math.Min(50, unexpected.Count)).ConvertAll(x => x.ToString()).ToArray())
                    + (unexpected.Count > 50 ? ", ..." : "") + "). Cancelled; nothing was deleted. ";
                throw new InvalidOperationException(text + (s.Exact ? "Run the preview again."
                    : "Look these ids up and show them to the user; only if they agree, apply again with accept_extra=true."));
            }

            var result = new Dictionary<string, object>
            {
                { "requested", s.Requested.Count },
                { "deletedTotal", actual.Count },
                { "extraDeleted", Math.Max(0, actual.Count - s.Requested.Count) }
            };
            if (unexpected.Count > 0)
            {
                result["moreThanPreviewed"] = unexpected.Count;
                result["note"] = "Revit deleted " + unexpected.Count + " more element(s) than the preview listed (the preview used the dependency query). Ctrl+Z restores all of them.";
            }
            return result;
        }
    }
}
