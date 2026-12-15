using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>Moves elements by a vector in mm.</summary>
    internal sealed class MoveElements : WriteTool
    {
        private sealed class State { internal List<ElementId> Ids; internal XYZ Vector; }

        public override string Name { get { return "move_elements"; } }
        public override string ActionTitle { get { return "Move elements"; } }

        public override string Description
        {
            get
            {
                return "Moves up to " + ModifyLimits.MaxElements + " elements by a translation vector in millimetres (x east, y north, z up, in the project's coordinate system). "
                     + "Elements are given by ID only. Pinned elements, types and views are refused. Hosted elements (doors in a wall) follow Revit's normal rules. "
                     + "The preview shows each element's reference point before and after. Example: {\"elements\":[12345],\"vector_mm\":{\"x\":500,\"y\":0,\"z\":0}}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "vector_mm" };
            return new Dictionary<string, object>
            {
                { "elements", ModifyTargets.ElementsSchema() },
                { "vector_mm", ModifyTargets.VectorSchema("Translation in mm: {x, y, z}; missing axes are 0; not all zero.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "vector_mm" });
            List<IdRef> refs = ModifyTargets.ParseElements(args);
            Vec3 v = MmArgs.Parse(Arg.Get(args, "vector_mm"), "vector_mm", true);

            var plan = new Plan();
            var found = ModifyTargets.Resolve(doc, plan, refs, true, "moved");
            foreach (var kv in found)
            {
                Vec3? p = ModifyTargets.Position(kv.Value);
                kv.Key.Before = ModifyTargets.PositionOrNull(p);
                kv.Key.After = ModifyTargets.PositionOrNull(p.HasValue ? p.Value + v : (Vec3?)null);
            }
            plan.State = new State { Ids = ModifyTargets.IdsOf(found), Vector = Units.ToXyz(v) };
            plan.Warnings.Add("Positions are each element's reference point in mm (location point, middle of its location line, or bounding-box centre).");
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            ElementTransformUtils.MoveElements(app.ActiveUIDocument.Document, s.Ids, s.Vector);
            return new Dictionary<string, object> { { "moved", s.Ids.Count } };
        }
    }

    /// <summary>Rotates elements about a vertical axis.</summary>
    internal sealed class RotateElements : WriteTool
    {
        private sealed class State { internal List<ElementId> Ids; internal Line Axis; internal double Radians; }

        public override string Name { get { return "rotate_elements"; } }
        public override string ActionTitle { get { return "Rotate elements"; } }

        public override string Description
        {
            get
            {
                return "Rotates up to " + ModifyLimits.MaxElements + " elements about a VERTICAL axis. angle_degrees: positive turns counter-clockwise seen from above (plan view), within -360..360. "
                     + "The axis passes through center_mm {x, y} (millimetres, z ignored); without center_mm it passes through the centre of the bounding box of all the given elements. "
                     + "The result reports the centre used. Pinned elements, types and views are refused. Example: {\"elements\":[12345],\"angle_degrees\":90,\"center_mm\":{\"x\":0,\"y\":0}}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "angle_degrees" };
            return new Dictionary<string, object>
            {
                { "elements", ModifyTargets.ElementsSchema() },
                { "angle_degrees", new Dictionary<string, object> { { "type", "number" }, { "description", "Angle in degrees, counter-clockwise from above is positive." } } },
                { "center_mm", ModifyTargets.VectorSchema("Point the vertical axis passes through: {x, y} in mm. Default: centre of the elements' bounding box.") }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "angle_degrees", "center_mm" });
            List<IdRef> refs = ModifyTargets.ParseElements(args);
            double degrees = MmArgs.AngleDegrees(Arg.Get(args, "angle_degrees"), "angle_degrees");
            object centreRaw = Arg.Get(args, "center_mm");

            var plan = new Plan();
            var found = ModifyTargets.Resolve(doc, plan, refs, true, "rotated");

            Vec3 centre;
            string centreSource;
            if (centreRaw != null)
            {
                centre = MmArgs.Parse(centreRaw, "center_mm", false);
                centreSource = "given";
            }
            else
            {
                var boxes = new List<KeyValuePair<Vec3, Vec3>>();
                foreach (var kv in found)
                {
                    BoundingBoxXYZ bb = kv.Value.get_BoundingBox(null);
                    if (bb != null) { boxes.Add(new KeyValuePair<Vec3, Vec3>(Units.ToVec(bb.Min), Units.ToVec(bb.Max))); }
                }
                Vec3? c = PlanGeometry.CentreOf(boxes);
                if (!c.HasValue)
                {
                    if (found.Count == 0) { c = new Vec3(0, 0, 0); }   // nothing usable: the item errors explain it
                    else { throw new RpcException(ErrorCodes.InvalidParams, "These elements have no bounding box to take a centre from. Pass center_mm {x, y}."); }
                }
                centre = c.Value;
                centreSource = "centre of the bounding box of the elements";
            }

            foreach (var kv in found)
            {
                Vec3? p = ModifyTargets.Position(kv.Value);
                kv.Key.Before = ModifyTargets.PositionOrNull(p);
                kv.Key.After = ModifyTargets.PositionOrNull(p.HasValue ? PlanGeometry.Rotate(p.Value, centre.X, centre.Y, degrees) : (Vec3?)null);
            }
            plan.Warnings.Add("Rotating " + degrees + " degrees (positive = counter-clockwise from above) about the vertical axis through x=" + Math.Round(centre.X, 1)
                + " mm, y=" + Math.Round(centre.Y, 1) + " mm (" + centreSource + "). Positions shown are each element's reference point.");

            XYZ origin = new XYZ(Units.ToFeet(centre.X), Units.ToFeet(centre.Y), 0);
            plan.State = new State
            {
                Ids = ModifyTargets.IdsOf(found),
                Axis = Line.CreateUnbound(origin, XYZ.BasisZ),
                Radians = degrees * Math.PI / 180.0
            };
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            ElementTransformUtils.RotateElements(app.ActiveUIDocument.Document, s.Ids, s.Axis, s.Radians);
            return new Dictionary<string, object> { { "rotated", s.Ids.Count } };
        }
    }

    /// <summary>Mirrors elements in a vertical plane given by two plan points.</summary>
    internal sealed class MirrorElements : WriteTool
    {
        private sealed class State { internal List<ElementId> Ids; internal Plane Plane; internal bool Keep; }

        public override string Name { get { return "mirror_elements"; } }
        public override string ActionTitle { get { return "Mirror elements"; } }

        public override string Description
        {
            get
            {
                return "Mirrors up to " + ModifyLimits.MaxElements + " elements in the VERTICAL plane through two points given in plan, in millimetres (z ignored): point1_mm and point2_mm define the mirror line. "
                     + "keep_original (default true) keeps the originals and creates mirrored copies, whose ids are returned; false mirrors the elements in place. "
                     + "Elements that Revit cannot mirror are refused in the preview. Example: {\"elements\":[12345],\"point1_mm\":{\"x\":0,\"y\":0},\"point2_mm\":{\"x\":0,\"y\":1000},\"keep_original\":true}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "point1_mm", "point2_mm" };
            return new Dictionary<string, object>
            {
                { "elements", ModifyTargets.ElementsSchema() },
                { "point1_mm", ModifyTargets.VectorSchema("First point of the mirror line: {x, y} in mm.") },
                { "point2_mm", ModifyTargets.VectorSchema("Second point of the mirror line: {x, y} in mm; must differ from point1_mm in plan.") },
                { "keep_original", Schema.Bool("true (default): keep the originals and add mirrored copies. false: mirror in place.", true) }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "point1_mm", "point2_mm", "keep_original" });
            List<IdRef> refs = ModifyTargets.ParseElements(args);
            Vec3 p1 = MmArgs.Parse(Arg.Get(args, "point1_mm"), "point1_mm", false);
            Vec3 p2 = MmArgs.Parse(Arg.Get(args, "point2_mm"), "point2_mm", false);
            bool keep = Arg.Flag(args, "keep_original", true);
            double nx, ny;
            PlanGeometry.MirrorNormal(p1, p2, out nx, out ny);

            var plan = new Plan();
            var found = ModifyTargets.Resolve(doc, plan, refs, !keep, "mirrored in place");
            foreach (var kv in found)
            {
                if (!ElementTransformUtils.CanMirrorElement(doc, kv.Value.Id))
                {
                    kv.Key.Error = "Revit cannot mirror this element (for example a level or another system-controlled element).";
                    continue;
                }
                Vec3? p = ModifyTargets.Position(kv.Value);
                kv.Key.Before = ModifyTargets.PositionOrNull(p);
                kv.Key.After = ModifyTargets.PositionOrNull(p.HasValue ? PlanGeometry.Mirror(p.Value, p1, p2) : (Vec3?)null);
            }
            plan.Warnings.Add(keep
                ? "Originals are kept; mirrored copies are created (their ids are returned). Positions shown are the reference points of the copies."
                : "Elements are mirrored in place (no copies).");

            XYZ origin = new XYZ(Units.ToFeet(p1.X), Units.ToFeet(p1.Y), 0);
            plan.State = new State
            {
                Ids = ModifyTargets.IdsOf(found),
                Plane = Plane.CreateByNormalAndOrigin(new XYZ(nx, ny, 0), origin),
                Keep = keep
            };
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            IList<ElementId> created = ElementTransformUtils.MirrorElements(app.ActiveUIDocument.Document, s.Ids, s.Plane, s.Keep);
            var result = new Dictionary<string, object> { { "mirrored", s.Ids.Count }, { "keptOriginals", s.Keep } };
            if (created != null && created.Count > 0)
            {
                result["newElementCount"] = created.Count;
                result["newElementIds"] = IdList.Bounded(created, out bool truncated);
                if (truncated) { result["newElementIdsTruncated"] = true; }
            }
            return result;
        }
    }

    /// <summary>Copies elements at a fixed offset, one or more times.</summary>
    internal sealed class CopyElements : WriteTool
    {
        private sealed class State { internal List<ElementId> Ids; internal Vec3 Step; internal int Count; }

        public override string Name { get { return "copy_elements"; } }
        public override string ActionTitle { get { return "Copy elements"; } }

        public override string Description
        {
            get
            {
                return "Copies elements within the same document. offset_mm {x, y, z} is the translation of the FIRST copy; count (default 1, max " + ModifyLimits.MaxCopies + ") makes further copies at 2x, 3x ... the offset. "
                     + "At most " + ModifyLimits.MaxElements + " elements and " + ModifyLimits.MaxNewElements + " elements x copies per call. The new element ids are returned, per copy. "
                     + "Example: {\"elements\":[12345],\"offset_mm\":{\"x\":3000},\"count\":4}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "elements", "offset_mm" };
            return new Dictionary<string, object>
            {
                { "elements", ModifyTargets.ElementsSchema() },
                { "offset_mm", ModifyTargets.VectorSchema("Translation of the first copy in mm: {x, y, z}; not all zero.") },
                { "count", Schema.Int("Number of copies (default 1).", 1, ModifyLimits.MaxCopies, 1) }
            };
        }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "elements", "offset_mm", "count" });
            List<IdRef> refs = ModifyTargets.ParseElements(args);
            Vec3 step = MmArgs.Parse(Arg.Get(args, "offset_mm"), "offset_mm", true);
            object countRaw = Arg.Get(args, "count");
            int count = countRaw == null ? 1 : MmArgs.Whole(countRaw, "count", 1, ModifyLimits.MaxCopies);

            var plan = new Plan();
            var found = ModifyTargets.Resolve(doc, plan, refs, false, "copied");
            CopyMath.CheckTotal(found.Count, count);
            foreach (var kv in found)
            {
                Vec3? p = ModifyTargets.Position(kv.Value);
                kv.Key.Before = ModifyTargets.PositionOrNull(p);
                var after = new Dictionary<string, object> { { "copies", count } };
                if (p.HasValue) { after["lastCopyAt"] = (p.Value + CopyMath.OffsetOfCopy(step, count)).ToDict(); }
                kv.Key.After = after;
            }
            plan.Warnings.Add(count + " cop" + (count == 1 ? "y" : "ies") + " per element, each " + Math.Round(Math.Sqrt(step.X * step.X + step.Y * step.Y + step.Z * step.Z), 1)
                + " mm further than the one before. A copied element can bring dependent elements with it, so the real number of new elements may be higher.");
            plan.State = new State { Ids = ModifyTargets.IdsOf(found), Step = step, Count = count };
            return plan;
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            var s = (State)plan.State;
            Document doc = app.ActiveUIDocument.Document;
            var copies = new List<object>();
            int total = 0;
            for (int k = 1; k <= s.Count; k++)
            {
                ICollection<ElementId> made = ElementTransformUtils.CopyElements(doc, s.Ids, Units.ToXyz(CopyMath.OffsetOfCopy(s.Step, k)));
                total += made.Count;
                bool truncated;
                var entry = new Dictionary<string, object> { { "copy", k }, { "newElementIds", IdList.Bounded(made, out truncated) } };
                if (truncated) { entry["truncated"] = true; }
                copies.Add(entry);
            }
            return new Dictionary<string, object> { { "copies", s.Count }, { "newElementCount", total }, { "byCopy", copies } };
        }
    }

    /// <summary>Id lists in results stay bounded.</summary>
    internal static class IdList
    {
        internal const int MaxInResult = 1000;

        internal static List<object> Bounded(IEnumerable<ElementId> ids, out bool truncated)
        {
            truncated = false;
            var list = new List<object>();
            foreach (ElementId id in ids)
            {
                if (list.Count >= MaxInResult) { truncated = true; break; }
                list.Add(ElementResolver.ValueOf(id));
            }
            return list;
        }
    }
}
