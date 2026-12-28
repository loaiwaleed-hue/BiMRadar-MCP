using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static List<object> Poly(params double[] xy)
        {
            var l = new List<object>();
            for (int i = 0; i + 1 < xy.Length; i += 2) { l.Add(V("x", xy[i], "y", xy[i + 1])); }
            return l;
        }

        private static List<Pt> P(params double[] xy)
        {
            var l = new List<Pt>();
            for (int i = 0; i + 1 < xy.Length; i += 2) { l.Add(new Pt(xy[i], xy[i + 1])); }
            return l;
        }

        private static void RegisterCreateLogic()
        {
            // ---------------------------------------------------------------- unit conversion
            Add("create: mm, m2 and degrees convert to Revit units and back", () =>
            {
                True(Near(UnitMath.MmToFeet(304.8), 1.0), "304.8 mm is 1 ft");
                True(Near(UnitMath.FeetToMm(UnitMath.MmToFeet(2700)), 2700), "round trip mm");
                True(Near(UnitMath.SquareMetresToSquareFeet(1), 10.763910416709722), "1 m2 in ft2");
                True(Math.Abs(UnitMath.SquareFeetToSquareMetres(UnitMath.SquareMetresToSquareFeet(12.5)) - 12.5) < 1e-9, "round trip m2");
                True(Near(UnitMath.DegreesToRadians(180), Math.PI), "180 degrees");
                True(Near(UnitMath.RadiansToDegrees(Math.PI / 2), 90), "pi/2");
            });

            Add("create: numbers and lengths are checked, text and absurd values refused", () =>
            {
                True(Near(PlanPoints.PositiveMm(3000L, "height_mm", CreateLimits.MaxHeightMm), 3000), "long accepted");
                True(Near(PlanPoints.PositiveMm(2500.5, "height_mm", CreateLimits.MaxHeightMm), 2500.5), "double accepted");
                Throws<RpcException>(() => PlanPoints.PositiveMm(0L, "height_mm", CreateLimits.MaxHeightMm));
                Throws<RpcException>(() => PlanPoints.PositiveMm(-5L, "height_mm", CreateLimits.MaxHeightMm));
                Throws<RpcException>(() => PlanPoints.PositiveMm("3000", "height_mm", CreateLimits.MaxHeightMm));
                Throws<RpcException>(() => PlanPoints.PositiveMm(1e9, "height_mm", CreateLimits.MaxHeightMm));
                Throws<RpcException>(() => PlanPoints.SignedMm(1e9, "offset_mm"));
                True(Near(PlanPoints.SignedMm(-250L, "offset_mm"), -250), "negative offset fine");
                Throws<RpcException>(() => PlanPoints.Number(double.NaN, "x"));
                True(Near(PlanPoints.RotationDegrees(-90L, "rotation_degrees"), -90), "rotation");
                Throws<RpcException>(() => PlanPoints.RotationDegrees(721L, "rotation_degrees"));
            });

            // ---------------------------------------------------------------- lines and minimum length
            Add("create: a line shorter than the minimum is refused with the length and a unit hint", () =>
            {
                PlanPoints.CheckLine(new Pt(0, 0), new Pt(1000, 0), "wall");
                PlanPoints.CheckLine(new Pt(0, 0), new Pt(CreateLimits.MinLengthMm, 0), "wall");
                var ex = Throws<RpcException>(() => PlanPoints.CheckLine(new Pt(0, 0), new Pt(3, 4), "wall"));
                True(ex.Message.Contains("5") && ex.Message.Contains("millimetres"), "length and hint: " + ex.Message);
                Throws<RpcException>(() => PlanPoints.CheckLine(new Pt(100, 100), new Pt(100, 100), "grid"));
            });

            Add("create: point parsing ignores z and refuses unknown keys", () =>
            {
                Pt p = PlanPoints.ParsePoint(V("x", 100L, "y", 250.5, "z", 3L), "point_mm");
                True(Near(p.X, 100) && Near(p.Y, 250.5), "x, y");
                Throws<RpcException>(() => PlanPoints.ParsePoint(V("x", 1L, "q", 2L), "point_mm"));
                Throws<RpcException>(() => PlanPoints.ParsePoint("1,2", "point_mm"));
            });

            // ---------------------------------------------------------------- polygons
            Add("create: a simple rectangle is a valid boundary; area and perimeter are right", () =>
            {
                List<Pt> pts = PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0, 5000, 4000, 0, 4000), "boundary_mm");
                Equal(4, pts.Count, "points");
                True(Near(Math.Abs(PolygonLogic.SignedAreaMm2(pts)), 20e6), "area 20 m2");
                True(Near(PolygonLogic.PerimeterMm(pts), 18000), "perimeter");
                True(PolygonLogic.SignedAreaMm2(pts) > 0, "counter-clockwise is positive");
                True(PolygonLogic.SignedAreaMm2(P(0, 0, 0, 4000, 5000, 4000, 5000, 0)) < 0, "clockwise is negative");
            });

            Add("create: a polygon that repeats its first point at the end is accepted and the repeat is dropped", () =>
            {
                List<Pt> pts = PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0, 5000, 4000, 0, 4000, 0, 0), "boundary_mm");
                Equal(4, pts.Count, "closing point dropped");
                List<Pt> near = PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0, 5000, 4000, 0, 4000, 3, 4), "boundary_mm");
                Equal(4, near.Count, "closing point within the minimum length is dropped too");
            });

            Add("create: fewer than three points, short edges and duplicate points are refused with the edge number", () =>
            {
                Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0), "boundary_mm"));
                Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0, 0, 0), "boundary_mm"));
                var dup = Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0, 5000, 0, 5000, 4000, 0, 4000), "boundary_mm"));
                True(dup.Message.Contains("edge 2"), "names the edge: " + dup.Message);
                var shortEdge = Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 5000, 0, 5000, 4000, 5000, 4003), "boundary_mm"));
                True(shortEdge.Message.Contains("minimum"), "short edge: " + shortEdge.Message);
            });

            Add("create: not an array, points that are not objects, and too many points are refused", () =>
            {
                Throws<RpcException>(() => PolygonLogic.ParsePoints("0,0 5,0 5,4", "boundary_mm"));
                Throws<RpcException>(() => PolygonLogic.ParsePoints(new List<object> { 1L, 2L, 3L }, "boundary_mm"));
                var many = new List<object>();
                for (int i = 0; i < CreateLimits.MaxPolygonPoints + 5; i++) { many.Add(V("x", (double)i * 100, "y", i % 2 == 0 ? 0.0 : 100.0)); }
                Throws<RpcException>(() => PolygonLogic.ParsePoints(many, "boundary_mm"));
            });

            Add("create: a bow-tie (edges that cross) is refused", () =>
            {
                var ex = Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 4000, 4000, 4000, 0, 0, 4000), "boundary_mm"));
                True(ex.Message.Contains("cross"), "says cross: " + ex.Message);
            });

            Add("create: an outline that touches itself or folds back is refused", () =>
            {
                // vertex of edge 4 lies on edge 1
                Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 4000, 0, 4000, 4000, 2000, 4000, 2000, 0, 0, 4000), "boundary_mm"));
                // spike: edge 2 goes out and edge 3 returns along the same line
                Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 4000, 0, 6000, 0, 4000, 0, 4000, 3000, 0, 3000), "boundary_mm"));
            });

            Add("create: an L-shaped outline is valid", () =>
            {
                List<Pt> pts = PolygonLogic.ParseAndValidate(Poly(0, 0, 6000, 0, 6000, 2000, 2000, 2000, 2000, 5000, 0, 5000), "boundary_mm");
                Equal(6, pts.Count, "six corners");
                True(Near(Math.Abs(PolygonLogic.SignedAreaMm2(pts)), 6000.0 * 2000 + 2000.0 * 3000), "area of the L");
            });

            Add("create: a polygon with almost no area is refused as a unit mistake", () =>
            {
                var ex = Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 50, 0, 50, 50, 0, 50), "boundary_mm"));
                True(ex.Message.Contains("m2"), "mentions area: " + ex.Message);
                // three collinear points have no area (and fold back / overlap)
                Throws<RpcException>(() => PolygonLogic.ParseAndValidate(Poly(0, 0, 1000, 0, 2000, 0), "boundary_mm"));
            });

            Add("create: segment intersection tests", () =>
            {
                True(PolygonLogic.SegmentsTouch(new Pt(0, 0), new Pt(10, 10), new Pt(0, 10), new Pt(10, 0)), "X crossing");
                True(PolygonLogic.SegmentsTouch(new Pt(0, 0), new Pt(10, 0), new Pt(10, 0), new Pt(20, 5)), "sharing an end");
                True(PolygonLogic.SegmentsTouch(new Pt(0, 0), new Pt(10, 0), new Pt(5, 0), new Pt(15, 0)), "collinear overlap");
                True(PolygonLogic.SegmentsTouch(new Pt(0, 0), new Pt(10, 0), new Pt(5, 0), new Pt(5, 5)), "T junction");
                True(!PolygonLogic.SegmentsTouch(new Pt(0, 0), new Pt(10, 0), new Pt(0, 1), new Pt(10, 1)), "parallel apart");
                True(!PolygonLogic.SegmentsTouch(new Pt(0, 0), new Pt(10, 0), new Pt(11, 0), new Pt(20, 0)), "collinear apart");
            });

            // ---------------------------------------------------------------- closed loop
            Add("create: closed chain detection", () =>
            {
                List<Pt> sq = P(0, 0, 4000, 0, 4000, 4000, 0, 4000);
                True(PolygonLogic.IsClosedChain(PolygonLogic.Edges(sq), 0.1), "edges of a polygon form a closed chain");

                var open = PolygonLogic.Edges(sq);
                open.RemoveAt(open.Count - 1);
                True(!PolygonLogic.IsClosedChain(open, 0.1), "missing the closing edge");

                var gap = PolygonLogic.Edges(sq);
                gap[1] = new KeyValuePair<Pt, Pt>(new Pt(4000, 5), gap[1].Value);   // starts 5 mm off where edge 1 ended
                True(!PolygonLogic.IsClosedChain(gap, 1.0), "5 mm gap with 1 mm tolerance");
                True(PolygonLogic.IsClosedChain(gap, 10.0), "5 mm gap with 10 mm tolerance");

                True(!PolygonLogic.IsClosedChain(null, 1.0), "null");
                True(!PolygonLogic.IsClosedChain(new List<KeyValuePair<Pt, Pt>>(), 1.0), "empty");
            });

            // ---------------------------------------------------------------- parallel lines
            Add("create: parallel test and distance between parallel lines (dimensions)", () =>
            {
                True(LineMath.AreParallel(new Pt(1, 0), new Pt(-5, 0), 0.5), "opposite directions are parallel");
                True(LineMath.AreParallel(new Pt(1000, 0), new Pt(1000, 3), 0.5), "0.17 degrees apart");
                True(!LineMath.AreParallel(new Pt(1000, 0), new Pt(1000, 100), 0.5), "5.7 degrees apart");
                True(!LineMath.AreParallel(new Pt(0, 0), new Pt(1, 0), 0.5), "zero length is never parallel");
                True(Near(LineMath.DistanceToLine(new Pt(0, 0), new Pt(1, 0), new Pt(7000, 3500)), 3500), "distance to a horizontal line");
                True(Near(LineMath.DistanceToLine(new Pt(0, 0), new Pt(3, 4), new Pt(10, 0)), 8), "distance to a slanted line");
            });

            // ---------------------------------------------------------------- sections
            Add("create: a section from a box looks toward the requested side and covers the box", () =>
            {
                var min = new Vec3(0, 0, 0);
                var max = new Vec3(6000, 4000, 3000);
                foreach (string look in new[] { "north", "south", "east", "west" })
                {
                    SectionSpec s = SectionMath.FromBox(min, max, look, 500);
                    string actual = SectionSpec.Compass(s.LookDirection);
                    Equal(look, actual, "look direction of " + look);
                    True(Near(s.Height, 4000), "height = 3000 + 2 x 500");
                    True(Near(s.BaseZ, -500), "base");
                    bool alongX = look == "north" || look == "south";
                    True(Near(s.Width, alongX ? 7000 : 5000), "width for " + look);
                    True(Near(s.Depth, alongX ? 5000 : 7000), "depth for " + look);

                    // the box centre must be in front of the line (on the side the view looks to) and within the depth
                    Pt c = new Pt(3000, 2000);
                    Pt rel = c - s.Midpoint;
                    double ahead = Pt.Dot(rel, s.LookDirection);
                    True(ahead > 0 && ahead < s.Depth, "box centre is inside the depth for " + look + " (" + ahead + ")");
                }
            });

            Add("create: a section from two points looks to the left of the line (counter-clockwise side)", () =>
            {
                SectionSpec east = SectionMath.FromLine(new Pt(0, 0), new Pt(5000, 0), 0, 3000, 2000);
                Equal("north", SectionSpec.Compass(east.LookDirection), "line pointing east looks north");
                SectionSpec north = SectionMath.FromLine(new Pt(0, 0), new Pt(0, 5000), 0, 3000, 2000);
                Equal("west", SectionSpec.Compass(north.LookDirection), "line pointing north looks west");
                True(Near(east.Midpoint.X, 2500) && Near(east.Midpoint.Y, 0), "midpoint");
                True(Near(east.Direction.X, 1) && Near(east.Direction.Y, 0), "direction is a unit vector");
            });

            Add("create: section arguments are checked", () =>
            {
                Throws<RpcException>(() => SectionMath.FromLine(new Pt(0, 0), new Pt(2, 0), 0, 3000, 1000));
                Throws<RpcException>(() => SectionMath.FromLine(new Pt(0, 0), new Pt(5000, 0), 0, 0, 1000));
                Throws<RpcException>(() => SectionMath.FromLine(new Pt(0, 0), new Pt(5000, 0), 0, 3000, -1));
                Throws<RpcException>(() => SectionMath.FromBox(new Vec3(0, 0, 0), new Vec3(1, 1, 1), "up", 0));
            });

            // ---------------------------------------------------------------- names and filter rules
            Add("create: name clashes are exact, case-only or none", () =>
            {
                var existing = new[] { "Level 1", "Level 2", null };
                Equal(NameClash.Exact, NameClashes.Check(existing, "Level 2"), "exact");
                Equal(NameClash.CaseOnly, NameClashes.Check(existing, "level 1"), "case only");
                Equal(NameClash.None, NameClashes.Check(existing, "Level 3"), "none");
                Equal(NameClash.Exact, NameClashes.Check(new[] { "a", "A" }, "a"), "exact wins over case-only");
            });

            Add("create: filter operators parse in long and short forms; contains needs text", () =>
            {
                Equal(RuleOperator.Equals, FilterRules.ParseOperator("equals"), "equals");
                Equal(RuleOperator.Equals, FilterRules.ParseOperator(" EQ "), "eq");
                Equal(RuleOperator.Contains, FilterRules.ParseOperator("contains"), "contains");
                Equal(RuleOperator.Greater, FilterRules.ParseOperator("gt"), "gt");
                Equal(RuleOperator.Greater, FilterRules.ParseOperator(">"), ">");
                Equal(RuleOperator.Less, FilterRules.ParseOperator("lt"), "lt");
                Throws<RpcException>(() => FilterRules.ParseOperator("like"));
                Throws<RpcException>(() => FilterRules.ParseOperator(null));
                True(FilterRules.CheckOperator(RuleOperator.Contains, "string", "Mark") == null, "contains on text");
                True(FilterRules.CheckOperator(RuleOperator.Contains, "number", "Width") != null, "contains on a number");
                True(FilterRules.CheckOperator(RuleOperator.Greater, "number", "Width") == null, "gt on a number");
            });

            // ---------------------------------------------------------------- export paths and overwrite planning
            Add("export: default folder is under Documents\\BIMRadar\\Exports with a timestamp", () =>
            {
                string f = ExportPlanner.DefaultFolder(Path.Combine("C:", "Users", "loay"), new DateTime(2026, 12, 15, 9, 5, 7));
                True(f.EndsWith(Path.Combine("Documents", "BIMRadar", "Exports", "20261215-090507")), f);
                True(f.Contains("loay"), "starts at the profile folder");
            });

            Add("export: file names are made safe for Windows", () =>
            {
                Equal("Plan_A_B_", ExportPlanner.SanitizeFileName("Plan:A/B?", "x"), "invalid characters");
                Equal("x", ExportPlanner.SanitizeFileName("   ", "x"), "blank falls back");
                Equal("x", ExportPlanner.SanitizeFileName("???", "x"), "only invalid characters falls back");
                Equal("_con", ExportPlanner.SanitizeFileName("con", "x"), "reserved device name keeps its case");
                Equal("name", ExportPlanner.SanitizeFileName("name. . ", "x"), "trailing dots and spaces");
                Equal(120, ExportPlanner.SanitizeFileName(new string('a', 300), "x").Length, "length limit");
                Equal("Sheet A101 - Floor Plan", ExportPlanner.SanitizeFileName("Sheet A101 - Floor Plan", "x"), "normal name unchanged");
                True(!ExportPlanner.SanitizeFileName("..\\..\\evil", "x").Contains("\\"), "no folder separators survive");
            });

            Add("export: folder must be a full path without '..' or device paths; blank means the default", () =>
            {
                Equal("D:\\def", ExportPlanner.ResolveFolder(null, "D:\\def"), "null");
                Equal("D:\\def", ExportPlanner.ResolveFolder("  ", "D:\\def"), "blank");
                Equal("C:\\Out\\Pdf", ExportPlanner.ResolveFolder("C:\\Out\\Pdf\\", "D:\\def"), "trailing slash removed");
                Equal("\\\\server\\share\\x", ExportPlanner.ResolveFolder("\\\\server\\share\\x", "D:\\def"), "UNC accepted");
                Throws<RpcException>(() => ExportPlanner.ResolveFolder("Exports\\today", "D:\\def"));
                Throws<RpcException>(() => ExportPlanner.ResolveFolder("C:\\Out\\..\\Windows", "D:\\def"));
                Throws<RpcException>(() => ExportPlanner.ResolveFolder("\\\\?\\C:\\x", "D:\\def"));
                Throws<RpcException>(() => ExportPlanner.ResolveFolder("C:\\a|b", "D:\\def"));
            });

            Add("export: planning marks existing files and refuses names that differ only by case", () =>
            {
                string dir = TempDir();
                try
                {
                    File.WriteAllText(Path.Combine(dir, "a.pdf"), "x");
                    ExportFilePlan plan = ExportPlanner.Plan(dir, new[] { "a.pdf", "b.pdf" }, File.Exists);
                    Equal(2, plan.Files.Count, "two files");
                    True(plan.Files[0].Exists && !plan.Files[1].Exists, "a exists, b is new");
                    Equal(1, plan.OverwriteCount, "overwrite count");
                    Throws<RpcException>(() => ExportPlanner.Plan(dir, new[] { "a.pdf", "A.PDF" }, File.Exists));
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("export_nwc: an existing file that is held open stops the export before it starts", () =>
            {
                string dir = TempDir();
                try
                {
                    string path = Path.Combine(dir, "a.nwc");
                    File.WriteAllText(path, "old");
                    ExportFilePlan plan = ExportPlanner.Plan(dir, new[] { "a.nwc" }, File.Exists);
                    True(ExportPlanner.CheckNwcWritable(plan) == null, "free");
                    Equal("old", File.ReadAllText(path), "the check changes nothing");
                    using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        string why = ExportPlanner.CheckNwcWritable(plan);
                        True(why != null && why.Contains("open in Navisworks") && why.Contains("Close NWC/NWD files on load") && why.Contains("restart Navisworks once"), why);
                    }
                    True(ExportPlanner.CheckNwcWritable(ExportPlanner.Plan(dir, new[] { "new.nwc" }, File.Exists)) == null, "a new file");
                    File.Delete(path);
                    True(ExportPlanner.CheckNwcWritable(plan) == null, "gone meanwhile");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("export: new files never need the overwrite gate", () =>
            {
                ExportFilePlan plan = ExportPlanner.Plan("C:\\Out", new[] { "a.pdf" }, p => false);
                True(ExportPlanner.CheckOverwrite(plan, false, false, "settings.json") == null, "no overwrite, gate off, flag off");
                True(ExportPlanner.CheckOverwrite(plan, true, false, "settings.json") == null, "flag on without any existing file");
            });

            Add("export: overwriting needs the overwrite flag AND the allowExportOverwrite gate", () =>
            {
                ExportFilePlan plan = ExportPlanner.Plan("C:\\Out", new[] { "a.pdf", "b.pdf" }, p => p.EndsWith("a.pdf"));
                string noFlag = ExportPlanner.CheckOverwrite(plan, false, true, "C:\\s\\settings.json");
                True(noFlag != null && noFlag.Contains("overwrite=true") && noFlag.Contains("nothing was written"), "flag missing: " + noFlag);
                string noGate = ExportPlanner.CheckOverwrite(plan, true, false, "C:\\s\\settings.json");
                True(noGate != null && noGate.Contains("turn on " + Switches.ExportOverwrite + " in BIMRadar \u2192 MCP Settings"), "gate off names the setting and says to turn it on, no file path: " + noGate);
                True(ExportPlanner.CheckOverwrite(plan, true, true, "C:\\s\\settings.json") == null, "flag and gate: allowed");
                True(noFlag.Contains("a.pdf") && !noFlag.Contains("b.pdf"), "lists only the files that exist");
            });

            Add("export: the overwrite message lists at most five files and counts the rest", () =>
            {
                var names = Enumerable.Range(1, 9).Select(i => "f" + i + ".pdf").ToArray();
                ExportFilePlan plan = ExportPlanner.Plan("C:\\Out", names, p => true);
                Equal(9, plan.OverwriteCount, "all exist");
                string msg = ExportPlanner.CheckOverwrite(plan, false, true, "s.json");
                True(msg.Contains("9 existing") && msg.Contains("4 more"), msg);
            });

            Add("export: files written are found by comparing size and time before and after", () =>
            {
                var before = new Dictionary<string, KeyValuePair<long, long>>
                {
                    { "C:\\o\\old.pdf", new KeyValuePair<long, long>(10, 100) },
                    { "C:\\o\\replaced.pdf", new KeyValuePair<long, long>(10, 100) }
                };
                var after = new Dictionary<string, KeyValuePair<long, long>>
                {
                    { "C:\\o\\old.pdf", new KeyValuePair<long, long>(10, 100) },
                    { "C:\\o\\replaced.pdf", new KeyValuePair<long, long>(12, 200) },
                    { "C:\\o\\new.pdf", new KeyValuePair<long, long>(5, 300) }
                };
                List<string> changed = ExportPlanner.ChangedFiles(before, after);
                Equal(2, changed.Count, "two files written");
                Equal("C:\\o\\new.pdf", changed[0], "sorted");
                Equal("C:\\o\\replaced.pdf", changed[1], "replaced file counted");
            });
        }
    }
}
