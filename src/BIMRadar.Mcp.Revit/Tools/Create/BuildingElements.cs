using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Modify;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.CreateTools
{
    /// <summary>Creates one straight wall between two points on a level.</summary>
    internal sealed class CreateWall : CreateTool
    {
        private sealed class State
        {
            internal Pt Start, End;
            internal ElementId LevelId, TypeId, TopLevelId;
            internal double ZFeet, BaseOffsetFeet, HeightFeet, TopOffsetFeet;
            internal bool Structural;
        }

        public override string Name { get { return "create_wall"; } }
        public override string ActionTitle { get { return "Create wall"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE straight wall from start_mm to end_mm ({x, y} in millimetres) on a level. level_id is required. wall_type_id is optional (default: the model's default wall type; basic and curtain wall types only, not stacked). "
                     + "Height: either height_mm (default 3000) or top_level_id (+ optional top_offset_mm), not both. base_offset_mm raises or lowers the base from the level (default 0). structural=true makes it a structural wall. "
                     + "The wall is drawn along the line from start to end with its location line on that line. The result lists the new wall's elementId and uniqueId. "
                     + "Example: {\"start_mm\":{\"x\":0,\"y\":0},\"end_mm\":{\"x\":5000,\"y\":0},\"level_id\":311,\"height_mm\":3000}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "start_mm", "end_mm", "level_id" };
            return new Dictionary<string, object>
            {
                { "start_mm", ModifyTargets.VectorSchema("Start point {x, y} in mm (z is ignored).") },
                { "end_mm", ModifyTargets.VectorSchema("End point {x, y} in mm; at least " + CreateLimits.MinLengthMm + " mm from the start.") },
                { "level_id", Schema.IdValue("Base level (ElementId or UniqueId).") },
                { "wall_type_id", Schema.IdValue("Wall type id (default: the model's default wall type).") },
                { "height_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Unconnected height in mm (default 3000). Not together with top_level_id." } } },
                { "top_level_id", Schema.IdValue("Level the wall top is attached to. Not together with height_mm.") },
                { "top_offset_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Top offset from top_level_id in mm (default 0)." } } },
                { "base_offset_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Base offset from the level in mm (default 0)." } } },
                { "structural", Schema.Bool("true: structural wall (default false).", false) }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Pt a = PlanPoints.ParsePoint(Arg.Get(args, "start_mm"), "start_mm");
            Pt b = PlanPoints.ParsePoint(Arg.Get(args, "end_mm"), "end_mm");
            PlanPoints.CheckLine(a, b, "wall");
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);

            WallType type = CreateHelp.Optional<WallType>(doc, args, "wall_type_id", "a wall type") ?? CreateHelp.DefaultType<WallType>(doc, ElementTypeGroup.WallType);
            if (type == null) { throw new RpcException(ErrorCodes.InvalidParams, "The model has no wall type. Pass 'wall_type_id' (list_element_types with category OST_Walls)."); }
            if (type.Kind == WallKind.Stacked)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Wall type '" + type.Name + "' is a stacked wall; this tool creates basic and curtain walls only.");
            }

            object baseRaw = Arg.Get(args, "base_offset_mm");
            double baseOffsetMm = baseRaw == null ? 0 : PlanPoints.SignedMm(baseRaw, "base_offset_mm");
            Level top = CreateHelp.LevelArg(doc, args, "top_level_id", false);
            object heightRaw = Arg.Get(args, "height_mm");
            object topOffsetRaw = Arg.Get(args, "top_offset_mm");
            if (top != null && heightRaw != null) { throw new RpcException(ErrorCodes.InvalidParams, "Give either 'height_mm' or 'top_level_id', not both."); }
            if (top == null && topOffsetRaw != null) { throw new RpcException(ErrorCodes.InvalidParams, "'top_offset_mm' needs 'top_level_id'."); }

            double heightFt, topOffsetFt = 0;
            string heightText;
            if (top != null)
            {
                double topOffsetMm = topOffsetRaw == null ? 0 : PlanPoints.SignedMm(topOffsetRaw, "top_offset_mm");
                topOffsetFt = CreateHelp.Ft(topOffsetMm);
                heightFt = (top.Elevation + topOffsetFt) - (level.Elevation + CreateHelp.Ft(baseOffsetMm));
                if (heightFt < CreateHelp.Ft(CreateLimits.MinLengthMm))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "The top (level '" + top.Name + "' + " + topOffsetMm + " mm) is not above the base (level '" + level.Name + "' + " + baseOffsetMm + " mm).");
                }
                heightText = "up to level '" + top.Name + "'" + (topOffsetMm != 0 ? " + " + topOffsetMm + " mm" : "");
            }
            else
            {
                double heightMm = heightRaw == null ? 3000.0 : PlanPoints.PositiveMm(heightRaw, "height_mm", CreateLimits.MaxHeightMm);
                heightFt = CreateHelp.Ft(heightMm);
                heightText = heightMm + " mm";
            }

            bool structural = Arg.Flag(args, "structural", false);
            var state = new State
            {
                Start = a, End = b, LevelId = level.Id, TypeId = type.Id, TopLevelId = top != null ? top.Id : null,
                ZFeet = level.Elevation, BaseOffsetFeet = CreateHelp.Ft(baseOffsetMm), HeightFeet = heightFt, TopOffsetFeet = topOffsetFt, Structural = structural
            };

            Plan plan = CreateHelp.NewPlan("NEW Wall: " + type.Name, CreateHelp.Dict(
                "from_mm", a.ToDict(), "to_mm", b.ToDict(), "lengthMm", Math.Round(Pt.Distance(a, b), 1),
                "level", level.Name, "type", type.Name, "height", heightText, "baseOffsetMm", baseOffsetMm, "structural", structural), state);
            if (Pt.Distance(a, b) > 100000) { plan.Warnings.Add("The wall is longer than 100 m; check the coordinates are in millimetres."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            Line line = Line.CreateBound(CreateHelp.Xyz(s.Start, s.ZFeet), CreateHelp.Xyz(s.End, s.ZFeet));
            Wall wall = Wall.Create(doc, line, s.TypeId, s.LevelId, s.HeightFeet, s.BaseOffsetFeet, false, s.Structural);
            if (s.TopLevelId != null)
            {
                CreateHelp.MustSet(wall, BuiltInParameter.WALL_HEIGHT_TYPE, s.TopLevelId, "the top level");
                CreateHelp.MustSet(wall, BuiltInParameter.WALL_TOP_OFFSET, s.TopOffsetFeet, "the top offset");
            }
            return CreateHelp.Result(new List<Element> { wall }, CreateHelp.Dict("lengthMm", CreateHelp.Mm(line.Length), "heightMm", CreateHelp.Mm(s.HeightFeet)));
        }
    }

    /// <summary>Boundary-based slabs: a floor or a ceiling from a closed polygon on a level.</summary>
    internal static class BoundaryLoops
    {
        internal static IList<CurveLoop> From(IList<Pt> pts, double zFeet)
        {
            var curves = new List<Curve>();
            for (int i = 0; i < pts.Count; i++)
            {
                curves.Add(Line.CreateBound(CreateHelp.Xyz(pts[i], zFeet), CreateHelp.Xyz(pts[(i + 1) % pts.Count], zFeet)));
            }
            return new List<CurveLoop> { CurveLoop.Create(curves) };
        }

        internal static List<object> PointList(IList<Pt> pts)
        {
            var list = new List<object>();
            foreach (Pt p in pts) { list.Add(p.ToDict()); }
            return list;
        }
    }

    internal sealed class CreateFloor : CreateTool
    {
        private sealed class State
        {
            internal List<Pt> Points;
            internal ElementId LevelId, TypeId;
            internal double ZFeet, OffsetFeet;
            internal bool Structural;
        }

        public override string Name { get { return "create_floor"; } }
        public override string ActionTitle { get { return "Create floor"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE floor from a closed boundary polygon on a level. boundary_mm is a list of at least 3 points {x, y} in millimetres in order around the outline (the closing edge from the last point back to the first is added; repeating the first point at the end is fine). "
                     + "The outline must be simple: no crossing or touching edges, no edge shorter than " + CreateLimits.MinLengthMm + " mm, at least " + CreateLimits.MinPolygonAreaM2 + " m2. One outline only, no holes. "
                     + "floor_type_id is optional (default: the model's default floor type). offset_mm is the height offset from the level (default 0). structural=true marks it structural. "
                     + "The preview gives area and perimeter. Example: {\"boundary_mm\":[{\"x\":0,\"y\":0},{\"x\":6000,\"y\":0},{\"x\":6000,\"y\":4000},{\"x\":0,\"y\":4000}],\"level_id\":311}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "boundary_mm", "level_id" };
            return new Dictionary<string, object>
            {
                { "boundary_mm", new Dictionary<string, object> { { "type", "array" }, { "minItems", CreateLimits.MinPolygonPoints }, { "maxItems", CreateLimits.MaxPolygonPoints },
                    { "items", ModifyTargets.VectorSchema("A corner {x, y} in mm.") }, { "description", "Closed outline, corners in order." } } },
                { "level_id", Schema.IdValue("Level the floor belongs to.") },
                { "floor_type_id", Schema.IdValue("Floor type id (default: the model's default floor type).") },
                { "offset_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Height offset from the level in mm (default 0)." } } },
                { "structural", Schema.Bool("true: structural floor (default false).", false) }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            List<Pt> pts = PolygonLogic.ParseAndValidate(Arg.Get(args, "boundary_mm"), "boundary_mm");
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            FloorType type = CreateHelp.Optional<FloorType>(doc, args, "floor_type_id", "a floor type") ?? CreateHelp.DefaultType<FloorType>(doc, ElementTypeGroup.FloorType);
            if (type == null) { throw new RpcException(ErrorCodes.InvalidParams, "The model has no floor type. Pass 'floor_type_id' (list_element_types with category OST_Floors)."); }
            object offRaw = Arg.Get(args, "offset_mm");
            double offsetMm = offRaw == null ? 0 : PlanPoints.SignedMm(offRaw, "offset_mm");
            bool structural = Arg.Flag(args, "structural", false);

            double areaM2 = Math.Abs(PolygonLogic.SignedAreaMm2(pts)) / 1e6;
            var state = new State { Points = pts, LevelId = level.Id, TypeId = type.Id, ZFeet = level.Elevation, OffsetFeet = CreateHelp.Ft(offsetMm), Structural = structural };
            return CreateHelp.NewPlan("NEW Floor: " + type.Name, CreateHelp.Dict(
                "points", BoundaryLoops.PointList(pts), "areaM2", Math.Round(areaM2, 3), "perimeterMm", Math.Round(PolygonLogic.PerimeterMm(pts), 1),
                "level", level.Name, "type", type.Name, "offsetMm", offsetMm, "structural", structural), state);
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            Floor floor = Floor.Create(doc, BoundaryLoops.From(s.Points, s.ZFeet), s.TypeId, s.LevelId);
            if (Math.Abs(s.OffsetFeet) > 1e-9) { CreateHelp.MustSet(floor, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, s.OffsetFeet, "the height offset"); }
            if (s.Structural) { CreateHelp.SetParam(floor, BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL, 1); }
            double areaM2 = Math.Abs(PolygonLogic.SignedAreaMm2(s.Points)) / 1e6;
            return CreateHelp.Result(new List<Element> { floor }, CreateHelp.Dict("areaM2", Math.Round(areaM2, 3)));
        }
    }

    internal sealed class CreateCeiling : CreateTool
    {
        private sealed class State
        {
            internal List<Pt> Points;
            internal ElementId LevelId, TypeId;
            internal double ZFeet, OffsetFeet;
        }

        public override string Name { get { return "create_ceiling"; } }
        public override string ActionTitle { get { return "Create ceiling"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE ceiling from a closed boundary polygon on a level. boundary_mm is a list of at least 3 points {x, y} in millimetres in order around the outline (same rules as create_floor: simple outline, no short edges, no holes). "
                     + "height_offset_mm is the height of the ceiling above the level (default 2700); it is always set explicitly. ceiling_type_id is optional (default: the model's default ceiling type; a model with no ceiling type must be given one). "
                     + "Example: {\"boundary_mm\":[{\"x\":0,\"y\":0},{\"x\":6000,\"y\":0},{\"x\":6000,\"y\":4000},{\"x\":0,\"y\":4000}],\"level_id\":311,\"height_offset_mm\":2700}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "boundary_mm", "level_id" };
            return new Dictionary<string, object>
            {
                { "boundary_mm", new Dictionary<string, object> { { "type", "array" }, { "minItems", CreateLimits.MinPolygonPoints }, { "maxItems", CreateLimits.MaxPolygonPoints },
                    { "items", ModifyTargets.VectorSchema("A corner {x, y} in mm.") }, { "description", "Closed outline, corners in order." } } },
                { "level_id", Schema.IdValue("Level the ceiling belongs to.") },
                { "ceiling_type_id", Schema.IdValue("Ceiling type id (default: the model's default ceiling type).") },
                { "height_offset_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Height above the level in mm (default 2700)." } } }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            List<Pt> pts = PolygonLogic.ParseAndValidate(Arg.Get(args, "boundary_mm"), "boundary_mm");
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            CeilingType type = CreateHelp.Optional<CeilingType>(doc, args, "ceiling_type_id", "a ceiling type") ?? CreateHelp.DefaultType<CeilingType>(doc, ElementTypeGroup.CeilingType);
            if (type == null) { throw new RpcException(ErrorCodes.InvalidParams, "The model has no ceiling type. Pass 'ceiling_type_id' (list_element_types with category OST_Ceilings) or load one in Revit."); }
            object offRaw = Arg.Get(args, "height_offset_mm");
            double offsetMm = offRaw == null ? 2700.0 : PlanPoints.SignedMm(offRaw, "height_offset_mm");

            double areaM2 = Math.Abs(PolygonLogic.SignedAreaMm2(pts)) / 1e6;
            var state = new State { Points = pts, LevelId = level.Id, TypeId = type.Id, ZFeet = level.Elevation, OffsetFeet = CreateHelp.Ft(offsetMm) };
            return CreateHelp.NewPlan("NEW Ceiling: " + type.Name, CreateHelp.Dict(
                "points", BoundaryLoops.PointList(pts), "areaM2", Math.Round(areaM2, 3), "perimeterMm", Math.Round(PolygonLogic.PerimeterMm(pts), 1),
                "level", level.Name, "type", type.Name, "heightOffsetMm", offsetMm), state);
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            Ceiling ceiling = Ceiling.Create(doc, BoundaryLoops.From(s.Points, s.ZFeet), s.TypeId, s.LevelId);
            CreateHelp.MustSet(ceiling, BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM, s.OffsetFeet, "the height offset");
            double areaM2 = Math.Abs(PolygonLogic.SignedAreaMm2(s.Points)) / 1e6;
            return CreateHelp.Result(new List<Element> { ceiling }, CreateHelp.Dict("areaM2", Math.Round(areaM2, 3)));
        }
    }

    /// <summary>Structural columns and beams: family instances of the structural categories.</summary>
    internal static class StructuralTypes
    {
        internal static FamilySymbol Pick(Document doc, Dictionary<string, object> args, string key, BuiltInCategory category, string what)
        {
            FamilySymbol sym = CreateHelp.Optional<FamilySymbol>(doc, args, key, "a " + what + " type");
            if (sym == null)
            {
                sym = CreateHelp.DefaultSymbol(doc, category);
                if (sym == null)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "The model has no default " + what + " type. Pass '" + key + "' (list_element_types with category " + category + ").");
                }
            }
            if (!CreateHelp.IsCategory(sym, category))
            {
                string cat = sym.Category != null ? sym.Category.Name : "(none)";
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is a '" + cat + "' type, not a " + what + " type (" + category + "). "
                    + "Other families can be placed with place_family_instance.");
            }
            return sym;
        }
    }

    internal sealed class CreateColumn : CreateTool
    {
        private sealed class State
        {
            internal Pt Point;
            internal ElementId LevelId, SymbolId, TopLevelId;
            internal double ZFeet, BaseOffsetFeet, TopOffsetFeet, RotationRadians;
            internal bool HasTop;
        }

        public override string Name { get { return "create_column"; } }
        public override string ActionTitle { get { return "Create column"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE structural column at point_mm ({x, y} in mm) on a base level. column_type_id is a structural column family type (default: the model's default structural column type). "
                     + "Top: top_level_id (+ top_offset_mm), or height_mm (the column then runs from the base to base + height), or neither (Revit's default top). base_offset_mm moves the base from the level (default 0). "
                     + "rotation_degrees turns it counter-clockwise seen from above about its own axis. Architectural columns and other families: use place_family_instance. "
                     + "Example: {\"point_mm\":{\"x\":3000,\"y\":3000},\"level_id\":311,\"top_level_id\":312}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "point_mm", "level_id" };
            return new Dictionary<string, object>
            {
                { "point_mm", ModifyTargets.VectorSchema("Column position {x, y} in mm (z is ignored).") },
                { "level_id", Schema.IdValue("Base level.") },
                { "column_type_id", Schema.IdValue("Structural column family type id.") },
                { "top_level_id", Schema.IdValue("Top level (not together with height_mm).") },
                { "top_offset_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Offset of the top from top_level_id in mm (default 0)." } } },
                { "height_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Column height in mm when no top level is given." } } },
                { "base_offset_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Base offset from the level in mm (default 0)." } } },
                { "rotation_degrees", new Dictionary<string, object> { { "type", "number" }, { "description", "Rotation about the column's axis, -360..360 (default 0)." } } }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Pt p = PlanPoints.ParsePoint(Arg.Get(args, "point_mm"), "point_mm");
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            FamilySymbol sym = StructuralTypes.Pick(doc, args, "column_type_id", BuiltInCategory.OST_StructuralColumns, "structural column");

            object baseRaw = Arg.Get(args, "base_offset_mm");
            double baseOffsetMm = baseRaw == null ? 0 : PlanPoints.SignedMm(baseRaw, "base_offset_mm");
            Level top = CreateHelp.LevelArg(doc, args, "top_level_id", false);
            object heightRaw = Arg.Get(args, "height_mm");
            object topOffRaw = Arg.Get(args, "top_offset_mm");
            if (top != null && heightRaw != null) { throw new RpcException(ErrorCodes.InvalidParams, "Give either 'height_mm' or 'top_level_id', not both."); }
            if (top == null && topOffRaw != null) { throw new RpcException(ErrorCodes.InvalidParams, "'top_offset_mm' needs 'top_level_id'."); }
            object rotRaw = Arg.Get(args, "rotation_degrees");
            double rotation = rotRaw == null ? 0 : PlanPoints.RotationDegrees(rotRaw, "rotation_degrees");

            var state = new State
            {
                Point = p, LevelId = level.Id, SymbolId = sym.Id, ZFeet = level.Elevation, BaseOffsetFeet = CreateHelp.Ft(baseOffsetMm),
                RotationRadians = UnitMath.DegreesToRadians(rotation)
            };
            string topText = "Revit's default top";
            if (top != null)
            {
                double topOffMm = topOffRaw == null ? 0 : PlanPoints.SignedMm(topOffRaw, "top_offset_mm");
                double heightMm = UnitMath.FeetToMm((top.Elevation + CreateHelp.Ft(topOffMm)) - (level.Elevation + CreateHelp.Ft(baseOffsetMm)));
                if (heightMm < CreateLimits.MinLengthMm)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "The column top (level '" + top.Name + "' + " + topOffMm + " mm) is not above its base (level '" + level.Name + "' + " + baseOffsetMm + " mm).");
                }
                state.HasTop = true; state.TopLevelId = top.Id; state.TopOffsetFeet = CreateHelp.Ft(topOffMm);
                topText = "level '" + top.Name + "'" + (topOffMm != 0 ? " + " + topOffMm + " mm" : "") + " (height " + Math.Round(heightMm, 1) + " mm)";
            }
            else if (heightRaw != null)
            {
                double heightMm = PlanPoints.PositiveMm(heightRaw, "height_mm", CreateLimits.MaxHeightMm);
                state.HasTop = true; state.TopLevelId = level.Id; state.TopOffsetFeet = CreateHelp.Ft(baseOffsetMm + heightMm);
                topText = "height " + heightMm + " mm";
            }

            Plan plan = CreateHelp.NewPlan("NEW Column: " + CreateHelp.TypeLabel(sym), CreateHelp.Dict(
                "point_mm", p.ToDict(), "level", level.Name, "type", CreateHelp.TypeLabel(sym), "top", topText, "baseOffsetMm", baseOffsetMm, "rotationDegrees", rotation), state);
            if (!sym.IsActive) { plan.Warnings.Add("The column type is not in use yet; it is activated when applying."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var sym = (FamilySymbol)doc.GetElement(s.SymbolId);
            var level = (Level)doc.GetElement(s.LevelId);
            CreateHelp.EnsureActive(doc, sym);
            XYZ at = CreateHelp.Xyz(s.Point, s.ZFeet);
            FamilyInstance fi = doc.Create.NewFamilyInstance(at, sym, level, StructuralType.Column);
            if (fi == null) { throw new RpcException(ErrorCodes.ToolFailed, "Revit did not create the column."); }
            if (Math.Abs(s.BaseOffsetFeet) > 1e-9) { CreateHelp.MustSet(fi, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, s.BaseOffsetFeet, "the base offset"); }
            if (s.HasTop)
            {
                CreateHelp.MustSet(fi, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, s.TopLevelId, "the top level");
                CreateHelp.MustSet(fi, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, s.TopOffsetFeet, "the top offset");
            }
            if (Math.Abs(s.RotationRadians) > 1e-12)
            {
                ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(at, at + XYZ.BasisZ), s.RotationRadians);
            }
            return CreateHelp.Result(new List<Element> { fi }, null);
        }
    }

    internal sealed class CreateBeam : CreateTool
    {
        private sealed class State
        {
            internal Vec3 Start, End;
            internal ElementId LevelId, SymbolId;
            internal double ZFeet;
        }

        public override string Name { get { return "create_beam"; } }
        public override string ActionTitle { get { return "Create beam"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE structural beam along a straight line on a reference level. start_mm and end_mm are {x, y, z} in millimetres; z is the height ABOVE THE LEVEL (default 0, negative is below). "
                     + "beam_type_id is a structural framing family type (default: the model's default structural framing type). Braces and other families: use place_family_instance. "
                     + "Example: {\"start_mm\":{\"x\":0,\"y\":0,\"z\":3000},\"end_mm\":{\"x\":6000,\"y\":0,\"z\":3000},\"level_id\":311}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "start_mm", "end_mm", "level_id" };
            return new Dictionary<string, object>
            {
                { "start_mm", ModifyTargets.VectorSchema("Start {x, y, z} in mm; z = height above the level (default 0).") },
                { "end_mm", ModifyTargets.VectorSchema("End {x, y, z} in mm; z = height above the level (default 0).") },
                { "level_id", Schema.IdValue("Reference level.") },
                { "beam_type_id", Schema.IdValue("Structural framing family type id.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Vec3 a = MmArgs.Parse(Arg.Get(args, "start_mm"), "start_mm", false);
            Vec3 b = MmArgs.Parse(Arg.Get(args, "end_mm"), "end_mm", false);
            double len = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
            if (len < CreateLimits.MinLengthMm)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "The beam is only " + Math.Round(len, 2) + " mm long; the minimum is " + CreateLimits.MinLengthMm + " mm (millimetres, not metres).");
            }
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            FamilySymbol sym = StructuralTypes.Pick(doc, args, "beam_type_id", BuiltInCategory.OST_StructuralFraming, "structural framing");

            var state = new State { Start = a, End = b, LevelId = level.Id, SymbolId = sym.Id, ZFeet = level.Elevation };
            Plan plan = CreateHelp.NewPlan("NEW Beam: " + CreateHelp.TypeLabel(sym), CreateHelp.Dict(
                "start_mm", a.ToDict(), "end_mm", b.ToDict(), "lengthMm", Math.Round(len, 1), "level", level.Name, "type", CreateHelp.TypeLabel(sym)), state);
            if (!sym.IsActive) { plan.Warnings.Add("The beam type is not in use yet; it is activated when applying."); }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var sym = (FamilySymbol)doc.GetElement(s.SymbolId);
            var level = (Level)doc.GetElement(s.LevelId);
            CreateHelp.EnsureActive(doc, sym);
            XYZ p0 = new XYZ(CreateHelp.Ft(s.Start.X), CreateHelp.Ft(s.Start.Y), s.ZFeet + CreateHelp.Ft(s.Start.Z));
            XYZ p1 = new XYZ(CreateHelp.Ft(s.End.X), CreateHelp.Ft(s.End.Y), s.ZFeet + CreateHelp.Ft(s.End.Z));
            Curve curve = Line.CreateBound(p0, p1);
            FamilyInstance fi = doc.Create.NewFamilyInstance(curve, sym, level, StructuralType.Beam);
            if (fi == null) { throw new RpcException(ErrorCodes.ToolFailed, "Revit did not create the beam."); }
            return CreateHelp.Result(new List<Element> { fi }, null);
        }
    }
}
