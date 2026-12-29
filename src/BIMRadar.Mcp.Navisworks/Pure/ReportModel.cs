using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The triangles of one element, each corner stored once. Coordinates in metres from the model's origin.</summary>
    public sealed class ShapePart
    {
        public string Name;
        /// <summary>For showing and hiding in the 3D view; null when not known.</summary>
        public string File, Level, Category;
        public readonly List<double> Points = new List<double>();
        public readonly List<int> Corners = new List<int>();
        private Dictionary<long, List<int>> _at = new Dictionary<long, List<int>>();

        public int Triangles { get { return Corners.Count / 3; } }

        /// <summary>Corners closer than this are one: a tenth of a millimetre.</summary>
        private const double Same = 1e-4;

        public void Add(double[] a, double[] b, double[] c)
        {
            int i = Corner(a), j = Corner(b), k = Corner(c);
            if (i == j || j == k || i == k) { return; } // nothing to see
            Corners.Add(i);
            Corners.Add(j);
            Corners.Add(k);
        }

        private int Corner(double[] p)
        {
            foreach (double v in p) { if (double.IsNaN(v) || double.IsInfinity(v)) { throw new InvalidOperationException("a shape has a corner without a place."); } }
            long x = (long)Math.Round(p[0] / Same), y = (long)Math.Round(p[1] / Same), z = (long)Math.Round(p[2] / Same);
            long key = unchecked(x * 73856093L ^ y * 19349663L ^ z * 83492791L);
            List<int> near;
            if (!_at.TryGetValue(key, out near)) { _at[key] = near = new List<int>(1); }
            foreach (int n in near)
            {
                if (Math.Abs(Points[3 * n] - p[0]) <= Same && Math.Abs(Points[3 * n + 1] - p[1]) <= Same && Math.Abs(Points[3 * n + 2] - p[2]) <= Same) { return n; }
            }
            int made = Points.Count / 3;
            near.Add(made);
            Points.AddRange(p);
            return made;
        }

        /// <summary>No more triangles will come: gives the memory for finding equal corners back.</summary>
        public void Close() { _at = null; }
    }

    /// <summary>The 3D model of a report. The first <see cref="Clashing"/> parts belong to clashes, the others lie around them.</summary>
    public sealed class ReportModel
    {
        public readonly List<ShapePart> Parts = new List<ShapePart>();
        public int Clashing;
        /// <summary>Where the zero point of the parts is in the document, in metres.</summary>
        public double[] Origin;
        public int Triangles;

        /// <summary>
        /// A binary glTF 2.0 file, readable by other viewers too: a node per part. Corners are 16-bit steps within the box
        /// of the part (KHR_mesh_quantization): about 1 mm on a part of 60 m. No normals: the viewer works them out.
        /// </summary>
        public byte[] Glb()
        {
            var bytes = new MemoryStream();
            var write = new BinaryWriter(bytes);
            var views = new List<object>();
            var accessors = new List<object>();
            var meshes = new List<object>();
            var nodes = new List<object>();
            var children = new List<object>();
            foreach (ShapePart part in Parts)
            {
                int count = part.Points.Count / 3;
                double[] min = { double.MaxValue, double.MaxValue, double.MaxValue }, max = { double.MinValue, double.MinValue, double.MinValue };
                for (int i = 0; i < part.Points.Count; i++)
                {
                    min[i % 3] = Math.Min(min[i % 3], part.Points[i]);
                    max[i % 3] = Math.Max(max[i % 3], part.Points[i]);
                }
                var middle = new List<object>();
                var half = new List<object>();
                var low = new long[] { 32767, 32767, 32767 };
                var high = new long[] { -32767, -32767, -32767 };
                var steps = new double[6];
                for (int k = 0; k < 3; k++)
                {
                    steps[k] = (min[k] + max[k]) / 2;
                    steps[k + 3] = Math.Max((max[k] - min[k]) / 2, 1e-6);
                    middle.Add(steps[k]);
                    half.Add(steps[k + 3]);
                }
                int from = (int)bytes.Length;
                for (int i = 0; i < count; i++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var v = (short)Math.Max(-32767, Math.Min(32767, Math.Round((part.Points[3 * i + k] - steps[k]) / steps[k + 3] * 32767)));
                        low[k] = Math.Min(low[k], v);
                        high[k] = Math.Max(high[k], v);
                        write.Write(v);
                    }
                    write.Write((short)0); // the format wants steps of four bytes
                }
                write.Flush();
                views.Add(View(from, (int)bytes.Length - from, 34962, 8));
                accessors.Add(new Dictionary<string, object>
                {
                    { "bufferView", views.Count - 1 }, { "componentType", 5122 }, { "normalized", true }, { "count", count }, { "type", "VEC3" },
                    { "min", new List<object> { low[0], low[1], low[2] } }, { "max", new List<object> { high[0], high[1], high[2] } }
                });
                from = (int)bytes.Length;
                bool small = count < 65535;
                foreach (int corner in part.Corners)
                {
                    if (small) { write.Write((ushort)corner); } else { write.Write((uint)corner); }
                }
                write.Flush();
                int length = (int)bytes.Length - from;
                while (bytes.Length % 4 != 0) { write.Write((byte)0); write.Flush(); }
                views.Add(View(from, length, 34963, 0));
                accessors.Add(new Dictionary<string, object>
                {
                    { "bufferView", views.Count - 1 }, { "componentType", small ? 5123 : 5125 }, { "count", part.Corners.Count }, { "type", "SCALAR" }
                });
                meshes.Add(new Dictionary<string, object>
                {
                    { "primitives", new List<object> { new Dictionary<string, object>
                        {
                            { "attributes", new Dictionary<string, object> { { "POSITION", accessors.Count - 2 } } }, { "indices", accessors.Count - 1 }, { "material", 0 }
                        } } }
                });
                nodes.Add(new Dictionary<string, object> { { "mesh", meshes.Count - 1 }, { "name", part.Name ?? "" }, { "translation", middle }, { "scale", half },
                    { "extras", new Dictionary<string, object> { { "f", part.File ?? "" }, { "l", part.Level ?? "" }, { "c", part.Category ?? "" } } } });
                children.Add(nodes.Count - 1);
            }
            // glTF is Y up, a building Z up.
            nodes.Add(new Dictionary<string, object> { { "children", children }, { "rotation", new List<object> { -Math.Sqrt(0.5), 0.0, 0.0, Math.Sqrt(0.5) } } });
            var root = new Dictionary<string, object>
            {
                { "asset", new Dictionary<string, object> { { "version", "2.0" }, { "generator", "BIMRadar" } } },
                { "extensionsUsed", new List<object> { "KHR_mesh_quantization" } }, { "extensionsRequired", new List<object> { "KHR_mesh_quantization" } },
                { "scene", 0 }, { "scenes", new List<object> { new Dictionary<string, object> { { "nodes", new List<object> { nodes.Count - 1 } } } } },
                { "nodes", nodes }, { "meshes", meshes }, { "accessors", accessors }, { "bufferViews", views },
                { "materials", new List<object> { new Dictionary<string, object> { { "doubleSided", true } } } },
                { "buffers", new List<object> { new Dictionary<string, object> { { "byteLength", bytes.Length } } } }
            };
            byte[] json = Encoding.UTF8.GetBytes(Json.Serialize(root));
            int fill = (4 - json.Length % 4) % 4;
            var file = new MemoryStream();
            var w = new BinaryWriter(file);
            w.Write(0x46546C67u);
            w.Write(2u);
            w.Write((uint)(12 + 8 + json.Length + fill + 8 + bytes.Length));
            w.Write((uint)(json.Length + fill));
            w.Write(0x4E4F534Au);
            w.Write(json);
            for (int i = 0; i < fill; i++) { w.Write((byte)' '); }
            w.Write((uint)bytes.Length);
            w.Write(0x004E4942u);
            w.Flush();
            bytes.WriteTo(file);
            return file.ToArray();
        }

        private static object View(int from, int length, int target, int stride)
        {
            var view = new Dictionary<string, object> { { "buffer", 0 }, { "byteOffset", from }, { "byteLength", length }, { "target", target } };
            if (stride > 0) { view["byteStride"] = stride; }
            return view;
        }

        /// <summary>As it is put into the page: gzip, which every present browser can open.</summary>
        public static byte[] Pack(byte[] glb)
        {
            using (var packed = new MemoryStream())
            {
                using (var zip = new GZipStream(packed, CompressionLevel.Optimal, true)) { zip.Write(glb, 0, glb.Length); }
                return packed.ToArray();
            }
        }
    }

    /// <summary>The shapes of the host. Main thread only.</summary>
    public interface IShapeSource<T> where T : class
    {
        /// <summary>Every triangle of the item and what is below it: three corners of x, y, z in document units.</summary>
        void Read(T item, Action<double[], double[], double[]> triangle);
        /// <summary>The box around the item in document units: min x, y, z, max x, y, z. Null when it has no shape.</summary>
        double[] Box(T item);
    }

    /// <summary>
    /// Collects the 3D model of a report, one item at a time so that the caller can give the main thread back. First the
    /// clashing elements, each once, in the order of the pictures; then what lies near the clash points. A limit or a
    /// failure leaves a smaller model and is said, never an error.
    /// </summary>
    public sealed class ReportModelRun<T> where T : class
    {
        public const int MaxTriangles = 3000000, MaxAround = 6000;
        private const int FailuresInARow = 5;
        /// <summary>What is within this distance of a clash point is shown around it.</summary>
        public const double AroundM = 2.5;

        private readonly ClashReportBuilder<T> _builder;
        private readonly Report _report;
        private readonly INavisModel<T> _tree;
        private readonly IShapeSource<T> _shapes;
        private readonly double _metres;
        private readonly int _maxTriangles;
        private readonly List<KeyValuePair<int, bool>> _sides = new List<KeyValuePair<int, bool>>();
        private readonly Dictionary<string, int> _byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<T> _clashing = new HashSet<T>();
        private readonly Stack<T> _walk = new Stack<T>();
        private readonly List<double[]> _near = new List<double[]>();
        private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
        private int _next, _failed, _inARow, _around;
        private bool _walking, _finished;
        private string _why, _error;

        public readonly ReportModel Model = new ReportModel();
        public bool Finished { get { return _finished; } }

        public ReportModelRun(ClashReportBuilder<T> builder, INavisModel<T> tree, IShapeSource<T> shapes, double millimetresPerUnit, int maxTriangles = MaxTriangles)
        {
            _builder = builder;
            _report = builder.Report;
            _tree = tree;
            _shapes = shapes;
            _metres = millimetresPerUnit / 1000;
            _maxTriangles = maxTriangles;
            foreach (int row in ReportOrder.Of(_report))
            {
                _sides.Add(new KeyValuePair<int, bool>(row, true));
                _sides.Add(new KeyValuePair<int, bool>(row, false));
            }
        }

        /// <summary>For the window.</summary>
        public string Progress
        {
            get
            {
                return _walking ? "3D model: what is around the clashes, " + N(_around) + " parts" : "3D model: clash " + N(Math.Min(_next / 2 + 1, _report.Rows.Count)) + " of " + N(_report.Rows.Count);
            }
        }

        public void Step(Func<bool> keepGoing)
        {
            while (!_finished)
            {
                if (_why != null) { Finish(); return; }
                if (_next < _sides.Count) { Clashing(_sides[_next++]); }
                else if (!_walking) { StartWalk(); }
                else if (_walk.Count > 0) { Around(_walk.Pop()); }
                else { Finish(); return; }
                if (!keepGoing()) { return; }
            }
        }

        public void StopEarly(string why) { if (!_finished && _why == null) { _why = why; } }

        private void Clashing(KeyValuePair<int, bool> side)
        {
            ReportRow row = _report.Rows[side.Key];
            T item = _builder.ItemOf(side.Key, side.Value);
            if (item == null) { return; }
            string key = side.Value ? row.Key1 : row.Key2;
            int part;
            if (key == null || !_byKey.TryGetValue(key, out part))
            {
                part = Take(item, side.Value ? row.Item1 : row.Item2);
                // Failed ones too: not tried again for every clash.
                if (key != null) { _byKey[key] = part; }
                _clashing.Add(item);
            }
            if (side.Value) { row.Part1 = part; } else { row.Part2 = part; }
        }

        /// <returns>The number of the new part, or -1.</returns>
        private int Take(T item, string name)
        {
            var part = new ShapePart { Name = name };
            try
            {
                _shapes.Read(item, (a, b, c) => part.Add(Place(a), Place(b), Place(c)));
                _inARow = 0;
            }
            catch (Exception ex)
            {
                _failed++;
                _error = _error ?? ex.Message;
                if (++_inARow >= FailuresInARow) { _why = "Shapes could not be read: " + ex.Message; }
                return -1;
            }
            part.Close();
            if (part.Triangles == 0) { return -1; }
            Describe(item, part);
            Model.Parts.Add(part);
            Model.Triangles += part.Triangles;
            if (Model.Triangles >= _maxTriangles) { _why = "It stops at " + N(_maxTriangles) + " triangles, so that the page stays usable; the most important clashes come first."; }
            return Model.Parts.Count - 1;
        }

        private ElementResolver<T> _resolver;

        private void Describe(T item, ShapePart part)
        {
            try
            {
                var model = _tree as INavisModel<T>;
                if (model == null) { return; }
                _resolver = _resolver ?? new ElementResolver<T>(model, new ItemLocator<T>(model, new PathCache()));
                ElementInfo<T> info = _resolver.Resolve(item);
                part.File = info.SourceFile;
                part.Category = info.Category;
                part.Level = ClashGrouping.FromItem(model, item, ClashGrouping.LevelRules);
            }
            catch (Exception) { } // it is shown, only not in a list
        }

        private double[] Place(double[] p)
        {
            double[] m = { p[0] * _metres, p[1] * _metres, p[2] * _metres };
            // The first corner is the zero point: a building can lie many kilometres from the document's.
            if (Model.Origin == null) { Model.Origin = new[] { Math.Round(m[0]), Math.Round(m[1]), Math.Round(m[2]) }; }
            for (int k = 0; k < 3; k++) { m[k] -= Model.Origin[k]; }
            return m;
        }

        private void StartWalk()
        {
            _walking = true;
            Model.Clashing = Model.Parts.Count;
            if (Model.Clashing == 0) { return; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ReportRow row in _report.Rows)
            {
                double[] at = PointM(row);
                if (at == null || row.Part1 < 0 && row.Part2 < 0) { continue; }
                // Clashes within half a metre have the same surroundings.
                if (!seen.Add(Math.Round(at[0] * 2) + "|" + Math.Round(at[1] * 2) + "|" + Math.Round(at[2] * 2))) { continue; }
                var box = new double[6];
                for (int k = 0; k < 3; k++)
                {
                    box[k] = (at[k] - AroundM) / _metres;
                    box[k + 3] = (at[k] + AroundM) / _metres;
                }
                _near.Add(box);
            }
            foreach (T root in _tree.Roots) { _walk.Push(root); }
        }

        private void Around(T item)
        {
            if (_clashing.Contains(item)) { return; }
            double[] box;
            try { box = _shapes.Box(item); }
            catch (Exception ex) { _failed++; _error = _error ?? ex.Message; return; }
            if (box == null || !_near.Exists(n => Meet(n, box))) { return; }
            var below = new List<T>(_tree.Children(item));
            if (below.Count > 0) { foreach (T child in below) { _walk.Push(child); } return; }
            if (Take(item, null) < 0) { return; }
            if (++_around >= MaxAround && _why == null) { _why = "Around the clashes, only " + N(MaxAround) + " parts are shown."; }
        }

        private static bool Meet(double[] a, double[] b)
        {
            for (int k = 0; k < 3; k++) { if (a[k] > b[k + 3] || b[k] > a[k + 3]) { return false; } }
            return true;
        }

        /// <summary>The clash point in metres in the document, or null.</summary>
        internal static double[] PointM(ReportRow row)
        {
            var p = new double[3];
            string[] texts = { row.X, row.Y, row.Z };
            for (int k = 0; k < 3; k++)
            {
                if (!double.TryParse(texts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out p[k])) { return null; }
                p[k] /= 1000;
            }
            return p;
        }

        private void Finish()
        {
            _finished = true;
            if (!_walking) { Model.Clashing = Model.Parts.Count; }
            int with = 0;
            foreach (ReportRow row in _report.Rows) { if (row.Part1 >= 0 || row.Part2 >= 0) { with++; } }
            string note = "3D model: " + N(with) + " of " + N(_report.Rows.Count) + " clashes";
            if (Model.Parts.Count > 0)
            {
                byte[] packed = ReportModel.Pack(Model.Glb());
                _report.Model = Model;
                _report.ModelBytes = packed;
                note += ", " + N(Model.Clashing) + " clashing elements, " + N(Model.Parts.Count - Model.Clashing) + " parts around them, " + N(Model.Triangles) + " triangles, "
                    + (packed.Length * 4L / 3 / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB, made in " + (_watch.ElapsedMilliseconds / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " s";
            }
            note += ".";
            if (_why != null) { note += " " + _why; }
            else if (_failed > 0) { note += " " + N(_failed) + " shapes could not be read: " + _error; }
            _report.ModelNote = note;
        }

        private static string N(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
    }
}
