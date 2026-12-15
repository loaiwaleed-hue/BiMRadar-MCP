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
    internal sealed class CreateSheet : CreateTool
    {
        private sealed class State { internal ElementId TitleBlockId; internal string Number, SheetName; }

        public override string Name { get { return "create_sheet"; } }
        public override string ActionTitle { get { return "Create sheet"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE sheet with a number and a name. title_block_type_id is a title block family type (default: the model's default title block type, else the first one; "
                     + "a model with no title block gets an empty sheet and a warning). The sheet number must not be used by another sheet (compared exactly; a difference in letter case only is warned about). "
                     + "Use place_view_on_sheet afterwards. Example: {\"sheet_number\":\"A101\",\"sheet_name\":\"Ground Floor Plan\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "sheet_number", "sheet_name" };
            return new Dictionary<string, object>
            {
                { "sheet_number", Schema.Str("Sheet number, for example A101.") },
                { "sheet_name", Schema.Str("Sheet name.") },
                { "title_block_type_id", Schema.IdValue("Title block family type id.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            string number = CreateHelp.RequiredName(args, "sheet_number");
            string name = CreateHelp.RequiredName(args, "sheet_name");

            FamilySymbol tb = CreateHelp.Optional<FamilySymbol>(doc, args, "title_block_type_id", "a title block type");
            var warnings = new List<string>();
            if (tb != null && !CreateHelp.IsCategory(tb, BuiltInCategory.OST_TitleBlocks))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'title_block_type_id' is not a title block type.");
            }
            if (tb == null)
            {
                tb = CreateHelp.DefaultSymbol(doc, BuiltInCategory.OST_TitleBlocks);
                if (tb == null || !CreateHelp.IsCategory(tb, BuiltInCategory.OST_TitleBlocks))
                {
                    tb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                        .OrderBy(x => x.FamilyName, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                }
                if (tb == null) { warnings.Add("The model has no title block type: the sheet is created empty."); }
            }

            var state = new State { TitleBlockId = tb != null ? tb.Id : ElementId.InvalidElementId, Number = number, SheetName = name };
            Plan plan = CreateHelp.NewPlan("NEW Sheet " + number + " - " + name,
                CreateHelp.Dict("sheet_number", number, "sheet_name", name, "titleBlock", tb != null ? CreateHelp.TypeLabel(tb) : null), state);
            var numbers = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s => s.SheetNumber);
            CreateHelp.CheckNameFree(plan, plan.Items[0], numbers, number, "sheet number");
            plan.Warnings.AddRange(warnings);
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            if (Ids.IsSet(s.TitleBlockId)) { CreateHelp.EnsureActive(doc, (FamilySymbol)doc.GetElement(s.TitleBlockId)); }
            ViewSheet sheet = ViewSheet.Create(doc, s.TitleBlockId);
            sheet.SheetNumber = s.Number;
            sheet.Name = s.SheetName;
            return CreateHelp.Result(new List<Element> { sheet }, CreateHelp.Dict("sheetNumber", sheet.SheetNumber));
        }
    }

    internal sealed class PlaceViewOnSheet : CreateTool
    {
        private sealed class State { internal ElementId SheetId, ViewId; internal Pt Position; internal bool IsSchedule; }

        public override string Name { get { return "place_view_on_sheet"; } }
        public override string ActionTitle { get { return "Place view on sheet"; } }

        public override string Description
        {
            get
            {
                return "Places ONE view (or schedule) on a sheet. position_mm is {x, y} in millimetres on the sheet, measured from the sheet's lower-left corner; it is the CENTRE of the view's box. "
                     + "A view can be on one sheet only (Revit's Viewport.CanAddViewToSheet decides; the preview says when it cannot be placed); schedules can be placed on several sheets. "
                     + "Sheets, view templates and the active browser items other than views are refused. Example: {\"sheet_id\":4001,\"view_id\":5002,\"position_mm\":{\"x\":420,\"y\":297}}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "sheet_id", "view_id", "position_mm" };
            return new Dictionary<string, object>
            {
                { "sheet_id", Schema.IdValue("The sheet.") },
                { "view_id", Schema.IdValue("The view or schedule to place.") },
                { "position_mm", ModifyTargets.VectorSchema("Centre of the view on the sheet {x, y} in mm from the lower-left corner.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            ViewSheet sheet = CreateHelp.Required<ViewSheet>(doc, args, "sheet_id", "a sheet");
            View view = CreateHelp.Required<View>(doc, args, "view_id", "a view");
            Pt pos = PlanPoints.ParsePoint(Arg.Get(args, "position_mm"), "position_mm");
            bool schedule = view is ViewSchedule;

            Plan plan = CreateHelp.NewPlan("NEW Viewport: " + view.Name + " on " + sheet.SheetNumber,
                CreateHelp.Dict("sheet", sheet.SheetNumber + " - " + sheet.Name, "view", view.Name, "viewType", view.ViewType.ToString(), "position_mm", pos.ToDict()),
                new State { SheetId = sheet.Id, ViewId = view.Id, Position = pos, IsSchedule = schedule });
            PlanItem item = plan.Items[0];

            if (view is ViewSheet) { item.Error = "A sheet cannot be placed on a sheet."; }
            else if (view.IsTemplate) { item.Error = "View '" + view.Name + "' is a view template."; }
            else if (!schedule && !Viewport.CanAddViewToSheet(doc, sheet.Id, view.Id))
            {
                item.Error = "Revit cannot add view '" + view.Name + "' to sheet " + sheet.SheetNumber + ": it is probably already on a sheet (a view can be on only one sheet), or this kind of view cannot be placed.";
            }

            try
            {
                BoundingBoxUV outline = sheet.Outline;
                if (outline != null)
                {
                    double x = CreateHelp.Ft(pos.X), y = CreateHelp.Ft(pos.Y);
                    if (x < outline.Min.U || x > outline.Max.U || y < outline.Min.V || y > outline.Max.V)
                    {
                        plan.Warnings.Add("The position is outside the sheet outline (" + Math.Round(UnitMath.FeetToMm(outline.Max.U - outline.Min.U)) + " x "
                            + Math.Round(UnitMath.FeetToMm(outline.Max.V - outline.Min.V)) + " mm). Check the numbers are millimetres.");
                    }
                }
            }
            catch (Exception) { /* a sheet without a title block has no useful outline */ }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            XYZ at = new XYZ(CreateHelp.Ft(s.Position.X), CreateHelp.Ft(s.Position.Y), 0);
            Element placed;
            if (s.IsSchedule) { placed = ScheduleSheetInstance.Create(doc, s.SheetId, s.ViewId, at); }
            else { placed = Viewport.Create(doc, s.SheetId, s.ViewId, at); }
            return CreateHelp.Result(new List<Element> { placed }, null);
        }
    }

    internal sealed class CreateSchedule : CreateTool
    {
        private sealed class State { internal BuiltInCategory Category; internal string CategoryName; internal List<string> Fields; internal string Name; }

        public override string Name { get { return "create_schedule"; } }
        public override string ActionTitle { get { return "Create schedule"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE schedule of a category with the listed fields (parameter names as Revit shows them in the schedule field list, up to " + CreateLimits.MaxScheduleFields + "). "
                     + "category is a BuiltInCategory name (OST_Doors, Doors) or display name. A field name is matched ignoring letter case; if one does not exist the call fails, rolls back and lists the valid names. "
                     + "name is optional. The preview checks the category; field names are checked when applying (Revit only knows the fields of a schedule once it exists). "
                     + "Example: {\"category\":\"OST_Doors\",\"fields\":[\"Mark\",\"Level\",\"Width\",\"Height\"],\"name\":\"Door schedule\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "category", "fields" };
            return new Dictionary<string, object>
            {
                { "category", Schema.Str("BuiltInCategory name (OST_Doors or Doors) or the category's display name.") },
                { "fields", new Dictionary<string, object> { { "type", "array" }, { "minItems", 1 }, { "maxItems", CreateLimits.MaxScheduleFields }, { "items", new Dictionary<string, object> { { "type", "string" } } },
                    { "description", "Field (parameter) names, in column order." } } },
                { "name", Schema.Str("Schedule name.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            string display;
            BuiltInCategory bic = CategoryResolver.Resolve(doc, Arg.Text(args, "category", true), out display);
            var raw = Arg.Get(args, "fields") as List<object>;
            if (raw == null || raw.Count == 0 || raw.Count > CreateLimits.MaxScheduleFields)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'fields' must be a list of 1 to " + CreateLimits.MaxScheduleFields + " field names.");
            }
            var fields = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in raw)
            {
                string f = (o as string ?? "").Trim();
                if (f.Length == 0) { throw new RpcException(ErrorCodes.InvalidParams, "'fields' contains an empty name."); }
                if (!seen.Add(f)) { throw new RpcException(ErrorCodes.InvalidParams, "The field '" + f + "' is listed twice."); }
                fields.Add(f);
            }
            string name = CreateHelp.OptionalName(args, "name");

            Plan plan = CreateHelp.NewPlan("NEW Schedule" + (name != null ? ": " + name : "") + " (" + display + ")",
                CreateHelp.Dict("category", display, "fields", fields.Cast<object>().ToList(), "name", name),
                new State { Category = bic, CategoryName = display, Fields = fields, Name = name });
            if (name != null)
            {
                var names = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Select(v => v.Name);
                CreateHelp.CheckNameFree(plan, plan.Items[0], names, name, "schedule");
            }
            plan.Warnings.Add("Field names are checked when applying; an unknown name rolls the whole call back and lists the valid names.");
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            ViewSchedule schedule = ViewSchedule.CreateSchedule(doc, new ElementId(s.Category));
            ScheduleDefinition def = schedule.Definition;
            IList<SchedulableField> available = def.GetSchedulableFields();

            var missing = new List<string>();
            var chosen = new List<SchedulableField>();
            foreach (string f in s.Fields)
            {
                SchedulableField match = null;
                foreach (SchedulableField sf in available)
                {
                    if (string.Equals(sf.GetName(doc), f, StringComparison.OrdinalIgnoreCase)) { match = sf; break; }
                }
                if (match == null) { missing.Add(f); } else { chosen.Add(match); }
            }
            if (missing.Count > 0)
            {
                var valid = available.Select(sf => sf.GetName(doc)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                string list = string.Join(", ", valid.Take(CreateLimits.MaxListedNames).ToArray()) + (valid.Count > CreateLimits.MaxListedNames ? ", ... (" + valid.Count + " in total)" : "");
                throw new RpcException(ErrorCodes.ToolFailed, "Unknown field(s) for " + s.CategoryName + ": " + string.Join(", ", missing.ToArray()) + ". Valid fields: " + list + ".");
            }
            foreach (SchedulableField sf in chosen) { def.AddField(sf); }
            if (s.Name != null) { schedule.Name = s.Name; }
            return CreateHelp.Result(new List<Element> { schedule }, CreateHelp.Dict("fieldCount", chosen.Count));
        }
    }
}
