using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Bounds for the create and export tools, so every preview and every result stays a sensible size.</summary>
    public static class CreateLimits
    {
        public const double MinLengthMm = 10.0;          // shorter lines are almost always a unit mistake and Revit rejects very short curves
        public const double MinPolygonAreaM2 = 0.01;     // 100 mm x 100 mm
        public const int MinPolygonPoints = 3;
        public const int MaxPolygonPoints = 200;
        public const double MaxHeightMm = 200000.0;      // 200 m
        public const int MaxTextLength = 2000;
        public const int MaxScheduleFields = 50;
        public const int MaxFilterCategories = 10;
        public const int MaxSectionBoxElements = 500;
        public const int MaxExportViews = 25;            // one export call must finish inside the request timeout (30 s by default)
        public const int MaxListedNames = 40;            // names listed in an error message ("valid fields are ...")
    }

    /// <summary>The conversions the create tools use at the tool boundary: millimetres, square metres and degrees in, feet and radians for Revit.</summary>
    public static class UnitMath
    {
        public const double MmPerFoot = 304.8;
        public const double SquareFeetPerSquareMetre = 10.763910416709722;

        public static double MmToFeet(double mm) { return mm / MmPerFoot; }
        public static double FeetToMm(double feet) { return feet * MmPerFoot; }
        public static double SquareMetresToSquareFeet(double m2) { return m2 * SquareFeetPerSquareMetre; }
        public static double SquareFeetToSquareMetres(double ft2) { return ft2 / SquareFeetPerSquareMetre; }
        public static double DegreesToRadians(double degrees) { return degrees * Math.PI / 180.0; }
        public static double RadiansToDegrees(double radians) { return radians * 180.0 / Math.PI; }
    }

    /// <summary>A point in a plan, in millimetres.</summary>
    public struct Pt
    {
        public double X, Y;
        public Pt(double x, double y) { X = x; Y = y; }

        public static Pt operator -(Pt a, Pt b) { return new Pt(a.X - b.X, a.Y - b.Y); }
        public static Pt operator +(Pt a, Pt b) { return new Pt(a.X + b.X, a.Y + b.Y); }
        public static Pt operator *(Pt a, double k) { return new Pt(a.X * k, a.Y * k); }

        public double Length { get { return Math.Sqrt(X * X + Y * Y); } }
        public static double Cross(Pt a, Pt b) { return a.X * b.Y - a.Y * b.X; }
        public static double Dot(Pt a, Pt b) { return a.X * b.X + a.Y * b.Y; }
        public static double Distance(Pt a, Pt b) { return (a - b).Length; }

        public Dictionary<string, object> ToDict()
        {
            return new Dictionary<string, object> { { "x", Math.Round(X, 2) }, { "y", Math.Round(Y, 2) } };
        }
    }

    /// <summary>Reading and checking plan points and lines given in millimetres.</summary>
    public static class PlanPoints
    {
        /// <summary>One point {x, y} (a z, if present, must be a number and is ignored).</summary>
        public static Pt ParsePoint(object raw, string name)
        {
            Vec3 v = MmArgs.Parse(raw, name, false);
            return new Pt(v.X, v.Y);
        }

        /// <summary>A line given by two points; the two must be at least the minimum length apart.</summary>
        public static void CheckLine(Pt a, Pt b, string what)
        {
            double len = Pt.Distance(a, b);
            if (len < CreateLimits.MinLengthMm)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "The " + what + " is only " + Math.Round(len, 2).ToString(CultureInfo.InvariantCulture)
                    + " mm long; the minimum is " + CreateLimits.MinLengthMm.ToString("0", CultureInfo.InvariantCulture)
                    + " mm. Check the start and end points (millimetres, not metres).");
            }
        }

        /// <summary>A positive length in mm, within the limit for heights and offsets.</summary>
        public static double PositiveMm(object raw, string name, double max)
        {
            double v = Number(raw, name);
            if (v <= 0 || v > max)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be greater than 0 and at most " + max.ToString("0", CultureInfo.InvariantCulture) + " mm (got "
                    + v.ToString(CultureInfo.InvariantCulture) + ").");
            }
            return v;
        }

        /// <summary>A signed length in mm (offsets, elevations) within +-MaxCoordinateMm.</summary>
        public static double SignedMm(object raw, string name)
        {
            double v = Number(raw, name);
            if (Math.Abs(v) > ModifyLimits.MaxCoordinateMm)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be within +-" + ModifyLimits.MaxCoordinateMm.ToString("0", CultureInfo.InvariantCulture)
                    + " mm (is it really millimetres?).");
            }
            return v;
        }

        public static double Number(object raw, string name)
        {
            double v;
            if (raw is long) { v = (long)raw; }
            else if (raw is double) { v = (double)raw; }
            else { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be a number."); }
            if (double.IsNaN(v) || double.IsInfinity(v)) { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be a finite number."); }
            return v;
        }

        /// <summary>An angle in degrees within -360..360; zero is allowed (no rotation).</summary>
        public static double RotationDegrees(object raw, string name)
        {
            double v = Number(raw, name);
            if (Math.Abs(v) > 360.0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be within -360 and 360 degrees (got " + v.ToString(CultureInfo.InvariantCulture) + ").");
            }
            return v;
        }
    }

    /// <summary>Boundary polygons for floors and ceilings: parsing, closing, minimum edge length, area and self-intersection.</summary>
    public static class PolygonLogic
    {
        private const double Eps = 1e-9;

        /// <summary>Reads a list of {x, y} points (millimetres). The polygon may repeat its first point at the end; that is dropped.</summary>
        public static List<Pt> ParsePoints(object raw, string name)
        {
            var list = raw as List<object>;
            if (list == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be an array of at least " + CreateLimits.MinPolygonPoints
                    + " points like [{\"x\":0,\"y\":0},{\"x\":5000,\"y\":0},{\"x\":5000,\"y\":4000}] (millimetres, in order around the outline).");
            }
            if (list.Count > CreateLimits.MaxPolygonPoints + 1)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' has " + list.Count + " points; the limit is " + CreateLimits.MaxPolygonPoints + ".");
            }
            var pts = new List<Pt>();
            for (int i = 0; i < list.Count; i++) { pts.Add(PlanPoints.ParsePoint(list[i], name + "[" + i + "]")); }
            return pts;
        }

        /// <summary>
        /// Checks the outline and returns it without a repeated closing point. Every edge (including the closing edge from the last point
        /// back to the first) must be at least the minimum length, the outline must not cross or touch itself, and the area must be at least
        /// the minimum. Throws InvalidParams with a message that says what is wrong.
        /// </summary>
        public static List<Pt> Validate(List<Pt> input, string name)
        {
            var pts = new List<Pt>(input);
            if (pts.Count >= 2 && Pt.Distance(pts[0], pts[pts.Count - 1]) < CreateLimits.MinLengthMm) { pts.RemoveAt(pts.Count - 1); }
            if (pts.Count < CreateLimits.MinPolygonPoints)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' needs at least " + CreateLimits.MinPolygonPoints + " different points (got " + pts.Count + ").");
            }
            if (pts.Count > CreateLimits.MaxPolygonPoints)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' has " + pts.Count + " points; the limit is " + CreateLimits.MaxPolygonPoints + ".");
            }

            for (int i = 0; i < pts.Count; i++)
            {
                Pt a = pts[i], b = pts[(i + 1) % pts.Count];
                double len = Pt.Distance(a, b);
                if (len < CreateLimits.MinLengthMm)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "': edge " + (i + 1) + " (from point " + (i + 1) + " to point " + (((i + 1) % pts.Count) + 1)
                        + ") is only " + Math.Round(len, 2).ToString(CultureInfo.InvariantCulture) + " mm long; the minimum is "
                        + CreateLimits.MinLengthMm.ToString("0", CultureInfo.InvariantCulture) + " mm. Remove the duplicate point.");
                }
            }

            string crossing = SelfIntersection(pts);
            if (crossing != null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' is not a simple outline: " + crossing); }

            double areaM2 = Math.Abs(SignedAreaMm2(pts)) / 1e6;
            if (areaM2 < CreateLimits.MinPolygonAreaM2)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' encloses only " + Math.Round(areaM2, 6).ToString(CultureInfo.InvariantCulture)
                    + " m2; the minimum is " + CreateLimits.MinPolygonAreaM2.ToString(CultureInfo.InvariantCulture) + " m2 (are the coordinates in millimetres?).");
            }
            return pts;
        }

        /// <summary>Parse + validate in one step.</summary>
        public static List<Pt> ParseAndValidate(object raw, string name)
        {
            return Validate(ParsePoints(raw, name), name);
        }

        /// <summary>Signed area in mm2: positive when the points run counter-clockwise seen from above.</summary>
        public static double SignedAreaMm2(IList<Pt> pts)
        {
            double sum = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                Pt a = pts[i], b = pts[(i + 1) % pts.Count];
                sum += a.X * b.Y - b.X * a.Y;
            }
            return sum / 2.0;
        }

        public static double PerimeterMm(IList<Pt> pts)
        {
            double sum = 0;
            for (int i = 0; i < pts.Count; i++) { sum += Pt.Distance(pts[i], pts[(i + 1) % pts.Count]); }
            return sum;
        }

        /// <summary>Null when the outline is simple; otherwise a sentence naming the two edges that cross or touch.</summary>
        public static string SelfIntersection(IList<Pt> pts)
        {
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                Pt a = pts[i], b = pts[(i + 1) % n];

                // Neighbouring edge: they share a vertex, so only a fold-back (a spike that returns on itself) is wrong.
                Pt c = pts[(i + 2) % n];
                Pt d1 = b - a, d2 = c - b;
                double cross = Pt.Cross(d1, d2);
                if (Math.Abs(cross) < Eps * Math.Max(1.0, d1.Length * d2.Length) && Pt.Dot(d1, d2) < 0)
                {
                    return "edges " + (i + 1) + " and " + (((i + 1) % n) + 1) + " fold back onto each other.";
                }

                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) { continue; }   // the closing edge neighbours edge 1
                    Pt p = pts[j], q = pts[(j + 1) % n];
                    if (SegmentsTouch(a, b, p, q))
                    {
                        return "edges " + (i + 1) + " and " + (j + 1) + " cross or touch each other.";
                    }
                }
            }
            return null;
        }

        private static int Orient(Pt p, Pt q, Pt r)
        {
            double v = Pt.Cross(q - p, r - p);
            double scale = Math.Max(1.0, (q - p).Length * (r - p).Length);
            if (Math.Abs(v) < Eps * scale) { return 0; }
            return v > 0 ? 1 : -1;
        }

        private static bool OnSegment(Pt p, Pt q, Pt r)
        {
            return Math.Min(p.X, r.X) - Eps <= q.X && q.X <= Math.Max(p.X, r.X) + Eps
                && Math.Min(p.Y, r.Y) - Eps <= q.Y && q.Y <= Math.Max(p.Y, r.Y) + Eps;
        }

        /// <summary>True when the two segments share at least one point (crossing, touching an end, or overlapping).</summary>
        public static bool SegmentsTouch(Pt a, Pt b, Pt c, Pt d)
        {
            int o1 = Orient(a, b, c), o2 = Orient(a, b, d), o3 = Orient(c, d, a), o4 = Orient(c, d, b);
            if (o1 != o2 && o3 != o4) { return true; }
            if (o1 == 0 && OnSegment(a, c, b)) { return true; }
            if (o2 == 0 && OnSegment(a, d, b)) { return true; }
            if (o3 == 0 && OnSegment(c, a, d)) { return true; }
            if (o4 == 0 && OnSegment(c, b, d)) { return true; }
            return false;
        }

        /// <summary>
        /// True when the segments form one closed chain: each segment ends where the next one starts and the last ends where the first starts
        /// (within the tolerance, mm). Used to check a boundary built from separate edges before it becomes a Revit curve loop.
        /// </summary>
        public static bool IsClosedChain(IList<KeyValuePair<Pt, Pt>> segments, double toleranceMm)
        {
            if (segments == null || segments.Count < CreateLimits.MinPolygonPoints) { return false; }
            for (int i = 0; i < segments.Count; i++)
            {
                Pt end = segments[i].Value;
                Pt nextStart = segments[(i + 1) % segments.Count].Key;
                if (Pt.Distance(end, nextStart) > toleranceMm) { return false; }
            }
            return true;
        }

        /// <summary>The outline as edges (start, end), closing from the last point to the first.</summary>
        public static List<KeyValuePair<Pt, Pt>> Edges(IList<Pt> pts)
        {
            var edges = new List<KeyValuePair<Pt, Pt>>();
            for (int i = 0; i < pts.Count; i++) { edges.Add(new KeyValuePair<Pt, Pt>(pts[i], pts[(i + 1) % pts.Count])); }
            return edges;
        }
    }

    /// <summary>Parallel lines and distances, for dimensions between walls or grids.</summary>
    public static class LineMath
    {
        /// <summary>True when the two directions are parallel (or opposite) within the angle tolerance in degrees.</summary>
        public static bool AreParallel(Pt dir1, Pt dir2, double toleranceDegrees)
        {
            double l1 = dir1.Length, l2 = dir2.Length;
            if (l1 < 1e-12 || l2 < 1e-12) { return false; }
            double sin = Math.Abs(Pt.Cross(dir1, dir2)) / (l1 * l2);
            return sin <= Math.Sin(UnitMath.DegreesToRadians(toleranceDegrees));
        }

        /// <summary>Distance from a point to the infinite line through <paramref name="onLine"/> with direction <paramref name="dir"/>.</summary>
        public static double DistanceToLine(Pt onLine, Pt dir, Pt point)
        {
            double l = dir.Length;
            if (l < 1e-12) { return Pt.Distance(onLine, point); }
            return Math.Abs(Pt.Cross(dir, point - onLine)) / l;
        }
    }

    /// <summary>Where a section sits and what it sees, in plan millimetres.</summary>
    public sealed class SectionSpec
    {
        public Pt P1, P2;        // the section line; the view looks to the LEFT of P1 -> P2 (counter-clockwise side)
        public double BaseZ;     // bottom of the view, mm
        public double Height;    // mm
        public double Depth;     // how far the view looks beyond the section line, mm

        public double Width { get { return Pt.Distance(P1, P2); } }

        /// <summary>Unit vector from P1 to P2 (the view's right direction).</summary>
        public Pt Direction { get { Pt d = P2 - P1; double l = d.Length; return new Pt(d.X / l, d.Y / l); } }

        /// <summary>Unit vector the view looks along (the left normal of the line).</summary>
        public Pt LookDirection { get { Pt d = Direction; return new Pt(-d.Y, d.X); } }

        public Pt Midpoint { get { return new Pt((P1.X + P2.X) / 2.0, (P1.Y + P2.Y) / 2.0); } }

        public Dictionary<string, object> ToDict()
        {
            Pt look = LookDirection;
            return new Dictionary<string, object>
            {
                { "point1_mm", P1.ToDict() }, { "point2_mm", P2.ToDict() }, { "widthMm", Math.Round(Width, 1) },
                { "baseZMm", Math.Round(BaseZ, 1) }, { "heightMm", Math.Round(Height, 1) }, { "depthMm", Math.Round(Depth, 1) },
                { "looksToward", Compass(look) }
            };
        }

        /// <summary>Nearest of north / east / south / west for a plan direction.</summary>
        public static string Compass(Pt v)
        {
            if (Math.Abs(v.X) >= Math.Abs(v.Y)) { return v.X >= 0 ? "east" : "west"; }
            return v.Y >= 0 ? "north" : "south";
        }
    }

    public static class SectionMath
    {
        /// <summary>A section through a box (min and max corners, mm) looking toward north, east, south or west, with padding on all sides.</summary>
        public static SectionSpec FromBox(Vec3 min, Vec3 max, string look, double paddingMm)
        {
            double x0 = Math.Min(min.X, max.X) - paddingMm, x1 = Math.Max(min.X, max.X) + paddingMm;
            double y0 = Math.Min(min.Y, max.Y) - paddingMm, y1 = Math.Max(min.Y, max.Y) + paddingMm;
            double z0 = Math.Min(min.Z, max.Z) - paddingMm, z1 = Math.Max(min.Z, max.Z) + paddingMm;
            var s = new SectionSpec { BaseZ = z0, Height = z1 - z0 };
            switch ((look ?? "").Trim().ToLowerInvariant())
            {
                case "north": s.P1 = new Pt(x0, y0); s.P2 = new Pt(x1, y0); s.Depth = y1 - y0; break;
                case "south": s.P1 = new Pt(x1, y1); s.P2 = new Pt(x0, y1); s.Depth = y1 - y0; break;
                case "east": s.P1 = new Pt(x0, y1); s.P2 = new Pt(x0, y0); s.Depth = x1 - x0; break;
                case "west": s.P1 = new Pt(x1, y0); s.P2 = new Pt(x1, y1); s.Depth = x1 - x0; break;
                default:
                    throw new RpcException(ErrorCodes.InvalidParams, "'look' must be north, east, south or west (the direction the section looks toward).");
            }
            return s;
        }

        /// <summary>A section along a line; checks length, height and depth.</summary>
        public static SectionSpec FromLine(Pt p1, Pt p2, double baseZ, double height, double depth)
        {
            PlanPoints.CheckLine(p1, p2, "section line");
            if (height <= 0 || height > CreateLimits.MaxHeightMm) { throw new RpcException(ErrorCodes.InvalidParams, "'height_mm' must be greater than 0 and at most " + CreateLimits.MaxHeightMm.ToString("0", CultureInfo.InvariantCulture) + " mm."); }
            if (depth <= 0 || depth > CreateLimits.MaxHeightMm) { throw new RpcException(ErrorCodes.InvalidParams, "'depth_mm' must be greater than 0 and at most " + CreateLimits.MaxHeightMm.ToString("0", CultureInfo.InvariantCulture) + " mm."); }
            return new SectionSpec { P1 = p1, P2 = p2, BaseZ = baseZ, Height = height, Depth = depth };
        }
    }

    /// <summary>How a new name relates to the names already in use.</summary>
    public enum NameClash { None, Exact, CaseOnly }

    public static class NameClashes
    {
        public static NameClash Check(IEnumerable<string> existing, string name)
        {
            NameClash result = NameClash.None;
            foreach (string e in existing)
            {
                if (e == null) { continue; }
                if (string.Equals(e, name, StringComparison.Ordinal)) { return NameClash.Exact; }
                if (string.Equals(e, name, StringComparison.OrdinalIgnoreCase)) { result = NameClash.CaseOnly; }
            }
            return result;
        }
    }

    public enum RuleOperator { Equals, Contains, Greater, Less }

    /// <summary>The view filter rule the AI describes: parameter, operator, value.</summary>
    public static class FilterRules
    {
        /// <summary>equals / contains / greater / less; also the short forms eq, gt, lt and the symbols = > &lt;.</summary>
        public static RuleOperator ParseOperator(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "equals": case "equal": case "eq": case "=": case "==": return RuleOperator.Equals;
                case "contains": case "contain": return RuleOperator.Contains;
                case "gt": case "greater": case "greater_than": case ">": return RuleOperator.Greater;
                case "lt": case "less": case "less_than": case "<": return RuleOperator.Less;
            }
            throw new RpcException(ErrorCodes.InvalidParams, "Unknown rule operator '" + text + "'. Use equals, contains, gt (greater than) or lt (less than).");
        }

        /// <summary>Null when the operator can be used with this kind of parameter ("string", "integer", "number").</summary>
        public static string CheckOperator(RuleOperator op, string kind, string parameterName)
        {
            if (op == RuleOperator.Contains && kind != "string")
            {
                return "'contains' only works on text parameters; '" + parameterName + "' is a " + kind + " parameter. Use equals, gt or lt.";
            }
            return null;
        }
    }

    /// <summary>One file an export would write, and whether it already exists.</summary>
    public sealed class PlannedFile
    {
        public string Path;
        public bool Exists;
    }

    public sealed class ExportFilePlan
    {
        public string Folder;
        public readonly List<PlannedFile> Files = new List<PlannedFile>();

        public int OverwriteCount { get { int n = 0; foreach (PlannedFile f in Files) { if (f.Exists) { n++; } } return n; } }
    }

    /// <summary>Where exports go and when they may overwrite: no model access, so it can be tested.</summary>
    public static class ExportPlanner
    {
        private static readonly string[] ReservedNames =
        {
            "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        /// <summary>%USERPROFILE%\Documents\BIMRadar\Exports\yyyyMMdd-HHmmss</summary>
        public static string DefaultFolder(string userProfile, DateTime localNow)
        {
            return Path.Combine(userProfile, "Documents", "BIMRadar", "Exports", localNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// A file name (no folder, no extension) that is safe on Windows: invalid characters become '_', trailing dots and spaces go,
        /// reserved device names get a leading underscore, at most 120 characters. Empty input gives the fallback.
        /// </summary>
        public static string SanitizeFileName(string raw, string fallback)
        {
            string s = (raw ?? "").Trim();
            var sb = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char ch in s)
            {
                if (char.IsControl(ch) || Array.IndexOf(bad, ch) >= 0 || ch == '/' || ch == '\\' || ch == ':' || ch == '*' || ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|') { sb.Append('_'); }
                else { sb.Append(ch); }
            }
            string name = sb.ToString().TrimEnd('.', ' ').TrimStart(' ');
            if (name.Length > 120) { name = name.Substring(0, 120).TrimEnd('.', ' '); }
            if (name.Length == 0 || name.Trim('_').Length == 0) { return fallback; }
            if (Array.IndexOf(ReservedNames, name.ToUpperInvariant()) >= 0) { name = "_" + name; }
            return name;
        }

        /// <summary>
        /// The export folder: the requested one (must be an absolute local or network path, no "..", no device paths) or the default.
        /// Returns the full path. Never creates anything.
        /// </summary>
        public static string ResolveFolder(string requested, string defaultFolder)
        {
            if (string.IsNullOrWhiteSpace(requested)) { return defaultFolder; }
            string f = requested.Trim();
            if (f.IndexOfAny(new[] { '<', '>', '"', '|', '?', '*' }) >= 0 || f.IndexOf('\0') >= 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'folder' contains characters that are not allowed in a Windows path.");
            }
            if (f.StartsWith("\\\\.\\", StringComparison.Ordinal) || f.StartsWith("\\\\?\\", StringComparison.Ordinal))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'folder' must be a normal folder path, not a device path.");
            }
            string[] parts = f.Split('\\', '/');
            foreach (string part in parts)
            {
                if (part == "..") { throw new RpcException(ErrorCodes.InvalidParams, "'folder' must not contain '..'. Give the full path of the target folder."); }
            }
            bool rooted = f.Length >= 3 && char.IsLetter(f[0]) && f[1] == ':' && (f[2] == '\\' || f[2] == '/');
            bool unc = f.StartsWith("\\\\", StringComparison.Ordinal);
            if (!rooted && !unc)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'folder' must be a full path such as C:\\Users\\name\\Documents\\Exports (got '" + f + "').");
            }
            return f.TrimEnd('\\', '/');
        }

        /// <summary>The file names (already with extension) combined with the folder. Names that differ only by letter case are refused (Windows treats them as one file).</summary>
        public static ExportFilePlan Plan(string folder, IEnumerable<string> fileNames, Func<string, bool> exists)
        {
            var plan = new ExportFilePlan { Folder = folder };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in fileNames)
            {
                if (!seen.Add(name))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "The file name '" + name + "' would be written twice (names that differ only in letter case are the same file on Windows).");
                }
                string path = Path.Combine(folder, name);
                plan.Files.Add(new PlannedFile { Path = path, Exists = exists(path) });
            }
            return plan;
        }

        /// <summary>
        /// Null when every existing NWC of the plan can be opened for writing, else why the export must not start: Autodesk's
        /// exporter shows its own blocking error window in Revit for a file it cannot write. Opening changes nothing.
        /// </summary>
        public static string CheckNwcWritable(ExportFilePlan plan)
        {
            foreach (PlannedFile f in plan.Files)
            {
                if (!f.Exists) { continue; }
                try
                {
                    using (new FileStream(f.Path, FileMode.Open, FileAccess.Write, FileShare.Read)) { }
                }
                catch (FileNotFoundException) { } // gone meanwhile: nothing to replace
                catch (IOException)
                {
                    return "The export was not started and nothing was written: '" + f.Path + "' is open in Navisworks (or another program) "
                        + "and cannot be replaced. In Navisworks turn on Options > Model > Performance > 'Close NWC/NWD files on load' and "
                        + "restart Navisworks once, or close the file there. Then try again.";
                }
                catch (UnauthorizedAccessException)
                {
                    return "The export was not started and nothing was written: '" + f.Path + "' is read-only or you may not change it.";
                }
            }
            return null;
        }

        /// <summary>What an export that would replace files needs before it may run.</summary>
        public enum OverwriteDecision { Allowed, NeedsFlag, NeedsGate }

        /// <summary>
        /// Allowed when no existing file would be replaced. When files would be replaced it needs overwrite=true AND the allowExportOverwrite
        /// setting; <paramref name="message"/> says which one is missing. Exports that only create new files need neither.
        /// </summary>
        public static OverwriteDecision Decide(ExportFilePlan plan, bool overwriteRequested, bool gateOpen, string settingsPath, out string message)
        {
            message = null;
            int n = plan.OverwriteCount;
            if (n == 0) { return OverwriteDecision.Allowed; }
            var names = new List<string>();
            foreach (PlannedFile f in plan.Files) { if (f.Exists && names.Count < 5) { names.Add(f.Path); } }
            string list = string.Join("; ", names.ToArray()) + (n > names.Count ? "; and " + (n - names.Count) + " more" : "");
            if (!overwriteRequested)
            {
                message = "This export would overwrite " + n + " existing file(s): " + list + ". Overwriting cannot be undone, so nothing was written. "
                    + "Use another file_name or folder (the default folder is new for every call), or pass overwrite=true; for that, also " + Switches.TurnOn("allowExportOverwrite") + ".";
                return OverwriteDecision.NeedsFlag;
            }
            if (!gateOpen)
            {
                message = "overwrite=true was requested but overwriting exports is disabled. Nothing was written. To allow it, " + Switches.TurnOn("allowExportOverwrite")
                    + " (changes apply on the next call, no Revit restart needed), then repeat the call. Files that would be replaced: " + list + ".";
                return OverwriteDecision.NeedsGate;
            }
            return OverwriteDecision.Allowed;
        }

        /// <summary>Null when the export may go ahead, otherwise the reason (see <see cref="Decide"/>).</summary>
        public static string CheckOverwrite(ExportFilePlan plan, bool overwriteRequested, bool gateOpen, string settingsPath)
        {
            string message;
            Decide(plan, overwriteRequested, gateOpen, settingsPath, out message);
            return message;
        }

        /// <summary>Files present after an export but absent before, or whose size or time changed: what the export wrote.</summary>
        public static List<string> ChangedFiles(IDictionary<string, KeyValuePair<long, long>> before, IDictionary<string, KeyValuePair<long, long>> after)
        {
            var changed = new List<string>();
            foreach (var kv in after)
            {
                KeyValuePair<long, long> old;
                if (!before.TryGetValue(kv.Key, out old) || old.Key != kv.Value.Key || old.Value != kv.Value.Value) { changed.Add(kv.Key); }
            }
            changed.Sort(StringComparer.OrdinalIgnoreCase);
            return changed;
        }
    }
}
