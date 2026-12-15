using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Modify;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.CreateTools
{
    internal sealed class CreateLevel : CreateTool
    {
        private sealed class State { internal double ElevationFeet; internal string Name; }

        public override string Name { get { return "create_level"; } }
        public override string ActionTitle { get { return "Create level"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE level at an elevation in millimetres (project coordinates, 0 = project base point elevation as Revit stores it). name is optional but recommended and must not already be used by another level "
                     + "(names are compared exactly; a name that differs only in letter case is warned about). No view is created for the level: use create_floor_plan afterwards. "
                     + "Example: {\"elevation_mm\":3500,\"name\":\"Level 2\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elevation_mm" };
            return new Dictionary<string, object>
            {
                { "elevation_mm", new Dictionary<string, object> { { "type", "number" }, { "description", "Elevation in mm." } } },
                { "name", Schema.Str("Level name (default: Revit's own numbering).") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            if (Arg.Get(args, "elevation_mm") == null) { throw new RpcException(ErrorCodes.InvalidParams, "'elevation_mm' is required."); }
            double mm = PlanPoints.SignedMm(Arg.Get(args, "elevation_mm"), "elevation_mm");
            string name = CreateHelp.OptionalName(args, "name");

            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
            Plan plan = CreateHelp.NewPlan("NEW Level" + (name != null ? ": " + name : ""),
                CreateHelp.Dict("elevation_mm", mm, "name", name), new State { ElevationFeet = CreateHelp.Ft(mm), Name = name });
            if (name != null) { CreateHelp.CheckNameFree(plan, plan.Items[0], levels.Select(l => l.Name), name, "level"); }
            foreach (Level l in levels)
            {
                if (Math.Abs(UnitMath.FeetToMm(l.Elevation) - mm) < 1.0)
                {
                    plan.Warnings.Add("Level '" + l.Name + "' is already at this elevation (within 1 mm).");
                }
            }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            Level level = Autodesk.Revit.DB.Level.Create(doc, s.ElevationFeet);
            if (s.Name != null) { level.Name = s.Name; }
            return CreateHelp.Result(new List<Element> { level }, CreateHelp.Dict("elevationMm", CreateHelp.Mm(level.Elevation)));
        }
    }

    internal sealed class CreateGrid : CreateTool
    {
        private sealed class State { internal Pt Start, End; internal string Name; }

        public override string Name { get { return "create_grid"; } }
        public override string ActionTitle { get { return "Create grid"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE straight grid line from start_mm to end_mm ({x, y} in millimetres, at least " + CreateLimits.MinLengthMm + " mm long). name is optional (default: Revit's next grid number) and must not already be used by another grid. "
                     + "Example: {\"start_mm\":{\"x\":0,\"y\":-2000},\"end_mm\":{\"x\":0,\"y\":12000},\"name\":\"A\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "start_mm", "end_mm" };
            return new Dictionary<string, object>
            {
                { "start_mm", ModifyTargets.VectorSchema("Start {x, y} in mm.") },
                { "end_mm", ModifyTargets.VectorSchema("End {x, y} in mm.") },
                { "name", Schema.Str("Grid name, for example A or 1.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Pt a = PlanPoints.ParsePoint(Arg.Get(args, "start_mm"), "start_mm");
            Pt b = PlanPoints.ParsePoint(Arg.Get(args, "end_mm"), "end_mm");
            PlanPoints.CheckLine(a, b, "grid");
            string name = CreateHelp.OptionalName(args, "name");

            Plan plan = CreateHelp.NewPlan("NEW Grid" + (name != null ? ": " + name : ""),
                CreateHelp.Dict("from_mm", a.ToDict(), "to_mm", b.ToDict(), "lengthMm", Math.Round(Pt.Distance(a, b), 1), "name", name), new State { Start = a, End = b, Name = name });
            if (name != null)
            {
                var names = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().Select(g => g.Name);
                CreateHelp.CheckNameFree(plan, plan.Items[0], names, name, "grid");
            }
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            Grid grid = Grid.Create(doc, Line.CreateBound(CreateHelp.Xyz(s.Start, 0), CreateHelp.Xyz(s.End, 0)));
            if (s.Name != null) { grid.Name = s.Name; }
            return CreateHelp.Result(new List<Element> { grid }, null);
        }
    }

    internal sealed class CreateRoom : CreateTool
    {
        private sealed class State { internal ElementId LevelId; internal Pt Point; internal string RoomName, Number; }

        public override string Name { get { return "create_room"; } }
        public override string ActionTitle { get { return "Create room"; } }

        public override string Description
        {
            get
            {
                return "Creates ONE room at a point on a level: the room fills the closed area (walls, room separation lines, other room-bounding elements) around the point, like Revit's Room tool. "
                     + "point_mm is {x, y} in millimetres; level_id is the level; the level needs a floor plan (create_floor_plan if it has none). name and number are optional. "
                     + "If the point is not inside a closed boundary Revit cannot make a room: the call fails and rolls back (nothing is left behind). The point must not already be inside another room. "
                     + "Example: {\"level_id\":311,\"point_mm\":{\"x\":2500,\"y\":2000},\"name\":\"Office\",\"number\":\"101\"}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "level_id", "point_mm" };
            return new Dictionary<string, object>
            {
                { "level_id", Schema.IdValue("Level of the room.") },
                { "point_mm", ModifyTargets.VectorSchema("A point inside the enclosed area {x, y} in mm.") },
                { "name", Schema.Str("Room name.") },
                { "number", Schema.Str("Room number (text).") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            Pt p = PlanPoints.ParsePoint(Arg.Get(args, "point_mm"), "point_mm");
            string name = CreateHelp.OptionalName(args, "name");
            string number = null;
            if (Arg.Get(args, "number") != null)
            {
                number = Arg.Text(args, "number", false);
                if (number.Length > 100) { throw new RpcException(ErrorCodes.InvalidParams, "'number' is longer than 100 characters."); }
            }

            bool hasPlan = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Any(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel != null && Ids.Of(v.GenLevel.Id) == Ids.Of(level.Id));

            Plan plan = CreateHelp.NewPlan("NEW Room" + (number != null ? " " + number : "") + (name != null ? " " + name : ""),
                CreateHelp.Dict("level", level.Name, "point_mm", p.ToDict(), "name", name, "number", number),
                new State { LevelId = level.Id, Point = p, RoomName = name, Number = number });
            PlanItem item = plan.Items[0];
            if (!hasPlan)
            {
                item.Error = "Level '" + level.Name + "' has no floor plan view, and Revit places rooms through a plan view. Create one first with create_floor_plan.";
                return plan;
            }

            XYZ probe = new XYZ(CreateHelp.Ft(p.X), CreateHelp.Ft(p.Y), level.Elevation + 0.5);
            var rooms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>().ToList();
            foreach (Room r in rooms)
            {
                if (r.Location == null || r.Level == null || Ids.Of(r.Level.Id) != Ids.Of(level.Id)) { continue; }
                if (r.IsPointInRoom(probe))
                {
                    item.Error = "The point is already inside room " + r.Number + " '" + r.Name + "' (id " + Ids.Of(r.Id) + ").";
                    return plan;
                }
            }
            if (number != null && rooms.Any(r => string.Equals(r.Number, number, StringComparison.OrdinalIgnoreCase)))
            {
                plan.Warnings.Add("Another room already has the number '" + number + "'; Revit allows it but reports a warning about duplicate numbers.");
            }
            plan.Warnings.Add("Whether the point is enclosed is only known when Revit creates the room. If it is not, the call fails and nothing is changed.");
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var level = (Level)doc.GetElement(s.LevelId);
            Room room = doc.Create.NewRoom(level, new UV(CreateHelp.Ft(s.Point.X), CreateHelp.Ft(s.Point.Y)));
            if (room == null)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "Revit could not create a room at that point. Is the point inside an area closed by walls, room separation lines or other room-bounding elements on level '" + level.Name + "'?");
            }
            if (room.Area <= 1e-9)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "Revit created a room at that point but it is not enclosed (area 0). The point is not inside a closed boundary on level '" + level.Name + "'. Nothing was kept.");
            }
            if (s.RoomName != null) { room.Name = s.RoomName; }
            if (s.Number != null) { room.Number = s.Number; }
            return CreateHelp.Result(new List<Element> { room }, CreateHelp.Dict("areaM2", Math.Round(UnitMath.SquareFeetToSquareMetres(room.Area), 3), "number", room.Number));
        }
    }
}
