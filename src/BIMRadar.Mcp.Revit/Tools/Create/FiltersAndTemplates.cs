using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Modify;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.CreateTools
{
    /// <summary>Creates a view filter (categories + one parameter rule) and optionally applies it to a view with visibility and colour.</summary>
    internal sealed class CreateViewFilter : CreateTool
    {
        private sealed class State
        {
            internal string Name;
            internal List<ElementId> Categories;
            internal ElementId ParameterId;
            internal RuleOperator Operator;
            internal StorageType Storage;
            internal object Value;           // storage value: string, int or double (internal units)
            internal ElementId ViewId;       // null: do not apply
            internal bool Visible;
            internal Rgb? Color;
        }

        public override string Name { get { return "create_view_filter"; } }
        public override string ActionTitle { get { return "Create view filter"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE parameter-based view filter: categories (up to " + CreateLimits.MaxFilterCategories + ", names as in query_elements) and one rule {parameter, operator, value}. "
                     + "operator is equals, contains (text parameters only), gt or lt. value uses the same units as set_parameter (mm, m2, degrees, plain numbers, text). "
                     + "The parameter must be filterable for ALL the categories and at least one element of those categories must exist (its parameter decides the value type). "
                     + "Optionally applies the filter to view_id: visible (default true) and color (#RRGGBB) set the filter's graphic override (lines and solid surface colour). "
                     + "A view template that controls filters can refuse this; the call then fails and rolls back. "
                     + "Example: {\"name\":\"Fire doors\",\"categories\":[\"OST_Doors\"],\"rule\":{\"parameter\":\"Fire Rating\",\"operator\":\"equals\",\"value\":\"60\"},\"view_id\":5002,\"color\":\"#FF0000\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "name", "categories", "rule" };
            var rule = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "parameter", Schema.Str("Parameter name as shown in Revit.") },
                        { "operator", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "equals", "contains", "gt", "lt" } } } },
                        { "value", new Dictionary<string, object> { { "type", new List<object> { "string", "number", "boolean" } }, { "description", "Value to compare with." } } }
                    } },
                { "required", new List<object> { "parameter", "operator", "value" } },
                { "additionalProperties", false }
            };
            return new Dictionary<string, object>
            {
                { "name", Schema.Str("Filter name; must not already be used by another filter.") },
                { "categories", new Dictionary<string, object> { { "type", "array" }, { "minItems", 1 }, { "maxItems", CreateLimits.MaxFilterCategories }, { "items", new Dictionary<string, object> { { "type", "string" } } },
                    { "description", "Categories the filter applies to." } } },
                { "rule", rule },
                { "view_id", Schema.IdValue("View to apply the filter to (optional).") },
                { "visible", Schema.Bool("Filter visibility in that view (default true).", true) },
                { "color", Schema.Str("Override colour #RRGGBB for lines and surfaces in that view (optional).") }
            };
        }

        private static string ParameterName(Document doc, ElementId id)
        {
            long v = Ids.Of(id);
            if (v < 0 && v >= int.MinValue)
            {
                try { return LabelUtils.GetLabelFor((BuiltInParameter)(int)v); } catch (Exception) { return null; }
            }
            var pe = doc.GetElement(id) as ParameterElement;
            return pe != null ? pe.Name : null;
        }

        private static Parameter SampleParameter(Document doc, ICollection<ElementId> categories, ElementId parameterId, string name)
        {
            long v = Ids.Of(parameterId);
            bool builtIn = v < 0 && v >= int.MinValue;
            var typeCache = new Dictionary<long, Element>();
            int looked = 0;
            foreach (Element e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(categories)).WhereElementIsNotElementType())
            {
                if (++looked > 2000) { break; }
                Parameter p = builtIn ? e.get_Parameter((BuiltInParameter)(int)v) : null;
                if (p == null) { p = ParamValue.Find(doc, e, name, typeCache); }
                if (p != null) { return p; }
            }
            return null;
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            string name = CreateHelp.RequiredName(args, "name");

            var rawCats = Arg.Get(args, "categories") as List<object>;
            if (rawCats == null || rawCats.Count == 0 || rawCats.Count > CreateLimits.MaxFilterCategories)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'categories' must be a list of 1 to " + CreateLimits.MaxFilterCategories + " category names.");
            }
            var catIds = new List<ElementId>();
            var catNames = new List<object>();
            var seenCats = new HashSet<long>();
            foreach (object o in rawCats)
            {
                string display;
                BuiltInCategory bic = CategoryResolver.Resolve(doc, o as string ?? "", out display);
                var id = new ElementId(bic);
                if (seenCats.Add(Ids.Of(id))) { catIds.Add(id); catNames.Add(display); }
            }
            ICollection<ElementId> filterableCategories = ParameterFilterUtilities.GetAllFilterableCategories();
            var filterableValues = new HashSet<long>();
            foreach (ElementId fc in filterableCategories) { filterableValues.Add(Ids.Of(fc)); }
            for (int i = 0; i < catIds.Count; i++)
            {
                if (!filterableValues.Contains(Ids.Of(catIds[i])))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "The category '" + catNames[i] + "' cannot be used in a view filter.");
                }
            }

            var rule = Arg.Get(args, "rule") as Dictionary<string, object>;
            if (rule == null) { throw new RpcException(ErrorCodes.InvalidParams, "'rule' must be an object {parameter, operator, value}."); }
            foreach (string k in rule.Keys)
            {
                if (k != "parameter" && k != "operator" && k != "value") { throw new RpcException(ErrorCodes.InvalidParams, "'rule' has an unknown key '" + k + "'. Expected: parameter, operator, value."); }
            }
            string paramName = Arg.Text(rule, "parameter", true);
            RuleOperator op = FilterRules.ParseOperator(Arg.Text(rule, "operator", true));
            object value = Arg.Get(rule, "value");
            if (value == null || !(value is string || value is long || value is double || value is bool))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'rule.value' must be a string, a number or true/false.");
            }

            // The parameter must be filterable for every category.
            ElementId paramId = null;
            var filterable = ParameterFilterUtilities.GetFilterableParametersInCommon(doc, catIds);
            var available = new List<string>();
            foreach (ElementId pid in filterable)
            {
                string n = ParameterName(doc, pid);
                if (n == null) { continue; }
                available.Add(n);
                if (paramId == null && string.Equals(n, paramName, StringComparison.OrdinalIgnoreCase)) { paramId = pid; }
            }
            if (paramId == null)
            {
                available = available.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                throw new RpcException(ErrorCodes.InvalidParams, "'" + paramName + "' is not a parameter that a filter can use for all of these categories. Filterable parameters: "
                    + string.Join(", ", available.Take(CreateLimits.MaxListedNames).ToArray()) + (available.Count > CreateLimits.MaxListedNames ? ", ... (" + available.Count + " in total)" : "") + ".");
            }

            Parameter sample = SampleParameter(doc, catIds, paramId, paramName);
            if (sample == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "No element of these categories has the parameter '" + paramName
                    + "' yet, so its value type cannot be determined. Place at least one element first.");
            }
            string kind;
            switch (sample.StorageType)
            {
                case StorageType.String: kind = "string"; break;
                case StorageType.Integer: kind = "integer"; break;
                case StorageType.Double: kind = "number"; break;
                default:
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + paramName + "' stores element references; this tool cannot build a rule for that kind of parameter.");
            }
            string opProblem = FilterRules.CheckOperator(op, kind, paramName);
            if (opProblem != null) { throw new RpcException(ErrorCodes.InvalidParams, opProblem); }

            object storage, shown;
            bool unchanged;
            try { storage = ParameterValues.ToStorage(sample, value, out shown, out unchanged); }
            catch (ArgumentException ex) { throw new RpcException(ErrorCodes.InvalidParams, "'rule.value': " + ex.Message); }

            // Optional application to a view.
            View view = CreateHelp.Optional<View>(doc, args, "view_id", "a view");
            Rgb? color = null;
            if (Arg.Get(args, "color") != null)
            {
                color = Rgb.Parse(Arg.Text(args, "color", true));
                if (!color.HasValue) { throw new RpcException(ErrorCodes.InvalidParams, "'color' must be #RRGGBB, #RGB or 'r,g,b'."); }
            }
            bool visible = Arg.Flag(args, "visible", true);
            if (view == null && (color.HasValue || Arg.Get(args, "visible") != null))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'visible' and 'color' need 'view_id'.");
            }
            string viewProblem = null;
            if (view != null)
            {
                if (view is ViewSheet) { viewProblem = "View '" + view.Name + "' is a sheet; filters apply to model views."; }
                else if (view is ViewSchedule) { viewProblem = "View '" + view.Name + "' is a schedule; filters apply to model views."; }
                else if (!view.AreGraphicsOverridesAllowed()) { viewProblem = "View '" + view.Name + "' does not allow graphic overrides."; }
            }

            var state = new State
            {
                Name = name, Categories = catIds, ParameterId = paramId, Operator = op, Storage = sample.StorageType, Value = storage,
                ViewId = view != null ? view.Id : null, Visible = visible, Color = color
            };
            Plan plan = CreateHelp.NewPlan("NEW View filter: " + name, CreateHelp.Dict(
                "name", name, "categories", catNames, "rule", CreateHelp.Dict("parameter", paramName, "operator", op.ToString(), "value", shown),
                "applyToView", view != null ? view.Name : null, "visible", view != null ? (object)visible : null, "color", color.HasValue ? color.Value.ToHex() : null), state);
            if (viewProblem != null) { plan.Items[0].Error = viewProblem; }

            var existing = new FilteredElementCollector(doc).OfClass(typeof(FilterElement)).Cast<FilterElement>().Select(f => f.Name);
            CreateHelp.CheckNameFree(plan, plan.Items[0], existing, name, "filter");
            if (view != null && view.ViewTemplateId != null && Ids.IsSet(view.ViewTemplateId))
            {
                plan.Warnings.Add("View '" + view.Name + "' uses a view template; if the template controls filters, Revit refuses the change and the call is rolled back.");
            }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;

            FilterRule rule = MakeRule(s);
            ParameterFilterElement filter = ParameterFilterElement.Create(doc, s.Name, s.Categories, new ElementParameterFilter(rule));
            var created = new List<Element> { filter };

            var extra = new Dictionary<string, object>();
            if (s.ViewId != null)
            {
                var view = (View)doc.GetElement(s.ViewId);
                try { view.AddFilter(filter.Id); }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex)
                {
                    throw new RpcException(ErrorCodes.ToolFailed, "Revit would not add the filter to view '" + view.Name + "' (its categories may not be shown in that view, or a view template controls its filters): " + ex.Message);
                }
                view.SetFilterVisibility(filter.Id, s.Visible);
                if (s.Color.HasValue)
                {
                    var c = new Color(s.Color.Value.R, s.Color.Value.G, s.Color.Value.B);
                    var ogs = new OverrideGraphicSettings();
                    ogs.SetProjectionLineColor(c);
                    ogs.SetCutLineColor(c);
                    ogs.SetSurfaceForegroundPatternColor(c);
                    ogs.SetCutForegroundPatternColor(c);
                    ElementId solid = SolidFill(doc);
                    if (solid != null) { ogs.SetSurfaceForegroundPatternId(solid); ogs.SetCutForegroundPatternId(solid); }
                    view.SetFilterOverrides(filter.Id, ogs);
                }
                extra["appliedToView"] = ViewTools.ViewTarget.Describe(view);
            }
            return CreateHelp.Result(created, extra);
        }

        private static FilterRule MakeRule(State s)
        {
            ElementId p = s.ParameterId;
            switch (s.Storage)
            {
                case StorageType.String:
                {
                    string v = (string)s.Value;
                    switch (s.Operator)
                    {
#if R23_OR_GREATER
                        case RuleOperator.Equals: return ParameterFilterRuleFactory.CreateEqualsRule(p, v);
                        case RuleOperator.Contains: return ParameterFilterRuleFactory.CreateContainsRule(p, v);
                        case RuleOperator.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(p, v);
                        default: return ParameterFilterRuleFactory.CreateLessRule(p, v);
#else
                        // Revit 2022 still has the overloads with a case-sensitivity flag; view filter text comparison ignores case, so false matches later years.
                        case RuleOperator.Equals: return ParameterFilterRuleFactory.CreateEqualsRule(p, v, false);
                        case RuleOperator.Contains: return ParameterFilterRuleFactory.CreateContainsRule(p, v, false);
                        case RuleOperator.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(p, v, false);
                        default: return ParameterFilterRuleFactory.CreateLessRule(p, v, false);
#endif
                    }
                }
                case StorageType.Integer:
                {
                    int v = (int)s.Value;
                    switch (s.Operator)
                    {
                        case RuleOperator.Equals: return ParameterFilterRuleFactory.CreateEqualsRule(p, v);
                        case RuleOperator.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(p, v);
                        default: return ParameterFilterRuleFactory.CreateLessRule(p, v);
                    }
                }
                default:
                {
                    double v = (double)s.Value;
                    const double eps = 1e-6;
                    switch (s.Operator)
                    {
                        case RuleOperator.Equals: return ParameterFilterRuleFactory.CreateEqualsRule(p, v, eps);
                        case RuleOperator.Greater: return ParameterFilterRuleFactory.CreateGreaterRule(p, v, eps);
                        default: return ParameterFilterRuleFactory.CreateLessRule(p, v, eps);
                    }
                }
            }
        }

        private static ElementId SolidFill(Document doc)
        {
            foreach (FillPatternElement fpe in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                FillPattern fp = fpe.GetFillPattern();
                if (fp != null && fp.IsSolidFill && fp.Target == FillPatternTarget.Drafting) { return fpe.Id; }
            }
            return null;
        }
    }

    internal sealed class CreateViewTemplate : CreateTool
    {
        private sealed class State { internal ElementId ViewId; internal string Name; }

        public override string Name { get { return "create_view_template"; } }
        public override string ActionTitle { get { return "Create view template"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE view template from the settings of an existing view (view_id), named name. The name must not be used by another view template. "
                     + "The source view itself is not changed (it is not assigned the new template). Sheets, schedules and templates cannot be the source. Example: {\"view_id\":5002,\"name\":\"Plan - Coordination\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "view_id", "name" };
            return new Dictionary<string, object>
            {
                { "view_id", Schema.IdValue("View whose settings become the template.") },
                { "name", Schema.Str("Template name.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            View src = CreateHelp.Required<View>(doc, args, "view_id", "a view");
            string name = CreateHelp.RequiredName(args, "name");
            Plan plan = CreateHelp.NewPlan("NEW View template: " + name,
                CreateHelp.Dict("name", name, "fromView", src.Name, "viewType", src.ViewType.ToString()), new State { ViewId = src.Id, Name = name });
            if (src.IsTemplate) { plan.Items[0].Error = "View '" + src.Name + "' is already a view template."; }
            else if (src is ViewSheet || src is ViewSchedule) { plan.Items[0].Error = "View templates cannot be made from sheets or schedules."; }
            else
            {
                var names = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).Select(v => v.Name);
                CreateHelp.CheckNameFree(plan, plan.Items[0], names, name, "view template");
            }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var src = (View)doc.GetElement(s.ViewId);
            View template = src.CreateViewTemplate();
            template.Name = s.Name;
            return CreateHelp.Result(new List<Element> { template }, null);
        }
    }
}
