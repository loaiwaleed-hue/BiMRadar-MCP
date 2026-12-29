using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BIMRadar.Mcp.Navisworks.Pure;
using Autodesk.Navisworks.Api;
using Application = Autodesk.Navisworks.Api.Application;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>
    /// The triangles of items, from the COM side of Navisworks: the .NET API has none. The two assemblies for it come with
    /// Navisworks and are used by name (docs/verification/M22.md). Main thread only.
    /// </summary>
    internal sealed class NavisShapes : IShapeSource<ModelItem>
    {
        private MethodInfo _selection;
        private Type _pathType, _fragmentType, _matrixType, _selectionType, _anyPath;
        private object _callback, _normals;

        private void Prepare()
        {
            if (_callback != null) { return; }
            string folder = Path.GetDirectoryName(typeof(Application).Assembly.Location);
            Assembly bridge = Assembly.LoadFrom(Path.Combine(folder, "Autodesk.Navisworks.ComApi.dll"));
            Assembly com = Assembly.LoadFrom(Path.Combine(folder, "Autodesk.Navisworks.Interop.ComApi.dll"));
            _selection = bridge.GetType("Autodesk.Navisworks.Api.ComApi.ComApiBridge", true).GetMethod("ToInwOpSelection", new[] { typeof(ModelItemCollection) });
            if (_selection == null) { throw new MissingMethodException("ComApiBridge has no method ToInwOpSelection."); }
            Func<string, Type> type = name => com.GetType("Autodesk.Navisworks.Api.Interop.ComApi." + name, true);
            _selectionType = type("InwOpSelection");
            _anyPath = type("InwOaPath");
            _pathType = type("InwOaPath3");
            _fragmentType = type("InwOaFragment3");
            _matrixType = type("InwLTransform3f3");
            _normals = Enum.Parse(type("nwEVertexProperty"), "eNORMAL");
            _callback = ShapeCallback.Create(type("InwSimplePrimitivesCB"), "Triangle", "coord", typeof(ShapeSink).GetMethod("Triangle"));
        }

        public double[] Box(ModelItem item)
        {
            object box = LooseCall.Invoke(item, "BoundingBox");
            if (box == null) { return null; }
            var min = (Point3D)LooseCall.Get(box, "Min");
            var max = (Point3D)LooseCall.Get(box, "Max");
            return min.X > max.X || min.Y > max.Y || min.Z > max.Z ? null : new[] { min.X, min.Y, min.Z, max.X, max.Y, max.Z };
        }

        public void Read(ModelItem item, Action<double[], double[], double[]> triangle)
        {
            Prepare();
            object selection = _selection.Invoke(null, new object[] { NavisFocus.Collection(new[] { item }) });
            foreach (object path in (IEnumerable)Member(_selectionType, selection, "Paths"))
            {
                int[] here = Numbers(_anyPath, path);
                foreach (object fragment in (IEnumerable)Member(_pathType, path, "Fragments"))
                {
                    // Asked for one of several equal objects, Navisworks lists the pieces of all of them.
                    if (!Below(here, Numbers(_anyPath, Member(_fragmentType, fragment, "path")))) { continue; }
                    ShapeSink.Begin(Matrix(Member(_fragmentType, fragment, "GetLocalToWorldMatrix")), triangle);
                    try { Member(_fragmentType, fragment, "GenerateSimplePrimitives", _normals, _callback); }
                    finally { ShapeSink.End(); }
                    ShapeSink.ThrowIfFailed();
                }
            }
        }

        private double[] Matrix(object transform)
        {
            double[] m = ((IEnumerable)Member(_matrixType, transform, "Matrix")).Cast<object>().Select(Convert.ToDouble).ToArray();
            if (m.Length != 16) { throw new InvalidOperationException("a shape has no usable position."); }
            return m;
        }

        private static int[] Numbers(Type type, object path)
        {
            return ((IEnumerable)Member(type, path, "ArrayData")).Cast<object>().Select(Convert.ToInt32).ToArray();
        }

        private static bool Below(int[] path, int[] fragment)
        {
            if (fragment.Length < path.Length) { return false; }
            for (int i = 0; i < path.Length; i++) { if (path[i] != fragment[i]) { return false; } }
            return true;
        }

        private static readonly Dictionary<string, MethodInfo> Known = new Dictionary<string, MethodInfo>();

        /// <summary>A method or a property of a COM interface.</summary>
        private static object Member(Type type, object target, string name, params object[] args)
        {
            MethodInfo method;
            string key = type.Name + "." + name;
            if (!Known.TryGetValue(key, out method))
            {
                foreach (Type t in new[] { type }.Concat(type.GetInterfaces()))
                {
                    PropertyInfo p = t.GetProperty(name);
                    method = t.GetMethod(name) ?? (p == null ? null : p.GetGetMethod());
                    if (method != null) { break; }
                }
                if (method == null) { throw new MissingMethodException(type.Name + " has no " + name + "."); }
                Known[key] = method;
            }
            try { return method.Invoke(target, args); }
            catch (TargetInvocationException ex) { throw new InvalidOperationException(name + " failed: " + (ex.InnerException ?? ex).Message, ex.InnerException); }
        }
    }

    /// <summary>Where the generated callback puts the triangles. Public because generated code calls it. Main thread only.</summary>
    public static class ShapeSink
    {
        private static double[] _matrix;
        private static Action<double[], double[], double[]> _next;
        private static Exception _failed;

        internal static void Begin(double[] matrix, Action<double[], double[], double[]> next)
        {
            _matrix = matrix;
            _next = next;
            _failed = null;
        }

        internal static void End() { _next = null; }

        internal static void ThrowIfFailed()
        {
            Exception ex = _failed;
            _failed = null;
            if (ex != null) { throw new InvalidOperationException(ex.Message, ex); }
        }

        /// <summary>Three corners, each an array of x, y, z in the coordinates of the piece.</summary>
        public static void Triangle(object a, object b, object c)
        {
            if (_next == null || _failed != null) { return; }
            // No exception may go back through Navisworks' own code.
            try { _next(World(a), World(b), World(c)); }
            catch (Exception ex) { _failed = ex; }
        }

        private static double[] World(object corner)
        {
            var array = (Array)corner;
            int at = array.GetLowerBound(0);
            double x = Convert.ToDouble(array.GetValue(at)), y = Convert.ToDouble(array.GetValue(at + 1)), z = Convert.ToDouble(array.GetValue(at + 2));
            double[] m = _matrix;
            double w = x * m[3] + y * m[7] + z * m[11] + m[15];
            if (w == 0) { w = 1; }
            return new[] { (x * m[0] + y * m[4] + z * m[8] + m[12]) / w, (x * m[1] + y * m[5] + z * m[9] + m[13]) / w, (x * m[2] + y * m[6] + z * m[10] + m[14]) / w };
        }
    }
}
