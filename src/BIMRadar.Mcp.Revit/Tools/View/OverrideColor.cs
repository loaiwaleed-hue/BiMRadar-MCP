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
    /// <summary>
    /// Colours elements in ONE view (view-level graphic overrides, the same thing as Override Graphics by Element): one colour for a list of elements,
    /// or one colour per distinct value of a parameter for a whole category, with a legend. Can also clear the colours it set.
    /// </summary>
    internal sealed class OverrideColor : WriteTool
    {
        public override string Name { get { return "override_color"; } }
        public override string ActionTitle { get { return "Override colours"; } }

        public override string Description
        {
            get
            {
                return "Colours elements in a view with graphic overrides (projection lines and surface, plus the cut pattern when include_cut is true, solid fill). Three modes: "
                     + "(1) {\"elements\":[ids],\"color\":\"#E6194B\"}: one colour for the given elements (at most " + ViewTarget.MaxElements + "); "
                     + "(2) {\"color_by_parameter\":{\"category\":\"Doors\",\"parameter\":\"Fire Rating\"}}: every distinct value of the parameter gets its own colour on all elements of that category visible in the view "
                     + "(at most " + ColorPalette.MaxGroups + " distinct values and " + ViewTarget.MaxElements + " elements); the result has a legend (value, colour, count; empty values are '" + ColorPalette.EmptyLabel + "'); "
                     + "(3) {\"clear_overrides\":true,\"elements\":[ids]} or {\"clear_overrides\":true,\"category\":\"Doors\"}: removes those colours again. "
                     + "color is #RRGGBB or r,g,b. Elements are given by ID only. view_id is optional (default: the active view). Only this view changes, not the elements.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "elements", Schema.IdList("Element IDs to colour or clear: ElementId integers or UniqueId strings.", ViewTarget.MaxElements) },
                { "color", Schema.Str("Colour for the elements: #RRGGBB or r,g,b.") },
                { "color_by_parameter", new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "description", "Colour every element of a category by the value of one parameter." },
                        { "properties", new Dictionary<string, object>
                            {
                                { "category", Schema.Str("BuiltInCategory name (OST_Doors, Doors) or display name.") },
                                { "parameter", Schema.Str("Parameter name as shown in Revit (instance first, then type).") }
                            }
                        },
                        { "required", new List<object> { "category", "parameter" } },
                        { "additionalProperties", false }
                    }
                },
                { "clear_overrides", Schema.Bool("true: remove the colour overrides of the given elements (or of the whole category).", false) },
                { "category", Schema.Str("With clear_overrides only: clear every element of this category visible in the view.") },
                { "include_cut", Schema.Bool("true (default): also colour the cut pattern, so walls and floors cut in plans and sections show the colour.", true) },
                { "view_id", Schema.IdValue("View to change (default: the active view).") }
            };
        }

        private sealed class Change
        {
            internal ElementId Id;
            internal Rgb? Color;      // null = clear
        }

        private sealed class State
        {
            internal View View;
            internal ElementId SolidFillId;      // null when the model has no solid drafting fill pattern
            internal bool IncludeCut;
            internal List<object> Legend;        // by-parameter mode only
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "color", "color_by_parameter", "clear_overrides", "category", "include_cut", "view_id" });
            View view = ViewTarget.ResolveUsable(doc, args);

            bool clear = Arg.Flag(args, "clear_overrides", false);
            bool includeCut = Arg.Flag(args, "include_cut", true);
            string colorText = Arg.Text(args, "color", false);
            object cbpRaw = Arg.Get(args, "color_by_parameter");
            object elementsRaw = Arg.Get(args, "elements");
            string categoryText = Arg.Text(args, "category", false);

            Rgb? single = null;
            if (clear)
            {
                if (colorText != null || cbpRaw != null) { throw Bad("clear_overrides cannot be combined with color or color_by_parameter."); }
                if ((elementsRaw == null) == (categoryText == null)) { throw Bad("With clear_overrides give exactly one of 'elements' or 'category'."); }
            }
            else if (cbpRaw != null)
            {
                if (colorText != null || elementsRaw != null || categoryText != null)
                {
                    throw Bad("color_by_parameter colours a whole category; do not combine it with color, elements or category.");
                }
            }
            else
            {
                if (elementsRaw == null || colorText == null) { throw Bad("Give either {elements, color}, {color_by_parameter} or {clear_overrides with elements or category}."); }
                if (categoryText != null) { throw Bad("'category' is only used together with clear_overrides."); }
                single = Rgb.Parse(colorText);
                if (!single.HasValue) { throw Bad("'color' must be #RRGGBB or r,g,b (for example #E6194B or 230,25,75)."); }
            }

            var plan = new Plan();
            var changes = new List<KeyValuePair<PlanItem, Element>>();
            string parameterName = null;
            if (elementsRaw != null)
            {
                List<IdRef> refs = IdRef.ParseList(elementsRaw, ViewTarget.MaxElements);
                changes = ViewTarget.ResolveElements(doc, plan, refs);
            }
            else
            {
                string categoryArg = categoryText;
                if (cbpRaw != null)
                {
                    var cbp = cbpRaw as Dictionary<string, object>;
                    if (cbp == null) { throw Bad("'color_by_parameter' must be an object {category, parameter}."); }
                    foreach (string key in cbp.Keys)
                    {
                        if (key != "category" && key != "parameter") { throw Bad("Unknown key '" + key + "' in color_by_parameter. Expected: category, parameter."); }
                    }
                    categoryArg = Arg.Text(cbp, "category", true);
                    parameterName = Arg.Text(cbp, "parameter", true);
                }
                string display;
                BuiltInCategory bic = CategoryResolver.Resolve(doc, categoryArg, out display);
                foreach (Element e in new FilteredElementCollector(doc, view.Id).OfCategory(bic).WhereElementIsNotElementType())
                {
                    if (changes.Count >= ViewTarget.MaxElements)
                    {
                        throw Bad("More than " + ViewTarget.MaxElements + " " + display + " elements are visible in view '" + view.Name
                            + "'. Narrow it down: use a more specific view or name the elements with 'elements'.");
                    }
                    PlanItem item = ViewTarget.ItemFor(e);
                    plan.Items.Add(item);
                    changes.Add(new KeyValuePair<PlanItem, Element>(item, e));
                }
                if (changes.Count == 0) { plan.Warnings.Add("No " + display + " elements are visible in view '" + view.Name + "'."); }
            }

            // Which colour does every element get?
            var colorOf = new Dictionary<long, Rgb?>();
            List<object> legend = null;
            if (clear)
            {
                foreach (var kv in changes) { colorOf[kv.Key.ElementId] = null; }
            }
            else if (single.HasValue)
            {
                foreach (var kv in changes) { colorOf[kv.Key.ElementId] = single; }
            }
            else
            {
                var typeCache = new Dictionary<long, Element>();
                var valueOf = new Dictionary<long, string>();
                foreach (var kv in changes) { valueOf[kv.Key.ElementId] = ParamValue.Display(ParamValue.Find(doc, kv.Value, parameterName, typeCache)); }
                List<KeyValuePair<string, Rgb>> palette = ColorPalette.Assign(valueOf.Values);
                var byLabel = new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase);
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in palette) { byLabel[p.Key] = p.Value; counts[p.Key] = 0; }
                foreach (var kv in changes)
                {
                    string v = valueOf[kv.Key.ElementId];
                    string label = string.IsNullOrWhiteSpace(v) ? ColorPalette.EmptyLabel : v.Trim();
                    colorOf[kv.Key.ElementId] = byLabel[label];
                    counts[label]++;
                }
                legend = new List<object>();
                foreach (var p in palette)
                {
                    legend.Add(new Dictionary<string, object> { { "value", p.Key }, { "color", p.Value.ToHex() }, { "count", counts[p.Key] } });
                }
                plan.Warnings.Add("Legend (value = colour, count): " + string.Join("; ", palette.Select(p => p.Key + " = " + p.Value.ToHex() + " (" + counts[p.Key] + ")").ToArray()));
            }

            ElementId solid = changes.Count > 0 && !clear ? FindSolidFill(doc) : null;
            if (!clear && changes.Count > 0 && solid == null)
            {
                plan.Warnings.Add("This model has no solid drafting fill pattern, so only the line colours are overridden (no solid surface colour).");
            }

            foreach (var kv in changes)
            {
                PlanItem item = kv.Key;
                Rgb? target = colorOf[item.ElementId];
                OverrideGraphicSettings current = view.GetElementOverrides(kv.Value.Id);
                string before = ColorOf(current);
                item.Before = before ?? "none";
                item.After = target.HasValue ? target.Value.ToHex() : "none";
                item.Unchanged = target.HasValue ? string.Equals(before, target.Value.ToHex(), StringComparison.OrdinalIgnoreCase) : before == null;
                item.State = new Change { Id = kv.Value.Id, Color = target };
            }

            plan.Warnings.Add("View: " + view.Name + " (" + view.ViewType + "). Only this view's graphics change, not the elements.");
            plan.State = new State { View = view, SolidFillId = solid, IncludeCut = includeCut, Legend = legend };
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var state = (State)plan.State;
            int colored = 0, cleared = 0;
            foreach (PlanItem item in plan.Items)
            {
                if (item.Unchanged || item.Error != null) { continue; }
                var change = (Change)item.State;
                OverrideGraphicSettings ogs = state.View.GetElementOverrides(change.Id);
                if (change.Color.HasValue)
                {
                    Color c = new Color(change.Color.Value.R, change.Color.Value.G, change.Color.Value.B);
                    ogs.SetProjectionLineColor(c);
                    ogs.SetSurfaceForegroundPatternColor(c);
                    if (state.SolidFillId != null) { ogs.SetSurfaceForegroundPatternId(state.SolidFillId); }
                    if (state.IncludeCut)
                    {
                        ogs.SetCutLineColor(c);
                        ogs.SetCutForegroundPatternColor(c);
                        if (state.SolidFillId != null) { ogs.SetCutForegroundPatternId(state.SolidFillId); }
                    }
                    colored++;
                }
                else
                {
                    Color none = Color.InvalidColorValue;
                    ogs.SetProjectionLineColor(none);
                    ogs.SetSurfaceForegroundPatternColor(none);
                    ogs.SetSurfaceForegroundPatternId(ElementId.InvalidElementId);
                    ogs.SetCutLineColor(none);
                    ogs.SetCutForegroundPatternColor(none);
                    ogs.SetCutForegroundPatternId(ElementId.InvalidElementId);
                    cleared++;
                }
                state.View.SetElementOverrides(change.Id, ogs);
            }

            var result = new Dictionary<string, object>();
            result["view"] = ViewTarget.Describe(state.View);
            if (cleared > 0) { result["cleared"] = cleared; }
            if (colored > 0) { result["colored"] = colored; }
            if (state.Legend != null) { result["legend"] = state.Legend; }
            return result;
        }

        private static RpcException Bad(string message)
        {
            return new RpcException(ErrorCodes.InvalidParams, message);
        }

        /// <summary>The colour an element currently has from this tool's kind of override (surface, then line, then cut), as #RRGGBB; null when none.</summary>
        private static string ColorOf(OverrideGraphicSettings ogs)
        {
            Color c = ogs.SurfaceForegroundPatternColor;
            if (c == null || !c.IsValid) { c = ogs.ProjectionLineColor; }
            if (c == null || !c.IsValid) { c = ogs.CutForegroundPatternColor; }
            if (c == null || !c.IsValid) { return null; }
            return new Rgb(c.Red, c.Green, c.Blue).ToHex();
        }

        /// <summary>The model's solid drafting fill pattern (any name or language), or null.</summary>
        private static ElementId FindSolidFill(Document doc)
        {
            foreach (FillPatternElement fpe in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                FillPattern fp = fpe.GetFillPattern();
                if (fp != null && fp.IsSolidFill && fp.Target == FillPatternTarget.Drafting) { return fpe.Id; }
            }
            return null;
        }
    }
}
