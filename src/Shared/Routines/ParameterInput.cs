using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>
    /// What the ribbon's parameter dialog does with what a person typed. Revit-free. The dialog gives one field value per parameter
    /// (text for every type except bool, which is a check box) and this turns it into the "given" value that <see cref="ParameterBinder"/> takes,
    /// so the dialog, run_routine and the saved-defaults file all agree on what a value means.
    /// </summary>
    public static class ParameterInput
    {
        /// <summary>
        /// Makes typed text easier on a person: Arabic-Indic and Persian digits become 0-9, the Arabic decimal separator becomes a dot, a single decimal comma
        /// becomes a dot ("1,5" is 1.5), Arabic and normal thousands separators are dropped, and spaces around are removed. Only for numeric types.
        /// </summary>
        public static string NormalizeNumber(string text)
        {
            if (text == null) { return ""; }
            var sb = new StringBuilder(text.Length);
            foreach (char c in text.Trim())
            {
                if (c >= '٠' && c <= '٩') { sb.Append((char)('0' + (c - '٠'))); }
                else if (c >= '۰' && c <= '۹') { sb.Append((char)('0' + (c - '۰'))); }
                else if (c == '٫') { sb.Append('.'); }                     // Arabic decimal separator
                else if (c == '٬' || c == ' ' || c == ' ') { }   // Arabic thousands separator, no-break spaces
                else if (c == '−') { sb.Append('-'); }                     // typographic minus
                else { sb.Append(c); }
            }
            string s = sb.ToString();
            int comma = s.IndexOf(',');
            if (comma >= 0 && s.IndexOf('.') < 0 && s.IndexOf(',', comma + 1) < 0) { s = s.Replace(',', '.'); }
            return s;
        }

        /// <summary>Id lists: any mix of commas, semicolons, spaces and line breaks between ids, digits normalised like numbers.</summary>
        public static string NormalizeIds(string text)
        {
            if (text == null) { return ""; }
            var sb = new StringBuilder();
            foreach (char c in text)
            {
                if (c >= '٠' && c <= '٩') { sb.Append((char)('0' + (c - '٠'))); }
                else if (c >= '۰' && c <= '۹') { sb.Append((char)('0' + (c - '۰'))); }
                else if (c == '،' || c == '؛') { sb.Append(','); }   // Arabic comma and semicolon
                else { sb.Append(c); }
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// The text a field starts with: the saved last-used value when there is one that still fits the definition, else the definition's default, else empty.
        /// For a bool use <see cref="InitialBool"/>.
        /// </summary>
        public static string InitialText(RoutineParameter p, object saved)
        {
            object raw = saved != null && IsUsable(p, saved) ? saved : p.Default;
            return Display(p, raw);
        }

        public static bool InitialBool(RoutineParameter p, object saved)
        {
            object raw = saved != null && IsUsable(p, saved) ? saved : p.Default;
            if (raw is bool) { return (bool)raw; }
            string s = raw as string;
            return s != null && string.Equals(s.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUsable(RoutineParameter p, object saved)
        {
            object given; string error;
            return TryRead(p, saved, out given, out error);
        }

        /// <summary>A default or saved value as the text a person sees (numbers with a dot, lists as "1, 2").</summary>
        public static string Display(RoutineParameter p, object raw)
        {
            if (raw == null) { return ""; }
            if (raw is bool) { return (bool)raw ? "true" : "false"; }
            if (raw is string) { return (string)raw; }
            if (raw is long || raw is int) { return Convert.ToString(raw, CultureInfo.InvariantCulture); }
            if (raw is double) { return ((double)raw).ToString("R", CultureInfo.InvariantCulture); }
            var list = raw as IEnumerable;
            if (list != null)
            {
                var parts = new List<string>();
                foreach (object o in list) { parts.Add(Display(p, o)); }
                return string.Join(", ", parts.ToArray());
            }
            return Convert.ToString(raw, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Reads one field. <paramref name="field"/> is a string (any type) or a bool (bool type). On success <paramref name="given"/> is the value to pass on
        /// (null = "not given", the routine's default applies). On failure it is false and <paramref name="error"/> is one short sentence for that field.
        /// Rules: a string parameter keeps what was typed (an empty box is an empty text, so a default can be cleared on purpose);
        /// every other type treats an empty box as "not given"; a required parameter must have something.
        /// </summary>
        public static bool TryRead(RoutineParameter p, object field, out object given, out string error)
        {
            given = null;
            error = null;

            if (p.Type == RoutineParamType.Bool)
            {
                if (field is bool) { given = field; return true; }
                string b = (field as string ?? "").Trim();
                if (b.Length == 0)
                {
                    if (p.Required && p.Default == null) { error = "required"; return false; }
                    return true;
                }
                object conv; string err;
                if (!ParameterBinder.TryConvert(p, b, out conv, out err)) { error = err; return false; }
                given = conv;
                return true;
            }

            string text = field as string;
            if (text == null)
            {
                if (field == null) { text = ""; }
                else if (field is bool) { error = "expected " + Describe(p); return false; }
                else { text = Display(p, field); }
            }

            if (p.Type == RoutineParamType.String)
            {
                if (p.Required && text.Trim().Length == 0) { error = "required"; return false; }
                given = text;
                return true;
            }

            string norm;
            switch (p.Type)
            {
                case RoutineParamType.Number:
                case RoutineParamType.Integer:
                case RoutineParamType.LengthMm:
                case RoutineParamType.ElementId:
                    norm = NormalizeNumber(text);
                    break;
                case RoutineParamType.ElementIds:
                    norm = NormalizeIds(text);
                    break;
                default:
                    norm = text.Trim();
                    break;
            }

            if (norm.Length == 0)
            {
                if (p.Required && p.Default == null) { error = "required"; return false; }
                return true;   // not given: the default (if any) applies
            }

            object converted; string problem;
            if (!ParameterBinder.TryConvert(p, norm, out converted, out problem)) { error = problem; return false; }
            given = norm;      // the cleaned text; the binder converts it again (length_mm to feet) exactly like run_routine does
            return true;
        }

        /// <summary>Reads every field. Returns true when all are fine; <paramref name="errors"/> holds one message per bad parameter name.</summary>
        public static bool ReadAll(IList<RoutineParameter> defs, IDictionary<string, object> fields,
            out Dictionary<string, object> given, out Dictionary<string, string> errors)
        {
            given = new Dictionary<string, object>(StringComparer.Ordinal);
            errors = new Dictionary<string, string>(StringComparer.Ordinal);
            if (defs == null) { return true; }
            foreach (RoutineParameter p in defs)
            {
                object field = null;
                if (fields != null) { fields.TryGetValue(p.Name, out field); }
                object value; string err;
                if (!TryRead(p, field, out value, out err)) { errors[p.Name] = err; continue; }
                if (value != null) { given[p.Name] = value; }
            }
            return errors.Count == 0;
        }

        /// <summary>A short hint shown next to a field: the unit and the allowed range.</summary>
        public static string Hint(RoutineParameter p)
        {
            string unit = p.Type == RoutineParamType.LengthMm ? "mm" : "";
            string range = "";
            if (p.Min.HasValue && p.Max.HasValue) { range = p.Min.Value.ToString(CultureInfo.InvariantCulture) + " to " + p.Max.Value.ToString(CultureInfo.InvariantCulture); }
            else if (p.Min.HasValue) { range = "at least " + p.Min.Value.ToString(CultureInfo.InvariantCulture); }
            else if (p.Max.HasValue) { range = "at most " + p.Max.Value.ToString(CultureInfo.InvariantCulture); }
            if (unit.Length > 0 && range.Length > 0) { return unit + ", " + range; }
            return unit.Length > 0 ? unit : range;
        }

        private static string Describe(RoutineParameter p)
        {
            switch (p.Type)
            {
                case RoutineParamType.Number: return "a number";
                case RoutineParamType.Integer: return "a whole number";
                case RoutineParamType.LengthMm: return "a length in mm";
                case RoutineParamType.ElementId: return "an element id";
                case RoutineParamType.ElementIds: return "element ids";
                case RoutineParamType.Choice: return "one of the options";
                default: return "text";
            }
        }

        /// <summary>Element ids typed or picked as a list of numbers, as the text a field holds.</summary>
        public static string IdsToText(IEnumerable<long> ids)
        {
            var parts = new List<string>();
            foreach (long id in ids) { parts.Add(id.ToString(CultureInfo.InvariantCulture)); }
            return string.Join(", ", parts.ToArray());
        }
    }
}
