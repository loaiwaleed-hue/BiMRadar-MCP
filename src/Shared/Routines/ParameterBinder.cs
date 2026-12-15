using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>The outcome of matching the values a caller gave against a routine's parameter definitions.</summary>
    public sealed class BindResult
    {
        /// <summary>Converted values by parameter name, ready for the script's <c>parameters</c>. Only parameters that have a value (given or default) are present.</summary>
        public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.Ordinal);
        public List<string> Errors = new List<string>();
        /// <summary>Names that took their default because no value was given.</summary>
        public List<string> Defaulted = new List<string>();
        public bool Ok { get { return Errors.Count == 0; } }
    }

    /// <summary>
    /// Validates and converts parameter values. Used by run_routine, and by the ribbon's parameter dialog (T10), so both
    /// treat a value the same way. Numbers are invariant culture (a dot is the decimal separator).
    /// </summary>
    public static class ParameterBinder
    {
        public const double MmPerFoot = 304.8;
        private const int MaxIds = 100000;

        public static BindResult Bind(IList<RoutineParameter> definitions, IDictionary<string, object> given)
        {
            var r = new BindResult();
            var defined = new HashSet<string>(StringComparer.Ordinal);
            if (definitions != null) { foreach (RoutineParameter d in definitions) { defined.Add(d.Name); } }

            if (given != null)
            {
                foreach (string key in given.Keys)
                {
                    if (!defined.Contains(key))
                    {
                        r.Errors.Add("unknown parameter '" + key + "'" + (defined.Count == 0 ? " (this routine has no parameters)" : "; defined: " + string.Join(", ", new List<string>(defined).ToArray())));
                    }
                }
            }
            if (definitions == null) { return r; }

            foreach (RoutineParameter p in definitions)
            {
                object raw = null;
                bool has = given != null && given.TryGetValue(p.Name, out raw) && raw != null;
                bool fromDefault = false;
                if (!has && p.Default != null) { raw = p.Default; has = true; fromDefault = true; }
                if (!has)
                {
                    if (p.Required) { r.Errors.Add("missing required parameter '" + p.Name + "' (" + RoutineParameter.TypeName(p.Type) + ")"); }
                    continue;
                }

                object converted; string err;
                if (!TryConvert(p, raw, out converted, out err))
                {
                    r.Errors.Add((fromDefault ? "the default of parameter '" : "parameter '") + p.Name + "'" + (fromDefault ? " is not valid: " : ": ") + err);
                    continue;
                }
                r.Values[p.Name] = converted;
                if (fromDefault) { r.Defaulted.Add(p.Name); }
            }
            return r;
        }

        /// <summary>Converts one raw value (as JSON or a dialog gives it) to the type the script receives. On failure returns false and a short reason.</summary>
        public static bool TryConvert(RoutineParameter p, object raw, out object result, out string error)
        {
            result = null;
            error = null;
            switch (p.Type)
            {
                case RoutineParamType.String:
                    if (raw is string) { result = raw; return true; }
                    if (raw is long || raw is int || raw is double || raw is bool)
                    {
                        result = raw is bool ? ((bool)raw ? "true" : "false") : Convert.ToString(raw, CultureInfo.InvariantCulture);
                        return true;
                    }
                    error = "expected text";
                    return false;

                case RoutineParamType.Number:
                {
                    double d;
                    if (!TryDouble(raw, out d)) { error = "expected a number"; return false; }
                    if (!InRange(p, d, "", out error)) { return false; }
                    result = d;
                    return true;
                }

                case RoutineParamType.Integer:
                {
                    long n;
                    if (!TryLong(raw, out n)) { error = "expected a whole number"; return false; }
                    if (!InRange(p, n, "", out error)) { return false; }
                    result = n;
                    return true;
                }

                case RoutineParamType.Bool:
                {
                    if (raw is bool) { result = raw; return true; }
                    string s = raw as string;
                    if (s != null && string.Equals(s.Trim(), "true", StringComparison.OrdinalIgnoreCase)) { result = true; return true; }
                    if (s != null && string.Equals(s.Trim(), "false", StringComparison.OrdinalIgnoreCase)) { result = false; return true; }
                    error = "expected true or false";
                    return false;
                }

                case RoutineParamType.LengthMm:
                {
                    double mm;
                    if (!TryDouble(raw, out mm)) { error = "expected a length in millimetres (a number)"; return false; }
                    if (!InRange(p, mm, " mm", out error)) { return false; }
                    result = mm / MmPerFoot;   // Revit's internal unit
                    return true;
                }

                case RoutineParamType.ElementId:
                {
                    long id;
                    if (!TryLong(raw, out id)) { error = "expected an element id (a whole number)"; return false; }
                    result = id;
                    return true;
                }

                case RoutineParamType.ElementIds:
                    return TryIdList(raw, out result, out error);

                default: // Choice
                {
                    string s = raw as string;
                    if (s == null) { error = "expected one of: " + string.Join(", ", p.Options.ToArray()); return false; }
                    string t = s.Trim();
                    foreach (string o in p.Options)
                    {
                        if (string.Equals(o, t, StringComparison.OrdinalIgnoreCase)) { result = o; return true; }
                    }
                    error = "'" + (s.Length > 40 ? s.Substring(0, 40) + "..." : s) + "' is not one of: " + string.Join(", ", p.Options.ToArray());
                    return false;
                }
            }
        }

        private static bool InRange(RoutineParameter p, double value, string unit, out string error)
        {
            error = null;
            if (p.Min.HasValue && value < p.Min.Value) { error = "must be at least " + p.Min.Value.ToString(CultureInfo.InvariantCulture) + unit; return false; }
            if (p.Max.HasValue && value > p.Max.Value) { error = "must be at most " + p.Max.Value.ToString(CultureInfo.InvariantCulture) + unit; return false; }
            return true;
        }

        private static bool TryDouble(object raw, out double d)
        {
            d = 0;
            if (raw is long) { d = (long)raw; return true; }
            if (raw is int) { d = (int)raw; return true; }
            if (raw is double) { d = (double)raw; return !double.IsNaN(d) && !double.IsInfinity(d); }
            string s = raw as string;
            if (s != null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { return !double.IsNaN(d) && !double.IsInfinity(d); }
            return false;
        }

        private static bool TryLong(object raw, out long n)
        {
            n = 0;
            if (raw is long) { n = (long)raw; return true; }
            if (raw is int) { n = (int)raw; return true; }
            if (raw is double)
            {
                double d = (double)raw;
                if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d - Math.Round(d)) > 1e-9 || Math.Abs(d) > 9e15) { return false; }
                n = (long)Math.Round(d);
                return true;
            }
            string s = raw as string;
            return s != null && long.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n);
        }

        private static bool TryIdList(object raw, out object result, out string error)
        {
            result = null;
            error = null;
            var ids = new List<object>();
            var items = raw is System.Collections.IDictionary ? null : raw as System.Collections.IEnumerable;
            string text = raw as string;
            if (text != null)
            {
                foreach (string part in text.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    long n;
                    if (!long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) { error = "'" + part + "' is not an element id"; return false; }
                    ids.Add(n);
                }
            }
            else if (items != null)
            {
                foreach (object item in items)
                {
                    long n;
                    if (!TryLong(item, out n)) { error = "the list must hold element ids (whole numbers)"; return false; }
                    ids.Add(n);
                    if (ids.Count > MaxIds) { error = "more than " + MaxIds + " ids"; return false; }
                }
            }
            else if (raw is long || raw is double)
            {
                long n;
                if (!TryLong(raw, out n)) { error = "expected a list of element ids"; return false; }
                ids.Add(n);
            }
            else { error = "expected a list of element ids (or ids separated by commas)"; return false; }
            if (ids.Count > MaxIds) { error = "more than " + MaxIds + " ids"; return false; }
            result = ids;
            return true;
        }
    }
}
