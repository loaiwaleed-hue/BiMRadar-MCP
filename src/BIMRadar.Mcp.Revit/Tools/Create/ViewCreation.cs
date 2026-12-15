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
    internal sealed class CreateFloorPlan : CreateTool
    {
        private sealed class State { internal ElementId LevelId, TypeId; internal string Name; }

        public override string Name { get { return "create_floor_plan"; } }
        public override string ActionTitle { get { return "Create plan view"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE plan view for a level. kind is floor_plan (default), ceiling_plan or structural_plan. view_family_type_id is optional (default: the first view type of that kind). "
                     + "name is optional (default: Revit's name) and must not already be used by a view of the same kind. The new view is not opened or made active. Example: {\"level_id\":311,\"kind\":\"floor_plan\",\"name\":\"Level 1 - Working\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "level_id" };
            return new Dictionary<string, object>
            {
                { "level_id", Schema.IdValue("Level the plan belongs to.") },
                { "kind", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "floor_plan", "ceiling_plan", "structural_plan" } }, { "default", "floor_plan" }, { "description", "Kind of plan view." } } },
                { "view_family_type_id", Schema.IdValue("View family type id (a plan type of the chosen kind).") },
                { "name", Schema.Str("View name.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            string kind = Arg.Get(args, "kind") == null ? "floor_plan" : Arg.Text(args, "kind", true).ToLowerInvariant();
            ViewFamily family;
            ViewType viewType;
            switch (kind)
            {
                case "floor_plan": family = ViewFamily.FloorPlan; viewType = ViewType.FloorPlan; break;
                case "ceiling_plan": family = ViewFamily.CeilingPlan; viewType = ViewType.CeilingPlan; break;
                case "structural_plan": family = ViewFamily.StructuralPlan; viewType = ViewType.EngineeringPlan; break;
                default: throw new RpcException(ErrorCodes.InvalidParams, "'kind' must be floor_plan, ceiling_plan or structural_plan.");
            }
            ViewFamilyType type = CreateHelp.PickViewType(doc, args, "view_family_type_id", family, new[] { ViewFamily.FloorPlan, ViewFamily.CeilingPlan, ViewFamily.StructuralPlan }, "a plan view");
            string name = CreateHelp.OptionalName(args, "name");

            Plan plan = CreateHelp.NewPlan("NEW View: " + (name ?? "(" + level.Name + " " + kind + ")"),
                CreateHelp.Dict("level", level.Name, "kind", kind, "viewType", type.Name, "name", name), new State { LevelId = level.Id, TypeId = type.Id, Name = name });
            if (name != null) { CreateHelp.CheckNameFree(plan, plan.Items[0], CreateHelp.ViewNames(doc, viewType), name, "view"); }
            bool exists = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Any(v => !v.IsTemplate && v.ViewType == viewType && v.GenLevel != null && Ids.Of(v.GenLevel.Id) == Ids.Of(level.Id));
            if (exists) { plan.Warnings.Add("Level '" + level.Name + "' already has a " + kind + " view. Revit may refuse a second one of the same kind; if it does the call is rolled back."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            ViewPlan view = ViewPlan.Create(doc, s.TypeId, s.LevelId);
            if (s.Name != null) { view.Name = s.Name; }
            return CreateHelp.Result(new List<Element> { view }, CreateHelp.Dict("view", ViewTools.ViewTarget.Describe(view)));
        }
    }

    internal sealed class Create3dView : CreateTool
    {
        private sealed class State { internal ElementId TypeId; internal string Name; internal BoundingBoxXYZ Box; internal Dictionary<string, object> BoxMm; }

        public override string Name { get { return "create_3d_view"; } }
        public override string ActionTitle { get { return "Create 3D view"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE isometric 3D view. name is optional (default: Revit's name). view_family_type_id is optional (default: the first 3D view type). "
                     + "section_box_elements (optional, up to " + CreateLimits.MaxSectionBoxElements + " ids) switches the section box on and fits it around those elements plus section_box_padding_mm (default 500). "
                     + "The new view is not opened or made active. Example: {\"name\":\"3D - Level 1 rooms\",\"section_box_elements\":[12345,12346],\"section_box_padding_mm\":300}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "name", Schema.Str("View name.") },
                { "view_family_type_id", Schema.IdValue("3D view type id.") },
                { "section_box_elements", Schema.IdList("Element ids the section box is fitted around.", CreateLimits.MaxSectionBoxElements) },
                { "section_box_padding_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Padding around the elements in mm (default 500)." } } }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            ViewFamilyType type = CreateHelp.PickViewType(doc, args, "view_family_type_id", ViewFamily.ThreeDimensional, new[] { ViewFamily.ThreeDimensional }, "a 3D view");
            string name = CreateHelp.OptionalName(args, "name");
            var state = new State { TypeId = type.Id, Name = name };

            var after = CreateHelp.Dict("name", name, "viewType", type.Name);
            var warnings = new List<string>();
            if (Arg.Get(args, "section_box_elements") != null)
            {
                List<IdRef> refs = IdRef.ParseList(Arg.Get(args, "section_box_elements"), CreateLimits.MaxSectionBoxElements);
                object padRaw = Arg.Get(args, "section_box_padding_mm");
                double padMm = padRaw == null ? 500.0 : PlanPoints.SignedMm(padRaw, "section_box_padding_mm");
                if (padMm < 0) { throw new RpcException(ErrorCodes.InvalidParams, "'section_box_padding_mm' must not be negative."); }
                var boxes = new List<KeyValuePair<Vec3, Vec3>>();
                var seen = new HashSet<long>();
                foreach (IdRef r in refs)
                {
                    Element e = ElementResolver.Find(doc, r);
                    if (e == null) { throw new RpcException(ErrorCodes.InvalidParams, "Element " + r + " was not found in the active document."); }
                    if (!seen.Add(Ids.Of(e.Id))) { continue; }
                    var box = CreateHelp.BoxMm(e);
                    if (box.HasValue) { boxes.Add(box.Value); }
                    else { warnings.Add("Element " + Ids.Of(e.Id) + " has no 3D extent and was ignored for the section box."); }
                }
                if (boxes.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "None of the given elements has a 3D extent, so a section box cannot be fitted."); }
                Vec3 min = boxes[0].Key, max = boxes[0].Value;
                foreach (var b in boxes)
                {
                    min = new Vec3(Math.Min(min.X, b.Key.X), Math.Min(min.Y, b.Key.Y), Math.Min(min.Z, b.Key.Z));
                    max = new Vec3(Math.Max(max.X, b.Value.X), Math.Max(max.Y, b.Value.Y), Math.Max(max.Z, b.Value.Z));
                }
                min = new Vec3(min.X - padMm, min.Y - padMm, min.Z - padMm);
                max = new Vec3(max.X + padMm, max.Y + padMm, max.Z + padMm);
                state.Box = new BoundingBoxXYZ { Min = Modify.Units.ToXyz(min), Max = Modify.Units.ToXyz(max) };
                state.BoxMm = CreateHelp.Dict("min", min.ToDict(), "max", max.ToDict());
                after["sectionBoxMm"] = state.BoxMm;
            }

            Plan plan = CreateHelp.NewPlan("NEW View (3D)" + (name != null ? ": " + name : ""), after, state);
            if (name != null) { CreateHelp.CheckNameFree(plan, plan.Items[0], CreateHelp.ViewNames(doc, ViewType.ThreeD), name, "view"); }
            plan.Warnings.AddRange(warnings);
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            View3D view = View3D.CreateIsometric(doc, s.TypeId);
            if (s.Name != null) { view.Name = s.Name; }
            if (s.Box != null)
            {
                view.SetSectionBox(s.Box);
                view.IsSectionBoxActive = true;
            }
            var extra = CreateHelp.Dict("view", ViewTools.ViewTarget.Describe(view));
            if (s.BoxMm != null) { extra["sectionBoxMm"] = s.BoxMm; }
            return CreateHelp.Result(new List<Element> { view }, extra);
        }
    }

    internal sealed class CreateSection : CreateTool
    {
        private sealed class State { internal SectionSpec Spec; internal ElementId TypeId; internal string Name; }

        public override string Name { get { return "create_section"; } }
        public override string ActionTitle { get { return "Create section"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE section view. Two ways to place it (give exactly one): (a) element_id + look: a section that frames the element's bounding box, looking north, east, south or west, with padding_mm around it (default 500); "
                     + "(b) point1_mm + point2_mm: the section line in plan ({x, y} mm); the view looks to the LEFT of the direction from point1 to point2 (counter-clockwise side), like drawing a section line in Revit. "
                     + "With (b), base_z_mm (bottom of the view, default 0), height_mm (default 3000) and depth_mm (how far it looks, default 1500) size the view. view_family_type_id is optional (default: first Section type). name is optional. "
                     + "The new view is not opened. Example: {\"element_id\":12345,\"look\":\"north\"} or {\"point1_mm\":{\"x\":0,\"y\":0},\"point2_mm\":{\"x\":6000,\"y\":0},\"height_mm\":3500}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "element_id", Schema.IdValue("Element to frame (way a).") },
                { "look", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "north", "east", "south", "west" } }, { "description", "Direction the section looks toward (way a, default north)." } } },
                { "padding_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Padding around the element in mm (way a, default 500)." } } },
                { "point1_mm", ModifyTargets.VectorSchema("Section line start {x, y} in mm (way b).") },
                { "point2_mm", ModifyTargets.VectorSchema("Section line end {x, y} in mm (way b).") },
                { "base_z_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Bottom of the view in mm (way b, default 0)." } } },
                { "height_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "View height in mm (way b, default 3000)." } } },
                { "depth_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "How far the view looks in mm (way b, default 1500)." } } },
                { "view_family_type_id", Schema.IdValue("Section view type id.") },
                { "name", Schema.Str("View name.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            bool byElement = Arg.Get(args, "element_id") != null;
            bool byLine = Arg.Get(args, "point1_mm") != null || Arg.Get(args, "point2_mm") != null;
            if (byElement == byLine) { throw new RpcException(ErrorCodes.InvalidParams, "Give either 'element_id' (+ look) or 'point1_mm' and 'point2_mm', not both and not neither."); }

            SectionSpec spec;
            string how;
            if (byElement)
            {
                foreach (string k in new[] { "base_z_mm", "height_mm", "depth_mm" })
                {
                    if (Arg.Get(args, k) != null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + k + "' is only used with point1_mm and point2_mm."); }
                }
                Element e = CreateHelp.Required<Element>(doc, args, "element_id", "the element to frame");
                var box = CreateHelp.BoxMm(e);
                if (!box.HasValue) { throw new RpcException(ErrorCodes.InvalidParams, "Element " + Ids.Of(e.Id) + " has no 3D extent to frame."); }
                string look = Arg.Get(args, "look") == null ? "north" : Arg.Text(args, "look", true);
                object padRaw = Arg.Get(args, "padding_mm");
                double pad = padRaw == null ? 500.0 : PlanPoints.SignedMm(padRaw, "padding_mm");
                if (pad < 0) { throw new RpcException(ErrorCodes.InvalidParams, "'padding_mm' must not be negative."); }
                spec = SectionMath.FromBox(box.Value.Key, box.Value.Value, look, pad);
                how = "around element " + Ids.Of(e.Id) + " looking " + look;
            }
            else
            {
                if (Arg.Get(args, "point1_mm") == null || Arg.Get(args, "point2_mm") == null) { throw new RpcException(ErrorCodes.InvalidParams, "Both 'point1_mm' and 'point2_mm' are needed."); }
                if (Arg.Get(args, "look") != null || Arg.Get(args, "padding_mm") != null) { throw new RpcException(ErrorCodes.InvalidParams, "'look' and 'padding_mm' are only used with element_id."); }
                Pt p1 = PlanPoints.ParsePoint(Arg.Get(args, "point1_mm"), "point1_mm");
                Pt p2 = PlanPoints.ParsePoint(Arg.Get(args, "point2_mm"), "point2_mm");
                object bz = Arg.Get(args, "base_z_mm"), h = Arg.Get(args, "height_mm"), d = Arg.Get(args, "depth_mm");
                double baseZ = bz == null ? 0 : PlanPoints.SignedMm(bz, "base_z_mm");
                double height = h == null ? 3000.0 : PlanPoints.Number(h, "height_mm");
                double depth = d == null ? 1500.0 : PlanPoints.Number(d, "depth_mm");
                spec = SectionMath.FromLine(p1, p2, baseZ, height, depth);
                how = "along the given line";
            }

            ViewFamilyType type = CreateHelp.PickViewType(doc, args, "view_family_type_id", ViewFamily.Section, new[] { ViewFamily.Section }, "a section");
            string name = CreateHelp.OptionalName(args, "name");
            Plan plan = CreateHelp.NewPlan("NEW View (section)" + (name != null ? ": " + name : ""),
                CreateHelp.Dict("placed", how, "section", spec.ToDict(), "viewType", type.Name, "name", name), new State { Spec = spec, TypeId = type.Id, Name = name });
            if (name != null) { CreateHelp.CheckNameFree(plan, plan.Items[0], CreateHelp.ViewNames(doc, ViewType.Section), name, "view"); }
            plan.Warnings.Add("The view will look " + SectionSpec.Compass(spec.LookDirection) + ". After creating it the tool checks the direction Revit really gave the view and, if it is the other way round, recreates it flipped; the result reports looksToward.");
            return plan;
        }

        /// <summary>
        /// Builds the section box and creates the view. Revit's reference says BasisZ of the box is the view direction (up = BasisY) and the far clip
        /// is Max.Z - Min.Z, which is the first convention below (BasisZ = the direction the view looks, depth from Min.Z = 0 to Max.Z = depth).
        /// A forum answer says a created view's BasisZ points away from the viewer while an existing view reports the opposite, so the result is
        /// always checked and, if the view looks the wrong way, the second convention is tried (see Apply).
        /// </summary>
        private static ViewSection Make(Document doc, State s, bool basisZIsLookDirection)
        {
            Pt d = s.Spec.Direction;           // the view's right
            Pt look = s.Spec.LookDirection;    // left normal of the line
            Pt mid = s.Spec.Midpoint;
            double depth = CreateHelp.Ft(s.Spec.Depth);

            var t = Transform.Identity;
            t.Origin = new XYZ(CreateHelp.Ft(mid.X), CreateHelp.Ft(mid.Y), CreateHelp.Ft(s.Spec.BaseZ));
            t.BasisX = new XYZ(d.X, d.Y, 0);
            t.BasisY = XYZ.BasisZ;
            var box = new BoundingBoxXYZ();
            double half = CreateHelp.Ft(s.Spec.Width) / 2.0;
            double height = CreateHelp.Ft(s.Spec.Height);
            if (basisZIsLookDirection)
            {
                t.BasisZ = new XYZ(look.X, look.Y, 0);
                box.Transform = t;
                box.Min = new XYZ(-half, 0, 0);
                box.Max = new XYZ(half, height, depth);
            }
            else
            {
                t.BasisZ = new XYZ(-look.X, -look.Y, 0);   // right x up: toward the viewer
                box.Transform = t;
                box.Min = new XYZ(-half, 0, -depth);
                box.Max = new XYZ(half, height, 0);
            }
            ViewSection view = ViewSection.CreateSection(doc, s.TypeId, box);
            if (s.Name != null) { view.Name = s.Name; }
            return view;
        }

        private static bool LooksAsIntended(ViewSection view, SectionSpec spec)
        {
            XYZ vd = view.ViewDirection;     // points toward the viewer, so the view looks along -vd
            Pt look = spec.LookDirection;
            return (-vd.X) * look.X + (-vd.Y) * look.Y > 0.5;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;

            ViewSection view = null;
            string firstProblem = null;
            foreach (bool basisZIsLook in new[] { true, false })
            {
                ViewSection candidate = null;
                try { candidate = Make(doc, s, basisZIsLook); }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex) { if (firstProblem == null) { firstProblem = ex.Message; } }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex) { if (firstProblem == null) { firstProblem = ex.Message; } }
                if (candidate == null) { continue; }
                if (LooksAsIntended(candidate, s.Spec)) { view = candidate; break; }
                doc.Delete(candidate.Id);   // wrong way round: remove it and try the other convention
                if (firstProblem == null) { firstProblem = "Revit oriented the new section the other way round."; }
            }
            if (view == null)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "Revit could not create the section as asked: " + (firstProblem ?? "unknown reason") + " Nothing was kept.");
            }
            XYZ vd = view.ViewDirection;
            return CreateHelp.Result(new List<Element> { view }, CreateHelp.Dict("view", ViewTools.ViewTarget.Describe(view),
                "looksToward", SectionSpec.Compass(new Pt(-vd.X, -vd.Y)), "section", s.Spec.ToDict()));
        }
    }

    internal sealed class CreateElevation : CreateTool
    {
        private sealed class State { internal ElementId LevelId, TypeId, PlanId; internal Pt Point; internal int Scale, Index; internal string Name; }

        public override string Name { get { return "create_elevation"; } }
        public override string ActionTitle { get { return "Create elevation"; } }

        public override string Description
        {
            get
            {
                return "Creates an elevation marker at point_mm ({x, y} mm) on a level and ONE elevation view on one side of it. plan_view_id is the floor plan the marker is created from (default: the first floor plan of the level). "
                     + "index (0 to 3, default 0) is the marker side the view looks to; the result states the compass direction the view actually looks toward, and you can make the other sides in Revit or with further calls on the marker. "
                     + "scale is the view scale denominator (default 100). view_family_type_id is an Elevation view type (default: the first). name is optional. "
                     + "Example: {\"level_id\":311,\"point_mm\":{\"x\":3000,\"y\":2000},\"index\":2,\"name\":\"South elevation\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "level_id", "point_mm" };
            return new Dictionary<string, object>
            {
                { "level_id", Schema.IdValue("Level of the floor plan the marker lives in.") },
                { "point_mm", ModifyTargets.VectorSchema("Marker position {x, y} in mm.") },
                { "plan_view_id", Schema.IdValue("Floor plan view to create the marker from (default: first floor plan of the level).") },
                { "index", Schema.Int("Marker side 0..3 the view looks to (default 0).", 0, 3, 0) },
                { "scale", Schema.Int("View scale denominator, e.g. 100 for 1:100 (default 100).", 1, 24000, 100) },
                { "view_family_type_id", Schema.IdValue("Elevation view type id.") },
                { "name", Schema.Str("View name.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            Pt p = PlanPoints.ParsePoint(Arg.Get(args, "point_mm"), "point_mm");
            int index = Arg.WholeNumber(args, "index", 0, 0, 3);
            int scale = Arg.WholeNumber(args, "scale", 100, 1, 24000);
            ViewPlan plan2d = CreateHelp.Optional<ViewPlan>(doc, args, "plan_view_id", "a plan view");
            if (plan2d == null)
            {
                plan2d = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                    .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel != null && Ids.Of(v.GenLevel.Id) == Ids.Of(level.Id))
                    .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (plan2d == null) { throw new RpcException(ErrorCodes.InvalidParams, "Level '" + level.Name + "' has no floor plan view to create the marker from. Create one with create_floor_plan or pass plan_view_id."); }
            }
            else if (plan2d.IsTemplate) { throw new RpcException(ErrorCodes.InvalidParams, "'plan_view_id' is a view template."); }

            ViewFamilyType type = CreateHelp.PickViewType(doc, args, "view_family_type_id", ViewFamily.Elevation, new[] { ViewFamily.Elevation }, "an elevation");
            string name = CreateHelp.OptionalName(args, "name");

            Plan plan = CreateHelp.NewPlan("NEW Elevation marker + view" + (name != null ? ": " + name : ""),
                CreateHelp.Dict("level", level.Name, "point_mm", p.ToDict(), "planView", plan2d.Name, "index", index, "scale", scale, "viewType", type.Name, "name", name),
                new State { LevelId = level.Id, TypeId = type.Id, PlanId = plan2d.Id, Point = p, Scale = scale, Index = index, Name = name });
            if (name != null) { CreateHelp.CheckNameFree(plan, plan.Items[0], CreateHelp.ViewNames(doc, ViewType.Elevation), name, "view"); }
            plan.Warnings.Add("Creates two things: the elevation marker and one view on it. Which compass direction 'index' means depends on the marker; the result reports it.");
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var level = (Level)doc.GetElement(s.LevelId);
            ElevationMarker marker = ElevationMarker.CreateElevationMarker(doc, s.TypeId, CreateHelp.Xyz(s.Point, level.Elevation), s.Scale);
            ViewSection view = marker.CreateElevation(doc, s.PlanId, s.Index);
            if (s.Name != null) { view.Name = s.Name; }
            XYZ vd = view.ViewDirection;
            return CreateHelp.Result(new List<Element> { marker, view }, CreateHelp.Dict("view", ViewTools.ViewTarget.Describe(view),
                "looksToward", SectionSpec.Compass(new Pt(-vd.X, -vd.Y))));
        }
    }
}
