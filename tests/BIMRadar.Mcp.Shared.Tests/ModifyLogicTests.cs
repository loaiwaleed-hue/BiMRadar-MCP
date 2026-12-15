using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static Dictionary<string, object> V(params object[] kv) { return Args(kv); }

        private static bool Near(double a, double b) { return Math.Abs(a - b) < 1e-6; }

        private static void RegisterModifyLogic()
        {
            // ---------------------------------------------------------------- mm vectors, angles, counts
            Add("modify: vector parses mm, missing axes are 0", () =>
            {
                Vec3 v = MmArgs.Parse(V("x", 1000L, "z", 2.5), "vector_mm", true);
                True(Near(v.X, 1000) && Near(v.Y, 0) && Near(v.Z, 2.5), "x, y, z");
            });

            Add("modify: vector refuses non-objects, empty, unknown keys, text, NaN, absurd size, and zero when a move is meant", () =>
            {
                Throws<RpcException>(() => MmArgs.Parse("1000", "v", true));
                Throws<RpcException>(() => MmArgs.Parse(V(), "v", true));
                Throws<RpcException>(() => MmArgs.Parse(V("w", 1L), "v", true));
                Throws<RpcException>(() => MmArgs.Parse(V("x", "10"), "v", true));
                Throws<RpcException>(() => MmArgs.Parse(V("x", double.NaN), "v", true));
                var big = Throws<RpcException>(() => MmArgs.Parse(V("x", 5e9), "v", true));
                True(big.Message.Contains("millimetres"), "unit hint");
                Throws<RpcException>(() => MmArgs.Parse(V("x", 0L, "y", 0L), "v", true));
                True(MmArgs.Parse(V("x", 0L), "p", false).IsZero, "a zero point is fine when not a move");
            });

            Add("modify: angle in degrees: sign kept, zero / full turn / too big / text refused", () =>
            {
                True(Near(MmArgs.AngleDegrees(90L, "a"), 90), "90");
                True(Near(MmArgs.AngleDegrees(-45.5, "a"), -45.5), "-45.5");
                Throws<RpcException>(() => MmArgs.AngleDegrees(0L, "a"));
                Throws<RpcException>(() => MmArgs.AngleDegrees(360L, "a"));
                Throws<RpcException>(() => MmArgs.AngleDegrees(-360L, "a"));
                Throws<RpcException>(() => MmArgs.AngleDegrees(361L, "a"));
                Throws<RpcException>(() => MmArgs.AngleDegrees("90", "a"));
                Throws<RpcException>(() => MmArgs.AngleDegrees(null, "a"));
            });

            Add("modify: whole numbers accept 3 and 3.0, refuse 2.5, out of range and text", () =>
            {
                Equal(3, MmArgs.Whole(3L, "n", 1, 50), "long");
                Equal(3, MmArgs.Whole(3.0, "n", 1, 50), "double");
                Throws<RpcException>(() => MmArgs.Whole(2.5, "n", 1, 50));
                Throws<RpcException>(() => MmArgs.Whole(51L, "n", 1, 50));
                Throws<RpcException>(() => MmArgs.Whole(0L, "n", 1, 50));
                Throws<RpcException>(() => MmArgs.Whole("3", "n", 1, 50));
            });

            Add("modify: copy total is bounded (elements x copies)", () =>
            {
                CopyMath.CheckTotal(20, 50);          // exactly 1000
                var ex = Throws<RpcException>(() => CopyMath.CheckTotal(21, 50));
                True(ex.Message.Contains("1050") && ex.Message.Contains("1000"), "numbers in message");
                True(Near(CopyMath.OffsetOfCopy(new Vec3(100, 0, 50), 3).X, 300), "k times the step");
                True(Near(CopyMath.OffsetOfCopy(new Vec3(100, 0, 50), 3).Z, 150), "z too");
            });

            // ---------------------------------------------------------------- plan geometry
            Add("rotate: 90 degrees counter-clockwise about the origin sends +x to +y", () =>
            {
                Vec3 p = PlanGeometry.Rotate(new Vec3(1000, 0, 7), 0, 0, 90);
                True(Near(p.X, 0) && Near(p.Y, 1000) && Near(p.Z, 7), "(0,1000,7)");
            });

            Add("rotate: about another centre; negative angle is clockwise; full circle in 4 steps returns the point", () =>
            {
                Vec3 p = PlanGeometry.Rotate(new Vec3(2000, 1000, 0), 1000, 1000, 90);
                True(Near(p.X, 1000) && Near(p.Y, 2000), "quarter turn about (1000,1000)");
                Vec3 q = PlanGeometry.Rotate(new Vec3(1000, 0, 0), 0, 0, -90);
                True(Near(q.X, 0) && Near(q.Y, -1000), "clockwise");
                Vec3 r = new Vec3(1234, -567, 0);
                for (int i = 0; i < 4; i++) { r = PlanGeometry.Rotate(r, 300, 400, 90); }
                True(Near(r.X, 1234) && Near(r.Y, -567), "four quarter turns");
            });

            Add("rotate: the centre point itself does not move", () =>
            {
                Vec3 p = PlanGeometry.Rotate(new Vec3(500, 800, 0), 500, 800, 33);
                True(Near(p.X, 500) && Near(p.Y, 800), "fixed point");
            });

            Add("mirror: across the y axis and across a diagonal; mirroring twice is the identity", () =>
            {
                Vec3 a = PlanGeometry.Mirror(new Vec3(300, 100, 5), new Vec3(0, 0, 0), new Vec3(0, 1000, 0));
                True(Near(a.X, -300) && Near(a.Y, 100) && Near(a.Z, 5), "x flips");
                Vec3 b = PlanGeometry.Mirror(new Vec3(1000, 0, 0), new Vec3(0, 0, 0), new Vec3(1, 1, 0));
                True(Near(b.X, 0) && Near(b.Y, 1000), "diagonal swaps x and y");
                Vec3 c = new Vec3(777, -123, 0);
                Vec3 d = PlanGeometry.Mirror(PlanGeometry.Mirror(c, new Vec3(10, 20, 0), new Vec3(500, 90, 0)), new Vec3(10, 20, 0), new Vec3(500, 90, 0));
                True(Near(c.X, d.X) && Near(c.Y, d.Y), "involution");
            });

            Add("mirror: a point on the line stays; the direction of the two points does not matter; coincident points are refused", () =>
            {
                Vec3 p1 = new Vec3(0, 0, 0), p2 = new Vec3(1000, 500, 0);
                Vec3 on = PlanGeometry.Mirror(new Vec3(2000, 1000, 0), p1, p2);
                True(Near(on.X, 2000) && Near(on.Y, 1000), "on the line");
                Vec3 m1 = PlanGeometry.Mirror(new Vec3(100, 900, 0), p1, p2);
                Vec3 m2 = PlanGeometry.Mirror(new Vec3(100, 900, 0), p2, p1);
                True(Near(m1.X, m2.X) && Near(m1.Y, m2.Y), "same plane both ways");
                var ex = Throws<RpcException>(() => PlanGeometry.CheckMirrorLine(new Vec3(5, 5, 0), new Vec3(5, 5, 900)));
                True(ex.Message.Contains("same in plan"), "z does not make a line");
                double nx, ny;
                PlanGeometry.MirrorNormal(new Vec3(0, 0, 0), new Vec3(0, 1000, 0), out nx, out ny);
                True(Near(nx, -1) && Near(ny, 0), "normal turned left of the line direction");
            });

            Add("bounding box centre: union of boxes, none gives null", () =>
            {
                var boxes = new List<KeyValuePair<Vec3, Vec3>>
                {
                    new KeyValuePair<Vec3, Vec3>(new Vec3(0, 0, 0), new Vec3(1000, 1000, 3000)),
                    new KeyValuePair<Vec3, Vec3>(new Vec3(2000, -1000, 0), new Vec3(3000, 0, 100))
                };
                Vec3? c = PlanGeometry.CentreOf(boxes);
                True(c.HasValue && Near(c.Value.X, 1500) && Near(c.Value.Y, 0) && Near(c.Value.Z, 1500), "centre of the union");
                True(!PlanGeometry.CentreOf(new List<KeyValuePair<Vec3, Vec3>>()).HasValue, "empty");
            });

            // ---------------------------------------------------------------- names
            Add("names: trimmed; empty, too long, forbidden characters, controls and non-strings refused", () =>
            {
                string problem;
                Equal("Level 1", NameRules.Clean("  Level 1 ", out problem), "trim");
                Equal(null, problem, "no problem");
                Equal("Ground {floor}".Replace("{", "(").Replace("}", ")"), NameRules.Clean("Ground (floor)", out problem), "brackets ( ) are fine");
                foreach (string bad in new[] { "", "   ", "A:B", "A{B", "A}B", "A[B", "A]B", "A|B", "A;B", "A<B", "A>B", "A?B", "A`B", "A~B", "A\\B", "A\nB", new string('x', 251) })
                {
                    Equal(null, NameRules.Clean(bad, out problem), "refused: " + bad.Length + " chars");
                    True(problem != null, "reason for " + bad.Length);
                }
                Equal(null, NameRules.Clean(5L, out problem), "number");
                True(NameRules.Clean(new string('x', 250), out problem) != null, "250 is the limit");
            });

            Add("names: index counts exact repeats and case-only repeats per group", () =>
            {
                var idx = new NameIndex();
                idx.Add("level", "L1"); idx.Add("level", "L2"); idx.Add("level", "L1");
                idx.Add("grid", "L1"); idx.Add("level", "l2");
                Equal(2, idx.Exact("level", "L1"), "L1 twice in level");
                Equal(1, idx.Exact("grid", "L1"), "groups are separate");
                Equal(1, idx.Exact("level", "L2"), "L2 once exactly");
                Equal(2, idx.Folded("level", "L2"), "L2 and l2 fold together");
                Equal(0, idx.Exact("level", "L3"), "unknown");
            });

            // ---------------------------------------------------------------- bulk entries
            Add("bulk: a good list parses, ids kept, values kept, positions numbered", () =>
            {
                var list = new List<object>
                {
                    V("element", 12L, "parameter", "Mark", "value", "A"),
                    V("element", "e3e052f9-0156-11d5-9301-0000863f27ad-0000b1f5", "parameter", " Comments ", "value", 2.5),
                    V("element", 12L, "parameter", "Comments", "value", true)
                };
                List<BulkEntry> e = BulkEntry.ParseList(list);
                Equal(3, e.Count, "three");
                Equal(12L, e[0].Element.ElementId, "first id");
                True(e[1].Element.IsUnique, "second is a UniqueId");
                Equal("Comments", e[1].Parameter, "name trimmed");
                Equal(3, e[2].Index, "numbered from 1");
            });

            Add("bulk: more than 500, empty, not a list, odd entries, names instead of ids, bad values and repeats are refused with the entry number", () =>
            {
                var many = Enumerable.Range(1, 501).Select(i => (object)V("element", (long)i, "parameter", "Mark", "value", "x")).ToList();
                True(Throws<RpcException>(() => BulkEntry.ParseList(many)).Message.Contains("501"), "too many");
                Equal(500, BulkEntry.ParseList(many.Take(500).ToList()).Count, "500 is fine");
                Throws<RpcException>(() => BulkEntry.ParseList(new List<object>()));
                Throws<RpcException>(() => BulkEntry.ParseList("x"));
                Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { 5L }));
                Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "A", "value", 1L, "extra", 1L) }));
                var byName = Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "A", "value", 1L), V("element", "Wall 1", "parameter", "A", "value", 1L) }));
                True(byName.Message.Contains("Entry 2") && byName.Message.Contains("ID"), "entry number and the ID rule");
                Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "", "value", 1L) }));
                Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "A") }));
                Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "A", "value", new List<object>()) }));
                var twice = Throws<RpcException>(() => BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "A", "value", 1L), V("element", 1L, "parameter", "a", "value", 2L) }));
                True(twice.Message.Contains("Entry 2") && twice.Message.Contains("twice"), "same pair twice");
                Equal(2, BulkEntry.ParseList(new List<object> { V("element", 1L, "parameter", "A", "value", 1L), V("element", 1L, "parameter", "B", "value", 2L) }).Count, "same element, two parameters is fine");
            });

            // ---------------------------------------------------------------- delete preview text
            Add("delete summary: groups by category, biggest first, ties by name, long tails folded", () =>
            {
                Equal("3 Doors, 1 Tags", DeleteSummary.ByCategory(new[] { "Doors", "Tags", "Doors", "Doors" }, 8), "order");
                Equal("1 A, 1 B", DeleteSummary.ByCategory(new[] { "B", "A" }, 8), "tie by name");
                Equal("1 (no category)", DeleteSummary.ByCategory(new string[] { null }, 8), "no category");
                Equal("2 A, 1 B and 2 other", DeleteSummary.ByCategory(new[] { "A", "A", "B", "C", "D" }, 2), "folded tail");
                Equal("", DeleteSummary.ByCategory(new string[0], 8), "nothing");
            });

            Add("delete guard: finds the ids Revit deleted that the preview did not show", () =>
            {
                var previewed = new HashSet<long> { 1, 2, 3 };
                Equal(0, DeleteSummary.Unexpected(previewed, new long[] { 3, 2, 1 }).Count, "same set");
                Equal(0, DeleteSummary.Unexpected(previewed, new long[] { 1 }).Count, "fewer is fine");
                var extra = DeleteSummary.Unexpected(previewed, new long[] { 1, 9, 10 });
                True(extra.SequenceEqual(new long[] { 9, 10 }), "the extras");
            });

            Add("modify limits: the numbers the tools and the docs promise", () =>
            {
                Equal(500, ModifyLimits.MaxElements, "elements");
                Equal(500, ModifyLimits.MaxBulkEntries, "bulk");
                Equal(50, ModifyLimits.MaxCopies, "copies");
                Equal(1000, ModifyLimits.MaxNewElements, "new elements");
            });
        }
    }
}
