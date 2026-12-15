using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Paging window for list results: validated limit/offset plus the numbers the AI needs to ask for the next page.</summary>
    public sealed class PageWindow
    {
        public int Limit { get; private set; }
        public int Offset { get; private set; }
        public int Total { get; private set; }

        /// <summary>Number of items on this page.</summary>
        public int Returned { get { return Math.Max(0, Math.Min(Limit, Total - Offset)); } }

        /// <summary>True when more items exist after this page.</summary>
        public bool Truncated { get { return Offset + Returned < Total; } }

        /// <summary>Offset to pass for the next page; null when this is the last page.</summary>
        public int? NextOffset { get { return Truncated ? (int?)(Offset + Returned) : null; } }

        private PageWindow() { }

        /// <summary>Parses optional limit / offset arguments. Anything outside the allowed range is refused, never silently clamped.</summary>
        public static PageWindow Create(Dictionary<string, object> args, int total, int defaultLimit, int maxLimit)
        {
            long limit = defaultLimit;
            long offset = 0;
            object v;
            if (args != null && args.TryGetValue("limit", out v) && v != null) { limit = ToWhole(v, "limit"); }
            if (args != null && args.TryGetValue("offset", out v) && v != null) { offset = ToWhole(v, "offset"); }
            if (limit < 1 || limit > maxLimit)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'limit' must be between 1 and " + maxLimit + " (got " + limit + "). Use 'offset' to read further pages.");
            }
            if (offset < 0) { throw new RpcException(ErrorCodes.InvalidParams, "'offset' must be 0 or more (got " + offset + ")."); }
            return new PageWindow { Limit = (int)limit, Offset = (int)Math.Min(offset, int.MaxValue), Total = total };
        }

        /// <summary>Adds total, offset, limit, returned, truncated and nextOffset to a result.</summary>
        public void AddTo(Dictionary<string, object> result)
        {
            result["total"] = Total;
            result["offset"] = Offset;
            result["limit"] = Limit;
            result["returned"] = Returned;
            result["truncated"] = Truncated;
            if (NextOffset.HasValue) { result["nextOffset"] = NextOffset.Value; }
        }

        private static long ToWhole(object v, string name)
        {
            if (v is long) { return (long)v; }
            if (v is double && Math.Abs((double)v - Math.Round((double)v)) < 1e-9) { return (long)Math.Round((double)v); }
            throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be a whole number.");
        }
    }

    public enum FilterOp { EqualTo, Contains, GreaterThan, LessThan, Empty, NotEmpty }

    /// <summary>One parameter condition of query_elements: {parameter, op, value}. The matching rules are Revit-free and unit-tested.</summary>
    public sealed class ParamCondition
    {
        public const string OpNames = "equals, contains, gt, lt, empty, not_empty";

        public string Parameter { get; private set; }
        public FilterOp Op { get; private set; }
        public object Value { get; private set; }

        private ParamCondition() { }

        public static FilterOp ParseOp(string op)
        {
            string s = (op ?? "").Trim().ToLowerInvariant();
            switch (s)
            {
                case "equals": return FilterOp.EqualTo;
                case "contains": return FilterOp.Contains;
                case "gt": return FilterOp.GreaterThan;
                case "lt": return FilterOp.LessThan;
                case "empty": return FilterOp.Empty;
                case "not_empty": return FilterOp.NotEmpty;
            }
            throw new RpcException(ErrorCodes.InvalidParams, "Unknown filter op '" + op + "'. Use one of: " + OpNames + ".");
        }

        public static ParamCondition Parse(object raw)
        {
            var d = raw as Dictionary<string, object>;
            if (d == null) { throw new RpcException(ErrorCodes.InvalidParams, "'parameter_filter' must be an object {parameter, op, value}."); }
            foreach (string key in d.Keys)
            {
                if (key != "parameter" && key != "op" && key != "value")
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown key '" + key + "' in parameter_filter. Expected: parameter, op, value.");
                }
            }
            object name, op, value;
            d.TryGetValue("parameter", out name);
            d.TryGetValue("op", out op);
            d.TryGetValue("value", out value);
            string pname = name as string;
            if (string.IsNullOrWhiteSpace(pname)) { throw new RpcException(ErrorCodes.InvalidParams, "parameter_filter.parameter must be a parameter name."); }
            if (!(op is string)) { throw new RpcException(ErrorCodes.InvalidParams, "parameter_filter.op is required. Use one of: " + OpNames + "."); }

            FilterOp o = ParseOp((string)op);
            if (o == FilterOp.Empty || o == FilterOp.NotEmpty)
            {
                if (value != null) { throw new RpcException(ErrorCodes.InvalidParams, "parameter_filter.value must be left out for op '" + ((string)op).Trim() + "'."); }
            }
            else
            {
                if (!(value is string || value is long || value is double || value is bool))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "parameter_filter.value must be a string, a number or true/false for op '" + ((string)op).Trim() + "'.");
                }
                if ((o == FilterOp.GreaterThan || o == FilterOp.LessThan) && !IsNumber(value))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Ops gt and lt compare numbers: parameter_filter.value must be a number.");
                }
            }
            return new ParamCondition { Parameter = pname.Trim(), Op = o, Value = value };
        }

        /// <summary>
        /// Does a parameter value satisfy the condition? <paramref name="actual"/> is null (no value), string, long, double or bool,
        /// already in contract units (lengths in mm). A missing parameter (null) is "empty" and matches nothing else.
        /// </summary>
        public bool Matches(object actual)
        {
            bool isEmpty = actual == null || (actual is string && ((string)actual).Length == 0);
            switch (Op)
            {
                case FilterOp.Empty: return isEmpty;
                case FilterOp.NotEmpty: return !isEmpty;
            }
            if (actual == null) { return false; }

            switch (Op)
            {
                case FilterOp.Contains:
                    return Text(actual).IndexOf(Text(Value), StringComparison.OrdinalIgnoreCase) >= 0;

                case FilterOp.GreaterThan:
                {
                    double a;
                    return AsNumber(actual, out a) && a > AsNumber(Value);
                }
                case FilterOp.LessThan:
                {
                    double a;
                    return AsNumber(actual, out a) && a < AsNumber(Value);
                }
                default: // Equals
                {
                    if (actual is bool)
                    {
                        bool b;
                        return BoolOf(Value, out b) && b == (bool)actual;
                    }
                    double x, y;
                    if (AsNumber(actual, out x))
                    {
                        return TryNumber(Value, out y) && Math.Abs(x - y) <= 1e-6;
                    }
                    return string.Equals(Text(actual), Text(Value), StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        private static bool IsNumber(object v) { return v is long || v is double; }

        private static double AsNumber(object v)
        {
            double d;
            TryNumber(v, out d);
            return d;
        }

        private static bool AsNumber(object v, out double d)
        {
            d = 0;
            if (v is long) { d = (long)v; return true; }
            if (v is double) { d = (double)v; return true; }
            return false;
        }

        private static bool TryNumber(object v, out double d)
        {
            if (AsNumber(v, out d)) { return true; }
            string s = v as string;
            return s != null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        private static bool BoolOf(object v, out bool b)
        {
            b = false;
            if (v is bool) { b = (bool)v; return true; }
            string s = v as string;
            if (s == null) { return false; }
            s = s.Trim().ToLowerInvariant();
            if (s == "true" || s == "yes") { b = true; return true; }
            if (s == "false" || s == "no") { b = false; return true; }
            return false;
        }

        private static string Text(object v)
        {
            if (v is double) { return ((double)v).ToString("R", CultureInfo.InvariantCulture); }
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        }
    }

    /// <summary>How the AI may name a Revit category: the BuiltInCategory enum name (OST_Walls, Walls) or the display name (Walls, Structural Columns).</summary>
    public static class CategoryNames
    {
        /// <summary>BuiltInCategory enum names to try for the text, most specific first. Pure string logic.</summary>
        public static List<string> EnumCandidates(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) { return result; }
            string t = text.Trim();
            Add(result, t);
            string compact = t.Replace(" ", "").Replace("-", "_");
            Add(result, compact);
            if (!compact.StartsWith("OST_", StringComparison.OrdinalIgnoreCase))
            {
                Add(result, "OST_" + compact);
                // Display names are plural ("Structural Columns"); also try the underscore form ("Structural_Columns").
                Add(result, "OST_" + t.Replace(" ", "_"));
            }
            return result;
        }

        private static void Add(List<string> list, string s)
        {
            foreach (string e in list) { if (string.Equals(e, s, StringComparison.OrdinalIgnoreCase)) { return; } }
            list.Add(s);
        }
    }

    public struct Rgb
    {
        public readonly byte R, G, B;
        public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }

        public string ToHex()
        {
            return "#" + R.ToString("X2", CultureInfo.InvariantCulture) + G.ToString("X2", CultureInfo.InvariantCulture) + B.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Accepts "#RRGGBB", "RRGGBB", "#RGB" or "r,g,b" (0..255). Null when it is none of these.</summary>
        public static Rgb? Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) { return null; }
            string s = text.Trim();
            if (s.IndexOf(',') >= 0)
            {
                string[] parts = s.Split(',');
                if (parts.Length != 3) { return null; }
                var v = new byte[3];
                for (int i = 0; i < 3; i++)
                {
                    int n;
                    if (!int.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 0 || n > 255) { return null; }
                    v[i] = (byte)n;
                }
                return new Rgb(v[0], v[1], v[2]);
            }
            if (s.StartsWith("#", StringComparison.Ordinal)) { s = s.Substring(1); }
            if (s.Length == 3) { s = "" + s[0] + s[0] + s[1] + s[1] + s[2] + s[2]; }
            if (s.Length != 6) { return null; }
            int rgb;
            if (!int.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb)) { return null; }
            return new Rgb((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
        }
    }

    /// <summary>Assigns one distinct colour to every distinct value (colour-by-parameter). Deterministic: the same values always get the same colours.</summary>
    public static class ColorPalette
    {
        public const string EmptyLabel = "(empty)";
        public const int MaxGroups = 50;

        private static readonly Rgb[] Base =
        {
            new Rgb(230, 25, 75), new Rgb(60, 180, 75), new Rgb(0, 130, 200), new Rgb(245, 130, 48),
            new Rgb(145, 30, 180), new Rgb(70, 240, 240), new Rgb(240, 50, 230), new Rgb(210, 245, 60),
            new Rgb(0, 128, 128), new Rgb(170, 110, 40), new Rgb(128, 0, 0), new Rgb(0, 0, 128)
        };

        /// <summary>The distinct labels in the order colours are given: sorted ignoring case, the empty label last.</summary>
        public static List<string> DistinctLabels(IEnumerable<string> values)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            bool hasEmpty = false;
            foreach (string v in values)
            {
                if (string.IsNullOrWhiteSpace(v)) { hasEmpty = true; continue; }
                string t = v.Trim();
                if (seen.Add(t)) { list.Add(t); }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            if (hasEmpty) { list.Add(EmptyLabel); }
            return list;
        }

        /// <summary>Colour for the n-th label (0-based): the base palette first, then golden-ratio hues so colours never repeat.</summary>
        public static Rgb ColorAt(int index)
        {
            if (index < 0) { throw new ArgumentOutOfRangeException("index"); }
            if (index < Base.Length) { return Base[index]; }
            int k = index - Base.Length;
            double hue = (k * 0.618033988749895 + 0.11) % 1.0;
            double sat = (k % 2 == 0) ? 0.65 : 0.9;
            double val = (k % 3 == 0) ? 0.95 : 0.75;
            return FromHsv(hue * 360.0, sat, val);
        }

        /// <summary>Maps each distinct label to its colour. Throws InvalidParams when there are more than <see cref="MaxGroups"/> distinct values.</summary>
        public static List<KeyValuePair<string, Rgb>> Assign(IEnumerable<string> values)
        {
            List<string> labels = DistinctLabels(values);
            if (labels.Count > MaxGroups)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "The parameter has " + labels.Count + " distinct values; at most " + MaxGroups
                    + " can get their own colour. Pick a parameter with fewer values or narrow the elements.");
            }
            var result = new List<KeyValuePair<string, Rgb>>();
            for (int i = 0; i < labels.Count; i++) { result.Add(new KeyValuePair<string, Rgb>(labels[i], ColorAt(i))); }
            return result;
        }

        internal static Rgb FromHsv(double h, double s, double v)
        {
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }
    }

    /// <summary>Keeps text fields of results bounded.</summary>
    public static class TextLimit
    {
        public static string Cap(string s, int max)
        {
            if (s == null) { return null; }
            if (s.Length <= max) { return s; }
            return s.Substring(0, Math.Max(0, max - 1)) + "…";
        }
    }
}
