using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>A cube of one unit per item, at a place given by name; no shape for the others.</summary>
        private sealed class FakeShapes : IShapeSource<Node>
        {
            public readonly Dictionary<Node, double[]> At = new Dictionary<Node, double[]>();
            public readonly List<Node> Asked = new List<Node>();
            public bool Fail;

            public double[] Box(Node item)
            {
                List<double[]> all = item.Kids.Select(Box).Where(b => b != null).ToList();
                double[] p;
                if (At.TryGetValue(item, out p)) { all.Add(new[] { p[0], p[1], p[2], p[0] + 1, p[1] + 1, p[2] + 1 }); }
                return all.Count == 0 ? null : Enumerable.Range(0, 6).Select(k => k < 3 ? all.Min(b => b[k]) : all.Max(b => b[k])).ToArray();
            }

            public void Read(Node item, Action<double[], double[], double[]> triangle)
            {
                Asked.Add(item);
                if (Fail) { throw new InvalidOperationException("no shapes"); }
                double[] p;
                if (!At.TryGetValue(item, out p)) { return; }
                triangle(p, new[] { p[0] + 1, p[1], p[2] }, new[] { p[0], p[1] + 1, p[2] });
                triangle(new[] { p[0] + 1, p[1], p[2] }, new[] { p[0], p[1] + 1, p[2] }, new[] { p[0] + 1, p[1] + 1, p[2] + 1 });
                triangle(p, p, new[] { p[0], p[1] + 1, p[2] }); // no area
            }
        }

        private static void RegisterReportModel()
        {
            Add("shape callback: hands the corners of a triangle on and ignores the rest", () =>
            {
                FakeSink.Seen = "";
                var made = (IFakeShapes)ShapeCallback.Create(typeof(IFakeShapes), "Triangle", "coord", typeof(FakeSink).GetMethod("Triangle"));
                var corners = new[] { 1, 2, 3 }.Select(v => new FakeCorner { Value = v }).ToArray();
                made.Triangle(corners[0], corners[1], corners[2]);
                made.Line(corners[0], corners[1]);
                made.SnapPoint(corners[0]);
                Equal(0, made.Count(2), "nothing");
                made.Triangle(corners[2], corners[1], corners[0]);
                Equal("123;321;", FakeSink.Seen, "seen");
                Throws<MissingMemberException>(() => ShapeCallback.Create(typeof(IFakeShapes), "Triangle", "place", typeof(FakeSink).GetMethod("Triangle")));
            });

            Add("report model: a glTF file with every corner in its place", () =>
            {
                var part = new ShapePart { Name = "\u00C4 <b>" };
                part.Add(new[] { 10.0, 20, 30 }, new[] { 14.0, 20, 30 }, new[] { 10.0, 26, 30 });
                part.Add(new[] { 14.0, 20, 30 }, new[] { 10.0, 26, 30 }, new[] { 14.0, 26, 30.00001 });
                part.Add(new[] { 14.0, 20, 30 }, new[] { 14.0, 20, 30 }, new[] { 10.0, 26, 30 });
                Equal("2,4", part.Triangles + "," + part.Points.Count / 3, "equal corners once, no triangle without area");
                var model = new ReportModel();
                model.Parts.Add(part);
                byte[] glb = model.Glb();
                Equal(glb.Length, BitConverter.ToInt32(glb, 8), "length");
                int size = BitConverter.ToInt32(glb, 12), from = 20 + size + 8;
                Equal("0,0", glb.Length % 4 + "," + size % 4, "steps of four");
                var root = (Dictionary<string, object>)Json.Parse(Encoding.UTF8.GetString(glb, 20, size));
                var node = (Dictionary<string, object>)((List<object>)root["nodes"])[0];
                double[] move = ((List<object>)node["translation"]).Select(Convert.ToDouble).ToArray(), half = ((List<object>)node["scale"]).Select(Convert.ToDouble).ToArray();
                for (int i = 0; i < 4; i++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        double v = Math.Max(BitConverter.ToInt16(glb, from + 8 * i + 2 * k) / 32767.0, -1) * half[k] + move[k];
                        True(Math.Abs(v - part.Points[3 * i + k]) < 0.0002, "corner " + i + " " + v);
                    }
                }
                Equal("0,1,2,1,2,3", string.Join(",", Enumerable.Range(0, 6).Select(i => BitConverter.ToUInt16(glb, from + 32 + 2 * i))), "triangles");
                using (var zip = new GZipStream(new MemoryStream(ReportModel.Pack(glb)), CompressionMode.Decompress))
                using (var back = new MemoryStream()) { zip.CopyTo(back); True(back.ToArray().SequenceEqual(glb), "packed"); }
                Throws<InvalidOperationException>(() => new ShapePart().Add(new[] { double.NaN, 0, 0 }, new[] { 1.0, 0, 0 }, new[] { 0, 1.0, 0 }));
            });

            Add("report model: each clashing element once, then what is near the clash points, in the page", () =>
            {
                FakeModel m;
                FakeShapes shapes;
                ClashReportBuilder<Node> builder = ModelReport(out m, out shapes);
                Node near = m.RootList[0].Add("Near"), group = m.RootList[0].Add("Far group"), far = group.Add("Far");
                shapes.At[near] = new[] { 1002.0, 2, 0 };
                shapes.At[far] = new[] { 1100.0, 0, 0 };
                var run = new ReportModelRun<Node>(builder, m, shapes, 304.8);
                int steps = 0;
                while (!run.Finished) { run.Step(() => false); True(++steps < 200, "ends"); }
                Report report = builder.Report;
                Equal(shapes.Asked.Count, shapes.Asked.Distinct().Count(), "nothing is read twice");
                True(shapes.Asked.Contains(near) && !shapes.Asked.Contains(far), "only what is near: " + string.Join(",", shapes.Asked.Select(x => x.Name)) + " at " + builder.Report.Rows[0].X);
                Equal(report.Model.Clashing + 1, report.Model.Parts.Count, "one part around");
                ReportRow row = report.Rows.First(r => r.Part1 >= 0);
                var page = PageData(ClashReport.Html(report));
                var data = (Dictionary<string, object>)((List<object>)page["rows"])[report.Rows.IndexOf(row)];
                Equal(row.Part1 + "," + row.Part2, string.Join(",", (List<object>)data["m"]), "parts");
                True(((List<object>)data["at"]).All(v => Math.Abs(Convert.ToDouble(v)) < 50), "the point is near the zero point of the model");
                True(ClashReport.Html(report).Contains("id=\"glb\">" + Convert.ToBase64String(report.ModelBytes) + "<"), "file in the page");
                True(report.ModelNote.Contains("clashing elements, 1 parts around them"), report.ModelNote);
            });

            Add("report model: a failure or a limit leaves the report, and says so", () =>
            {
                FakeModel m;
                FakeShapes shapes;
                ClashReportBuilder<Node> builder = ModelReport(out m, out shapes);
                shapes.Fail = true;
                var run = new ReportModelRun<Node>(builder, m, shapes, 304.8);
                while (!run.Finished) { run.Step(() => true); }
                True(builder.Report.Model == null && builder.Report.ModelNote.Contains("no shapes"), builder.Report.ModelNote);
                True(ClashReport.Html(builder.Report).Contains("id=\"glb\"></script>"), "a page without it");

                builder = ModelReport(out m, out shapes);
                run = new ReportModelRun<Node>(builder, m, shapes, 304.8, 2);
                while (!run.Finished) { run.Step(() => true); }
                Equal(1, builder.Report.Model.Parts.Count, "limit");
                True(builder.Report.ModelNote.Contains("stops at 2 triangles"), builder.Report.ModelNote);
            });
        }

        /// <summary>The clashes of the picture tests, with a shape for every clashing element, one kilometre away.</summary>
        private static ClashReportBuilder<Node> ModelReport(out FakeModel m, out FakeShapes shapes)
        {
            FakeClashStore store = PictureClashes(out m);
            int n = 0;
            foreach (var c in store.Clashes.Values.SelectMany(x => x)) { c.Details.Center = new[] { 1000.5 + n++ % 2, 0.5, 0.5 }; }
            ClashReportBuilder<Node> builder = ReportBuilder(store, m, null, CA(), 100);
            builder.Read(() => true);
            shapes = new FakeShapes();
            for (int i = 0; i < builder.Report.Rows.Count; i++)
            {
                foreach (bool first in new[] { true, false })
                {
                    Node item = builder.ItemOf(i, first);
                    if (item != null && !shapes.At.ContainsKey(item)) { shapes.At[item] = new[] { 1000.0 + shapes.At.Count, 0, 0 }; }
                }
            }
            return builder;
        }
    }

    // What the COM library of Navisworks has: public because generated code uses them.
    public interface IFakeCorner { object coord { get; } }
    public interface IFakeBase { void SnapPoint(IFakeCorner a); }
    public interface IFakeShapes : IFakeBase { void Triangle(IFakeCorner a, IFakeCorner b, IFakeCorner c); void Line(IFakeCorner a, IFakeCorner b); int Count(double x); }
    public sealed class FakeCorner : IFakeCorner { public object Value; public object coord { get { return Value; } } }
    public static class FakeSink
    {
        public static string Seen;
        public static void Triangle(object a, object b, object c) { Seen += a + "" + b + c + ";"; }
    }
}
