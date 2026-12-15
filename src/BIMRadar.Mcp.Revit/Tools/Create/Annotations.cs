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
    /// <summary>A dimension between two parallel walls (face to face) or two parallel grids, in a plan view.</summary>
    internal sealed class CreateDimension : CreateTool
    {
        private sealed class State
        {
            internal ElementId ViewId, FirstId, SecondId;
            internal bool Walls;
            internal bool HasThrough;
            internal Pt Through;
        }

        public override string Name { get { return "create_dimension"; } }
        public override string ActionTitle { get { return "Create dimension"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE linear dimension between two PARALLEL straight walls (measured face to face, between the faces that look at each other) or between two PARALLEL grids, in a plan view. "
                     + "elements is exactly two ids (both walls or both grids). view_id is the plan view (default: the active view; it must be a floor, ceiling or structural plan, not a template). "
                     + "The dimension line runs perpendicular to the elements through through_mm ({x, y} mm, default: the middle of the first element). "
                     + "Walls that are not parallel (more than 0.5 degrees apart) or on the same line are refused. Example: {\"elements\":[12345,12346],\"view_id\":5001}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements" };
            return new Dictionary<string, object>
            {
                { "elements", new Dictionary<string, object> { { "type", "array" }, { "minItems", 2 }, { "maxItems", 2 }, { "items", new Dictionary<string, object> { { "type", new List<object> { "integer", "string" } } } },
                    { "description", "Two wall ids or two grid ids." } } },
                { "view_id", Schema.IdValue("Plan view for the dimension (default: the active view).") },
                { "through_mm", ModifyTargets.VectorSchema("Point {x, y} in mm the dimension line passes through (default: middle of the first element).") }
            };
        }

        /// <summary>Plan-view line of a wall (location line) or grid, in mm.</summary>
        private static bool PlanLine(Element e, out Pt a, out Pt b)
        {
            a = new Pt(); b = new Pt();
            Curve c = null;
            var wall = e as Wall;
            if (wall != null)
            {
                var lc = wall.Location as LocationCurve;
                if (lc != null) { c = lc.Curve; }
            }
            var grid = e as Grid;
            if (grid != null) { c = grid.Curve; }
            var line = c as Line;
            if (line == null) { return false; }
            XYZ p0 = line.GetEndPoint(0), p1 = line.GetEndPoint(1);
            a = new Pt(UnitMath.FeetToMm(p0.X), UnitMath.FeetToMm(p0.Y));
            b = new Pt(UnitMath.FeetToMm(p1.X), UnitMath.FeetToMm(p1.Y));
            return true;
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            List<IdRef> refs = IdRef.ParseList(Arg.Get(args, "elements"), 2);
            if (refs.Count != 2) { throw new RpcException(ErrorCodes.InvalidParams, "'elements' must be exactly two different elements."); }
            Element e1 = ElementResolver.Find(doc, refs[0]);
            Element e2 = ElementResolver.Find(doc, refs[1]);
            if (e1 == null) { throw new RpcException(ErrorCodes.InvalidParams, "Element " + refs[0] + " was not found in the active document."); }
            if (e2 == null) { throw new RpcException(ErrorCodes.InvalidParams, "Element " + refs[1] + " was not found in the active document."); }
            if (Ids.Of(e1.Id) == Ids.Of(e2.Id)) { throw new RpcException(ErrorCodes.InvalidParams, "'elements' names the same element twice."); }

            bool walls = e1 is Wall && e2 is Wall;
            bool grids = e1 is Grid && e2 is Grid;
            if (!walls && !grids)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "This tool dimensions two walls or two grids (not a mix, not other elements). Got " + ElementResolver.LabelOf(e1) + " and " + ElementResolver.LabelOf(e2) + ".");
            }

            View view = ViewTools.ViewTarget.ResolveUsable(doc, args);
            if (!(view is ViewPlan)) { throw new RpcException(ErrorCodes.InvalidParams, "Dimensions are created in plan views; view '" + view.Name + "' is a " + view.ViewType + ". Pass the id of a plan (list_views)."); }

            Pt a1, b1, a2, b2;
            if (!PlanLine(e1, out a1, out b1) || !PlanLine(e2, out a2, out b2))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Both " + (walls ? "walls" : "grids") + " must be straight (curved walls and arcs are not supported).");
            }
            Pt d1 = b1 - a1, d2 = b2 - a2;
            if (!LineMath.AreParallel(d1, d2, 0.5)) { throw new RpcException(ErrorCodes.InvalidParams, "The two " + (walls ? "walls" : "grids") + " are not parallel (more than 0.5 degrees apart)."); }
            double gap = LineMath.DistanceToLine(a1, d1, a2);
            if (gap < CreateLimits.MinLengthMm) { throw new RpcException(ErrorCodes.InvalidParams, "The two " + (walls ? "walls" : "grids") + " are on the same line (distance " + Math.Round(gap, 2) + " mm); there is nothing to dimension."); }

            var state = new State { ViewId = view.Id, FirstId = e1.Id, SecondId = e2.Id, Walls = walls };
            if (Arg.Get(args, "through_mm") != null) { state.HasThrough = true; state.Through = PlanPoints.ParsePoint(Arg.Get(args, "through_mm"), "through_mm"); }

            Plan plan = CreateHelp.NewPlan("NEW Dimension (" + (walls ? "walls" : "grids") + ")", CreateHelp.Dict(
                "view", view.Name, "kind", walls ? "wall face to face" : "grid to grid", "between", new List<object> { Ids.Of(e1.Id), Ids.Of(e2.Id) },
                walls ? "locationLinesApartMm" : "apartMm", Math.Round(gap, 1)), state);
            if (walls) { plan.Warnings.Add("The preview distance is between the walls' location lines; the dimension measures between the faces that look at each other (the wall thickness is not included)."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var view = (ViewPlan)doc.GetElement(s.ViewId);
            Element e1 = doc.GetElement(s.FirstId);
            Element e2 = doc.GetElement(s.SecondId);
            double z = view.GenLevel != null ? view.GenLevel.Elevation : 0;

            Pt a1, b1, a2, b2;
            PlanLine(e1, out a1, out b1);
            PlanLine(e2, out a2, out b2);
            Pt dir = b1 - a1;
            double len = dir.Length;
            Pt unit = new Pt(dir.X / len, dir.Y / len);
            Pt normal = new Pt(-unit.Y, unit.X);
            Pt centre = s.HasThrough ? s.Through : new Pt((a1.X + b1.X) / 2, (a1.Y + b1.Y) / 2);

            // signed distance from the first line to the second along the normal, and the point on the first line the dimension starts from
            double signed = Pt.Dot(a2 - a1, normal);
            double along = Pt.Dot(centre - a1, unit);
            Pt start = a1 + unit * along;
            var refs = new ReferenceArray();
            Pt p1, p2;

            if (s.Walls)
            {
                Reference r1, r2;
                double d1, d2;
                FaceFacing((Wall)e1, normal, signed, out r1, out d1);
                FaceFacing((Wall)e2, normal, -signed, out r2, out d2);
                // d1 / d2: signed offsets of the chosen faces from the location lines along the normal
                p1 = start + normal * d1;
                p2 = start + normal * (signed + d2);
                refs.Append(r1);
                refs.Append(r2);
            }
            else
            {
                p1 = start;
                p2 = start + normal * signed;
                refs.Append(new Reference(e1));
                refs.Append(new Reference(e2));
            }

            Line line = Line.CreateBound(CreateHelp.Xyz(p1, z), CreateHelp.Xyz(p2, z));
            Dimension dim = doc.Create.NewDimension(view, line, refs);
            if (dim == null) { throw new RpcException(ErrorCodes.ToolFailed, "Revit did not create the dimension."); }
            var extra = new Dictionary<string, object>();
            if (dim.Value.HasValue) { extra["valueMm"] = CreateHelp.Mm(dim.Value.Value); }
            return CreateHelp.Result(new List<Element> { dim }, extra);
        }

        /// <summary>
        /// Picks, from the two side faces of a wall, the one that looks toward the other wall: returns its reference and the signed offset
        /// of the face from the wall's location line along the normal (mm).
        /// </summary>
        private static void FaceFacing(Wall wall, Pt normal, double towardOther, out Reference reference, out double offsetMm)
        {
            reference = null;
            offsetMm = 0;
            double best = double.MaxValue;
            var lc = (LocationCurve)wall.Location;
            XYZ origin = lc.Curve.GetEndPoint(0);
            Pt o = new Pt(UnitMath.FeetToMm(origin.X), UnitMath.FeetToMm(origin.Y));
            double sign = towardOther >= 0 ? 1.0 : -1.0;

            foreach (ShellLayerType layer in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
            {
                IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, layer);
                if (faces == null) { continue; }
                foreach (Reference r in faces)
                {
                    var face = wall.GetGeometryObjectFromReference(r) as PlanarFace;
                    if (face == null) { continue; }
                    Pt fo = new Pt(UnitMath.FeetToMm(face.Origin.X), UnitMath.FeetToMm(face.Origin.Y));
                    double offset = Pt.Dot(fo - o, normal);                      // face offset from the location line along the normal
                    double score = -offset * sign;                               // the face on the side of the other wall has the largest offset * sign
                    if (reference == null || score < best) { best = score; reference = r; offsetMm = offset; }
                }
            }
            if (reference == null) { throw new RpcException(ErrorCodes.ToolFailed, "Wall " + Ids.Of(wall.Id) + " has no usable side face to dimension."); }
        }
    }

    internal sealed class CreateTag : CreateTool
    {
        private sealed class State { internal ElementId ViewId, ElementId, TagTypeId; internal XYZ Point; internal bool Leader; internal bool Vertical; }

        public override string Name { get { return "create_tag"; } }
        public override string ActionTitle { get { return "Create tag"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE tag on an element in a view. element is the id of the element to tag, tag_type_id the tag family type (list_element_types with the tag category, e.g. OST_DoorTags; it must be a tag of the element's category or a multi-category tag). "
                     + "view_id is the view (default: the active view; plans, sections, elevations, legends and locked 3D views; the element must be visible in it). "
                     + "point_mm is {x, y, z} in model millimetres where the tag sits (default: the centre of the element in that view). add_leader (default false) draws a leader. orientation is horizontal (default) or vertical. "
                     + "Rooms use room tags, which this tool does not create. Example: {\"element\":12345,\"tag_type_id\":600,\"view_id\":5001,\"add_leader\":true}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "element", "tag_type_id" };
            return new Dictionary<string, object>
            {
                { "element", Schema.IdValue("Element to tag.") },
                { "tag_type_id", Schema.IdValue("Tag family type id.") },
                { "view_id", Schema.IdValue("View the tag is placed in (default: the active view).") },
                { "point_mm", ModifyTargets.VectorSchema("Tag position {x, y, z} in mm (default: centre of the element in the view).") },
                { "add_leader", Schema.Bool("Draw a leader (default false).", false) },
                { "orientation", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "horizontal", "vertical" } }, { "default", "horizontal" } } }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Element target = CreateHelp.Required<Element>(doc, args, "element", "the element to tag");
            FamilySymbol tagType = CreateHelp.Required<FamilySymbol>(doc, args, "tag_type_id", "a tag family type");
            if (tagType.Category == null || !tagType.Category.IsTagCategory)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'tag_type_id' is a '" + (tagType.Category != null ? tagType.Category.Name : "?") + "' type, not a tag type.");
            }
            if (target is ElementType || target is View) { throw new RpcException(ErrorCodes.InvalidParams, "Only model or annotation elements placed in the model can be tagged, not types or views."); }
            if (target is Autodesk.Revit.DB.Architecture.Room) { throw new RpcException(ErrorCodes.InvalidParams, "Rooms are tagged with room tags, which this tool does not create."); }

            View view = ViewTools.ViewTarget.ResolveUsable(doc, args);
            var v3 = view as View3D;
            if (v3 != null && !v3.IsLocked) { throw new RpcException(ErrorCodes.InvalidParams, "Tags cannot be placed in an unlocked 3D view; lock the orientation first or use a plan, section or elevation."); }

            XYZ point;
            if (Arg.Get(args, "point_mm") != null)
            {
                point = Modify.Units.ToXyz(MmArgs.Parse(Arg.Get(args, "point_mm"), "point_mm", false));
            }
            else
            {
                BoundingBoxXYZ bb = target.get_BoundingBox(view);
                if (bb == null) { throw new RpcException(ErrorCodes.InvalidParams, "The element is not visible in view '" + view.Name + "', so it cannot be tagged there (or pass point_mm)."); }
                point = (bb.Min + bb.Max) * 0.5;
            }
            string orient = Arg.Get(args, "orientation") == null ? "horizontal" : Arg.Text(args, "orientation", true).ToLowerInvariant();
            if (orient != "horizontal" && orient != "vertical") { throw new RpcException(ErrorCodes.InvalidParams, "'orientation' must be horizontal or vertical."); }

            var state = new State
            {
                ViewId = view.Id, ElementId = target.Id, TagTypeId = tagType.Id, Point = point, Leader = Arg.Flag(args, "add_leader", false), Vertical = orient == "vertical"
            };
            return CreateHelp.NewPlan("NEW Tag: " + ElementResolver.LabelOf(target), CreateHelp.Dict(
                "view", view.Name, "element", Ids.Of(target.Id), "tagType", CreateHelp.TypeLabel(tagType), "point_mm", Modify.Units.ToVec(point).ToDict(), "leader", state.Leader, "orientation", orient), state);
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            Element target = doc.GetElement(s.ElementId);
            var reference = new Reference(target);
            TagOrientation orientation = s.Vertical ? TagOrientation.Vertical : TagOrientation.Horizontal;
#if R23_OR_GREATER
            IndependentTag tag = IndependentTag.Create(doc, s.TagTypeId, s.ViewId, reference, s.Leader, orientation, s.Point);
#else
            IndependentTag tag = IndependentTag.Create(doc, s.ViewId, reference, s.Leader, TagMode.TM_ADDBY_CATEGORY, orientation, s.Point);
            tag.ChangeTypeId(s.TagTypeId);
#endif
            if (tag == null) { throw new RpcException(ErrorCodes.ToolFailed, "Revit did not create the tag."); }
            return CreateHelp.Result(new List<Element> { tag }, null);
        }
    }

    internal sealed class CreateTextNote : CreateTool
    {
        private sealed class State { internal ElementId ViewId, TypeId; internal XYZ Point; internal string Text; }

        public override string Name { get { return "create_text_note"; } }
        public override string ActionTitle { get { return "Create text note"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE text note in a view. text is the note (up to " + CreateLimits.MaxTextLength + " characters, line breaks allowed). point_mm is the top-left corner {x, y} in millimetres: model coordinates in plans, sections and elevations (z only matters in sections and elevations), "
                     + "or millimetres from the lower-left corner of a sheet. view_id is the view or sheet (default: the active view; 3D views, schedules and templates are refused). text_type_id is optional (default: the model's default text type). "
                     + "Example: {\"view_id\":5001,\"point_mm\":{\"x\":1000,\"y\":2000},\"text\":\"Verify on site\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "point_mm", "text" };
            return new Dictionary<string, object>
            {
                { "view_id", Schema.IdValue("View or sheet (default: the active view).") },
                { "point_mm", ModifyTargets.VectorSchema("Position {x, y} (and z in sections/elevations) in mm.") },
                { "text", Schema.Str("The note text.") },
                { "text_type_id", Schema.IdValue("Text note type id (default: the model's default).") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            View view = ViewTools.ViewTarget.Resolve(doc, args);
            if (view.IsTemplate) { throw new RpcException(ErrorCodes.InvalidParams, "View '" + view.Name + "' is a view template."); }
            if (view is ViewSchedule) { throw new RpcException(ErrorCodes.InvalidParams, "Text notes cannot be placed in a schedule."); }
            if (view is View3D) { throw new RpcException(ErrorCodes.InvalidParams, "Text notes cannot be placed in a 3D view."); }

            string text = Arg.Get(args, "text") as string;
            if (string.IsNullOrWhiteSpace(text)) { throw new RpcException(ErrorCodes.InvalidParams, "'text' is required and must not be blank."); }
            if (text.Length > CreateLimits.MaxTextLength) { throw new RpcException(ErrorCodes.InvalidParams, "'text' is " + text.Length + " characters; the limit is " + CreateLimits.MaxTextLength + "."); }
            Vec3 p = MmArgs.Parse(Arg.Get(args, "point_mm"), "point_mm", false);
            TextNoteType type = CreateHelp.Optional<TextNoteType>(doc, args, "text_type_id", "a text note type") ?? CreateHelp.DefaultType<TextNoteType>(doc, ElementTypeGroup.TextNoteType);
            if (type == null) { throw new RpcException(ErrorCodes.InvalidParams, "The model has no text note type. Pass 'text_type_id'."); }

            var state = new State { ViewId = view.Id, TypeId = type.Id, Point = Modify.Units.ToXyz(p), Text = text };
            return CreateHelp.NewPlan("NEW Text note", CreateHelp.Dict("view", view.Name, "point_mm", p.ToDict(), "type", type.Name,
                "text", text.Length > 200 ? text.Substring(0, 200) + "..." : text), state);
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            TextNote note = TextNote.Create(doc, s.ViewId, s.Point, s.Text, s.TypeId);
            return CreateHelp.Result(new List<Element> { note }, null);
        }
    }
}
