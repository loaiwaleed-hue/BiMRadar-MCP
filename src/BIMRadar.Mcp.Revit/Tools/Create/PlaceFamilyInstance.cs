using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Modify;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.CreateTools
{
    /// <summary>
    /// Places one instance of a loaded family type at a point on a level. Only the families that Revit places by a point and a level are
    /// supported: level-based, two-level-based (columns), and level-based hosted (doors, windows: host_id needed). Face-based and work-plane-based
    /// families, curve-based, view-based and adaptive families are refused with a message that says why.
    /// </summary>
    internal sealed class PlaceFamilyInstance : CreateTool
    {
        private sealed class State
        {
            internal ElementId SymbolId, LevelId, HostId;
            internal Pt Point;
            internal double ZFeet, RotationRadians;
            internal string Placement;
        }

        public override string Name { get { return "place_family_instance"; } }
        public override string ActionTitle { get { return "Place family instance"; } }

        public override string Description
        {
            get
            {
                return "Places ONE instance of a family type (symbol_id) at point_mm on a level. point_mm is {x, y, z} in millimetres: x and y in model coordinates, z the height ABOVE THE LEVEL (default 0). "
                     + "rotation_degrees turns it counter-clockwise seen from above about the point (default 0). A type that is not in use yet is activated automatically. "
                     + "Supported families: placed by a level (furniture, equipment, generic models, columns) and level-based hosted families (doors, windows): for those host_id (the wall) is required and the point must lie on it. "
                     + "REFUSED with a clear message: face-based and work-plane-based families (they need a host face or work plane), curve-based, view-based (detail items, annotations) and adaptive families. "
                     + "Example: {\"symbol_id\":700,\"point_mm\":{\"x\":2500,\"y\":1000},\"level_id\":311,\"rotation_degrees\":90}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "symbol_id", "point_mm", "level_id" };
            return new Dictionary<string, object>
            {
                { "symbol_id", Schema.IdValue("Family type (symbol) id; list_element_types gives them.") },
                { "point_mm", ModifyTargets.VectorSchema("Position {x, y, z} in mm; z = height above the level (default 0).") },
                { "level_id", Schema.IdValue("Level the instance belongs to.") },
                { "host_id", Schema.IdValue("Host element (a wall) for hosted families such as doors and windows.") },
                { "rotation_degrees", new Dictionary<string, object> { { "type", "number" }, { "description", "Rotation about the vertical axis through the point, -360..360 (default 0)." } } }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            CheckArgs(args);
            FamilySymbol sym = CreateHelp.Required<FamilySymbol>(doc, args, "symbol_id", "a family type (symbol)");
            Level level = CreateHelp.LevelArg(doc, args, "level_id", true);
            Vec3 p = MmArgs.Parse(Arg.Get(args, "point_mm"), "point_mm", false);
            object rotRaw = Arg.Get(args, "rotation_degrees");
            double rotation = rotRaw == null ? 0 : PlanPoints.RotationDegrees(rotRaw, "rotation_degrees");
            Element host = CreateHelp.Optional<Element>(doc, args, "host_id", "an element");

            Family family = sym.Family;
            string placement = family != null ? family.FamilyPlacementType.ToString() : "Invalid";
            string label = CreateHelp.TypeLabel(sym);

            switch (placement)
            {
                case "OneLevelBased":
                case "TwoLevelsBased":
                    if (host != null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' is not a hosted family; leave 'host_id' out."); }
                    break;
                case "OneLevelBasedHosted":
                    if (host == null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' is hosted (for example a door or window in a wall): pass 'host_id', the wall it goes in."); }
                    if (!(host is HostObject)) { throw new RpcException(ErrorCodes.InvalidParams, "'host_id' must be a wall, floor or other host element."); }
                    break;
                case "WorkPlaneBased":
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' is a face-based or work-plane-based family. It needs a host face or work plane, which this tool does not take, so it is refused. "
                        + "Use a level-based type, or place it in Revit.");
                case "CurveBased":
                case "CurveBasedDetail":
                case "CurveDrivenStructural":
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' is placed along a line (" + placement + "). Beams are created with create_beam; other line-based families cannot be placed with this tool.");
                case "ViewBased":
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' is a view-based family (detail item or annotation); it belongs to one view and cannot be placed with this tool.");
                case "Adaptive":
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' is an adaptive family; it needs adaptive points and cannot be placed with this tool.");
                default:
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + label + "' has a placement type this tool does not support (" + placement + ").");
            }

            var state = new State
            {
                SymbolId = sym.Id, LevelId = level.Id, HostId = host != null ? host.Id : null, Point = new Pt(p.X, p.Y),
                ZFeet = level.Elevation + CreateHelp.Ft(p.Z), RotationRadians = UnitMath.DegreesToRadians(rotation), Placement = placement
            };
            Plan plan = CreateHelp.NewPlan("NEW " + (sym.Category != null ? sym.Category.Name : "Instance") + ": " + label, CreateHelp.Dict(
                "type", label, "level", level.Name, "point_mm", p.ToDict(), "rotationDegrees", rotation, "placement", placement, "host", host != null ? (object)Ids.Of(host.Id) : null), state);
            if (!sym.IsActive) { plan.Warnings.Add("The family type is not in use yet; it is activated when applying."); }
            if (host != null) { plan.Warnings.Add("The point must lie on the host element; Revit refuses the placement (and the call rolls back) if it does not."); }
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
            FamilyInstance fi;
            if (s.Placement == "OneLevelBasedHosted")
            {
                Element host = doc.GetElement(s.HostId);
                fi = doc.Create.NewFamilyInstance(at, sym, host, level, StructuralType.NonStructural);
            }
            else if (s.Placement == "TwoLevelsBased")
            {
                fi = doc.Create.NewFamilyInstance(at, sym, level, StructuralType.Column);
            }
            else
            {
                fi = doc.Create.NewFamilyInstance(at, sym, level, StructuralType.NonStructural);
            }
            if (fi == null) { throw new RpcException(ErrorCodes.ToolFailed, "Revit did not create the instance."); }

            if (Math.Abs(s.RotationRadians) > 1e-12)
            {
                ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(at, at + XYZ.BasisZ), s.RotationRadians);
            }
            return CreateHelp.Result(new List<Element> { fi }, null);
        }
    }
}
