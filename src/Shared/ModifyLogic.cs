using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Bounds for the modify tools, so every preview and every result stays a sensible size.</summary>
    public static class ModifyLimits
    {
        public const int MaxElements = 500;          // elements named in one move / rotate / mirror / copy / change_type / delete / set_workset call
        public const int MaxBulkEntries = 500;       // {element, parameter, value} entries in one set_parameter_bulk call
        public const int MaxRenames = 200;           // renames in one rename_element call
        public const int MaxCopies = 50;             // copies per element in one copy_elements call
        public const int MaxNewElements = 1000;      // elements x copies in one copy_elements call
        public const int MaxListedDependents = 200;  // dependents shown one by one in a delete preview; the rest are counted
        public const int MaxNameLength = 250;
        public const double MaxCoordinateMm = 1e7;   // 10 km: anything beyond is a unit mistake, not a design
    }

    /// <summary>A point or vector in millimetres.</summary>
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public bool IsZero { get { return Math.Abs(X) < 1e-9 && Math.Abs(Y) < 1e-9 && Math.Abs(Z) < 1e-9; } }

        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator *(Vec3 a, double k) { return new Vec3(a.X * k, a.Y * k, a.Z * k); }

        public Dictionary<string, object> ToDict()
        {
            return new Dictionary<string, object> { { "x", Math.Round(X, 2) }, { "y", Math.Round(Y, 2) }, { "z", Math.Round(Z, 2) } };
        }
    }

    /// <summary>Reads {x, y, z} (millimetres) arguments. Anything unusable is an InvalidParams error that says what to send.</summary>
    public static class MmArgs
    {
        /// <summary>Parses {"x":..,"y":..,"z":..}; missing axes are 0. At least one axis must be given.</summary>
        public static Vec3 Parse(object raw, string name, bool requireNonZero)
        {
            var d = raw as Dictionary<string, object>;
            if (d == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be an object like {\"x\":1000,\"y\":0,\"z\":0} (millimetres).");
            }
            foreach (string key in d.Keys)
            {
                if (key != "x" && key != "y" && key != "z")
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' has an unknown key '" + key + "'. Use x, y and z (millimetres).");
                }
            }
            if (d.Count == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' needs at least one of x, y, z (millimetres).");
            }
            var v = new Vec3(Axis(d, "x", name), Axis(d, "y", name), Axis(d, "z", name));
            if (requireNonZero && v.IsZero)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' is zero: nothing would change.");
            }
            return v;
        }

        private static double Axis(Dictionary<string, object> d, string key, string name)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) { return 0; }
            double n;
            if (v is long) { n = (long)v; }
            else if (v is double) { n = (double)v; }
            else { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "." + key + "' must be a number in millimetres."); }
            if (double.IsNaN(n) || double.IsInfinity(n) || Math.Abs(n) > ModifyLimits.MaxCoordinateMm)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "." + key + "' must be a finite number within +-" + ModifyLimits.MaxCoordinateMm.ToString("0", CultureInfo.InvariantCulture)
                    + " mm (is it really millimetres?).");
            }
            return n;
        }

        /// <summary>A whole number in [min, max]; integers sent as 3.0 are accepted.</summary>
        public static int Whole(object raw, string name, int min, int max)
        {
            long n;
            if (raw is long) { n = (long)raw; }
            else if (raw is double && Math.Abs((double)raw - Math.Round((double)raw)) < 1e-9) { n = (long)Math.Round((double)raw); }
            else { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be a whole number."); }
            if (n < min || n > max)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be between " + min + " and " + max + " (got " + n + ").");
            }
            return (int)n;
        }

        /// <summary>An angle in degrees: finite, not zero, within one full turn either way.</summary>
        public static double AngleDegrees(object raw, string name)
        {
            double a;
            if (raw is long) { a = (long)raw; }
            else if (raw is double) { a = (double)raw; }
            else { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' is required: a number in degrees (positive = counter-clockwise seen from above)."); }
            if (double.IsNaN(a) || double.IsInfinity(a) || Math.Abs(a) > 360.0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be within -360 and 360 degrees (got " + a.ToString(CultureInfo.InvariantCulture) + ").");
            }
            if (Math.Abs(a) < 1e-9 || Math.Abs(Math.Abs(a) - 360.0) < 1e-9)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' is a full turn or zero: nothing would change.");
            }
            return a;
        }
    }

    /// <summary>Plan-view (XY) geometry in millimetres, used for previews and checks. Z is never changed by these.</summary>
    public static class PlanGeometry
    {
        /// <summary>Rotates the point about a vertical axis through (cx, cy); positive degrees turn counter-clockwise seen from above.</summary>
        public static Vec3 Rotate(Vec3 p, double cx, double cy, double degrees)
        {
            double r = degrees * Math.PI / 180.0;
            double c = Math.Cos(r), s = Math.Sin(r);
            double dx = p.X - cx, dy = p.Y - cy;
            return new Vec3(cx + dx * c - dy * s, cy + dx * s + dy * c, p.Z);
        }

        /// <summary>The mirror line is the vertical plane through two plan points. Throws InvalidParams when they coincide.</summary>
        public static void CheckMirrorLine(Vec3 p1, Vec3 p2)
        {
            double dx = p2.X - p1.X, dy = p2.Y - p1.Y;
            if (Math.Sqrt(dx * dx + dy * dy) < 1.0)
            {
                throw new RpcException(ErrorCodes.InvalidParams,
                    "The two mirror points are the same in plan (closer than 1 mm). They must define a line: give two different points; z is ignored.");
            }
        }

        /// <summary>Unit normal (nx, ny) of the vertical mirror plane through p1 and p2: the line direction turned 90 degrees to the left.</summary>
        public static void MirrorNormal(Vec3 p1, Vec3 p2, out double nx, out double ny)
        {
            CheckMirrorLine(p1, p2);
            double dx = p2.X - p1.X, dy = p2.Y - p1.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            nx = -dy / len;
            ny = dx / len;
        }

        /// <summary>Reflects the point in the vertical plane through p1 and p2.</summary>
        public static Vec3 Mirror(Vec3 p, Vec3 p1, Vec3 p2)
        {
            double nx, ny;
            MirrorNormal(p1, p2, out nx, out ny);
            double dist = (p.X - p1.X) * nx + (p.Y - p1.Y) * ny;
            return new Vec3(p.X - 2 * dist * nx, p.Y - 2 * dist * ny, p.Z);
        }

        /// <summary>Centre of the box that contains all the given boxes (min and max corners). Null when there are none.</summary>
        public static Vec3? CentreOf(IEnumerable<KeyValuePair<Vec3, Vec3>> boxes)
        {
            bool any = false;
            double minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
            foreach (var b in boxes)
            {
                if (!any)
                {
                    minX = b.Key.X; minY = b.Key.Y; minZ = b.Key.Z; maxX = b.Value.X; maxY = b.Value.Y; maxZ = b.Value.Z;
                    any = true;
                    continue;
                }
                minX = Math.Min(minX, b.Key.X); minY = Math.Min(minY, b.Key.Y); minZ = Math.Min(minZ, b.Key.Z);
                maxX = Math.Max(maxX, b.Value.X); maxY = Math.Max(maxY, b.Value.Y); maxZ = Math.Max(maxZ, b.Value.Z);
            }
            return any ? new Vec3((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2) : (Vec3?)null;
        }
    }

    /// <summary>Copy counts and offsets.</summary>
    public static class CopyMath
    {
        /// <summary>Throws InvalidParams when elements x copies would create too many new elements for one call.</summary>
        public static void CheckTotal(int elementCount, int copies)
        {
            long total = (long)elementCount * copies;
            if (total > ModifyLimits.MaxNewElements)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "That would create at least " + total + " new elements (" + elementCount + " x " + copies
                    + "); the limit is " + ModifyLimits.MaxNewElements + " per call. Use fewer elements or fewer copies, or split the work into several calls.");
            }
        }

        /// <summary>Offset of copy k (1-based): k times the step.</summary>
        public static Vec3 OffsetOfCopy(Vec3 step, int k) { return step * k; }
    }

    /// <summary>Checks for the names given to views, sheets, levels, grids, rooms and types before Revit sees them.</summary>
    public static class NameRules
    {
        // Revit refuses these characters in names of views, levels, types and so on.
        private static readonly char[] Forbidden = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };

        /// <summary>Returns the trimmed name, or null with the reason in <paramref name="problem"/>.</summary>
        public static string Clean(object raw, out string problem)
        {
            problem = null;
            string s = raw as string;
            if (s == null) { problem = "the new name must be a string"; return null; }
            s = s.Trim();
            if (s.Length == 0) { problem = "the new name is empty"; return null; }
            if (s.Length > ModifyLimits.MaxNameLength) { problem = "the new name is longer than " + ModifyLimits.MaxNameLength + " characters"; return null; }
            int bad = s.IndexOfAny(Forbidden);
            if (bad >= 0)
            {
                problem = "the character '" + s[bad] + "' is not allowed in Revit names (not allowed: \\ : { } [ ] | ; < > ? ` ~)";
                return null;
            }
            foreach (char ch in s)
            {
                if (char.IsControl(ch)) { problem = "the new name contains a control character"; return null; }
            }
            return s;
        }
    }

    /// <summary>
    /// Counts names per group, so a rename can be checked against the names that stay and the other new names of the same call.
    /// The group key says what must be unique together (for example "level" or "sheet number").
    /// </summary>
    public sealed class NameIndex
    {
        private readonly Dictionary<string, int> _exact = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _folded = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public void Add(string group, string name)
        {
            string token = group + "\u0001" + name;
            int n;
            _exact.TryGetValue(token, out n); _exact[token] = n + 1;
            _folded.TryGetValue(token, out n); _folded[token] = n + 1;
        }

        /// <summary>How many times exactly this name is in the group.</summary>
        public int Exact(string group, string name)
        {
            int n; _exact.TryGetValue(group + "\u0001" + name, out n); return n;
        }

        /// <summary>How many names in the group are equal to this one when letter case is ignored.</summary>
        public int Folded(string group, string name)
        {
            int n; _folded.TryGetValue(group + "\u0001" + name, out n); return n;
        }
    }

    /// <summary>One {element, parameter, value} entry of set_parameter_bulk.</summary>
    public sealed class BulkEntry
    {
        public IdRef Element;
        public string Parameter;
        public object Value;
        public int Index;   // 1-based position in the list, for error messages

        /// <summary>Parses and checks the whole list. A malformed entry stops the call with its position.</summary>
        public static List<BulkEntry> ParseList(object raw)
        {
            var list = raw as List<object>;
            if (list == null || list.Count == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams,
                    "'entries' must be a non-empty array of {element, parameter, value} objects (element = ElementId integer or UniqueId string).");
            }
            if (list.Count > ModifyLimits.MaxBulkEntries)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Too many entries (" + list.Count + "). At most " + ModifyLimits.MaxBulkEntries + " per call; split the work into several calls.");
            }
            var result = new List<BulkEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                int n = i + 1;
                var d = list[i] as Dictionary<string, object>;
                if (d == null) { throw new RpcException(ErrorCodes.InvalidParams, "Entry " + n + " must be an object {element, parameter, value}."); }
                foreach (string key in d.Keys)
                {
                    if (key != "element" && key != "parameter" && key != "value")
                    {
                        throw new RpcException(ErrorCodes.InvalidParams, "Entry " + n + ": unknown key '" + key + "'. Expected: element, parameter, value.");
                    }
                }
                object el, pa, va;
                d.TryGetValue("element", out el);
                d.TryGetValue("parameter", out pa);
                d.TryGetValue("value", out va);
                IdRef id;
                try { id = IdRef.Parse(el); }
                catch (RpcException ex) { throw new RpcException(ErrorCodes.InvalidParams, "Entry " + n + ": " + ex.Message); }
                string name = pa as string;
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Entry " + n + ": 'parameter' must be the name of an instance parameter.");
                }
                if (va == null || !(va is string || va is long || va is double || va is bool))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Entry " + n + ": 'value' must be a string, a number or true/false.");
                }
                if (!seen.Add((id.IsUnique ? "u:" : "e:") + id + "|" + name.Trim()))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Entry " + n + ": element " + id + " and parameter '" + name.Trim() + "' appear twice; send each pair once.");
                }
                result.Add(new BulkEntry { Element = id, Parameter = name.Trim(), Value = va, Index = n });
            }
            return result;
        }
    }

    /// <summary>Text for the delete preview, kept free of Revit types so it can be tested.</summary>
    public static class DeleteSummary
    {
        /// <summary>"3 Doors, 1 Window" from category names, biggest group first (ties by name), at most <paramref name="maxGroups"/> groups then "and n other".</summary>
        public static string ByCategory(IEnumerable<string> categoryNames, int maxGroups)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string c in categoryNames)
            {
                string key = string.IsNullOrEmpty(c) ? "(no category)" : c;
                int n;
                counts.TryGetValue(key, out n);
                counts[key] = n + 1;
            }
            var rows = new List<KeyValuePair<string, int>>(counts);
            rows.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            var sb = new StringBuilder();
            int shown = 0;
            long rest = 0;
            foreach (var r in rows)
            {
                if (shown >= maxGroups) { rest += r.Value; continue; }
                if (sb.Length > 0) { sb.Append(", "); }
                sb.Append(r.Value.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(r.Key);
                shown++;
            }
            if (rest > 0) { sb.Append(" and ").Append(rest.ToString(CultureInfo.InvariantCulture)).Append(" other"); }
            return sb.ToString();
        }

        /// <summary>Elements Revit would delete that were not in the preview (empty when the preview was complete).</summary>
        public static List<long> Unexpected(ICollection<long> previewed, IEnumerable<long> actuallyDeleted)
        {
            var set = new HashSet<long>(previewed);
            var extra = new List<long>();
            foreach (long id in actuallyDeleted) { if (!set.Contains(id)) { extra.Add(id); } }
            return extra;
        }
    }
}
