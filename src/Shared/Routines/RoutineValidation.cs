using System;
using System.Collections.Generic;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>Names, slugs and limits. Everything that becomes a folder name or reaches the disk passes through here.</summary>
    public static class RoutineValidation
    {
        public const int MaxIdLength = 64;
        public const int MaxNameLength = 80;
        public const int MaxDescriptionLength = 1000;
        public const int MaxGroupLength = 40;
        public const int MaxAuthorLength = 80;
        public const int MaxParameters = 40;
        public const int MaxOptions = 100;
        public const int MaxOptionLength = 80;
        public const int MaxCodeChars = 200000;

        private static readonly string[] ReservedNames =
        {
            "con", "prn", "aux", "nul",
            "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
            "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
        };

        /// <summary>
        /// A slug is 1 to 64 characters: lower-case letters and digits, with single hyphens between them (no leading or trailing hyphen),
        /// and not a reserved Windows device name. It is the folder name, so it can never contain a path separator, a dot or a drive letter.
        /// </summary>
        public static bool IsValidSlug(string id)
        {
            return SlugProblem(id) == null;
        }

        public static string SlugProblem(string id)
        {
            if (string.IsNullOrEmpty(id)) { return "the id is empty"; }
            if (id.Length > MaxIdLength) { return "the id is longer than " + MaxIdLength + " characters"; }
            if (id[0] == '-' || id[id.Length - 1] == '-') { return "the id must not start or end with a hyphen"; }
            bool lastHyphen = false;
            foreach (char c in id)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
                if (!ok) { return "the id may only contain lower-case letters a-z, digits and hyphens (found '" + Printable(c) + "')"; }
                if (c == '-' && lastHyphen) { return "the id must not contain two hyphens in a row"; }
                lastHyphen = c == '-';
            }
            if (Array.IndexOf(ReservedNames, id) >= 0) { return "'" + id + "' is a reserved Windows name"; }
            return null;
        }

        /// <summary>Lower-case, letters and digits only, words joined by single hyphens. Returns "" when nothing usable is left (for example an Arabic-only name): the caller must then ask for an id.</summary>
        public static string Slugify(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) { return ""; }
            var sb = new StringBuilder();
            bool pendingHyphen = false;
            foreach (char raw in name.Trim())
            {
                char c = char.ToLowerInvariant(raw);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    if (pendingHyphen && sb.Length > 0) { sb.Append('-'); }
                    pendingHyphen = false;
                    sb.Append(c);
                }
                else { pendingHyphen = true; }
                if (sb.Length >= MaxIdLength) { break; }
            }
            string s = sb.ToString().TrimEnd('-');
            return IsValidSlug(s) ? s : "";
        }

        /// <summary>A parameter name is a plain identifier (letters, digits, underscore; not starting with a digit), so scripts can use it as written.</summary>
        public static string ParameterNameProblem(string name)
        {
            if (string.IsNullOrEmpty(name)) { return "a parameter has no name"; }
            if (name.Length > 64) { return "parameter name '" + Shorten(name) + "' is longer than 64 characters"; }
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
                bool digit = c >= '0' && c <= '9';
                if (!(letter || (digit && i > 0)))
                {
                    return "parameter name '" + Shorten(name) + "' must use only letters, digits and underscore and must not start with a digit";
                }
            }
            return null;
        }

        /// <summary>All problems with a definition (empty list = fine). Does not touch the disk.</summary>
        public static List<string> Validate(RoutineDefinition d)
        {
            var p = new List<string>();
            if (d == null) { p.Add("no routine"); return p; }

            string slug = SlugProblem(d.Id);
            if (slug != null) { p.Add("id: " + slug); }

            if (string.IsNullOrWhiteSpace(d.Name)) { p.Add("name is required"); }
            else
            {
                if (d.Name.Length > MaxNameLength) { p.Add("name is longer than " + MaxNameLength + " characters"); }
                if (HasControl(d.Name)) { p.Add("name must be one line of plain text"); }
            }
            Limit(p, "description", d.Description, MaxDescriptionLength, true);
            Limit(p, "group", d.Group, MaxGroupLength, false);
            Limit(p, "author", d.Author, MaxAuthorLength, false);
            if (d.Icon != null) { Limit(p, "icon", d.Icon, 120, false); }

            if (string.IsNullOrWhiteSpace(d.Code)) { p.Add("code is empty"); }
            else if (d.Code.Length > MaxCodeChars) { p.Add("code is " + d.Code.Length + " characters; the limit is " + MaxCodeChars); }

            if (!string.IsNullOrEmpty(d.Created) && !IsTimestamp(d.Created)) { p.Add("created is not a UTC timestamp like 2026-12-15T10:30:00Z"); }
            if (!string.IsNullOrEmpty(d.Updated) && !IsTimestamp(d.Updated)) { p.Add("updated is not a UTC timestamp like 2026-12-15T10:30:00Z"); }

            if (d.Parameters == null) { return p; }
            if (d.Parameters.Count > MaxParameters) { p.Add("a routine can have at most " + MaxParameters + " parameters"); }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RoutineParameter param in d.Parameters)
            {
                if (param == null) { p.Add("empty parameter entry"); continue; }
                string np = ParameterNameProblem(param.Name);
                if (np != null) { p.Add(np); continue; }
                if (!seen.Add(param.Name)) { p.Add("parameter '" + param.Name + "' is defined twice (names are not case sensitive)"); continue; }
                ValidateParameter(param, p);
            }
            return p;
        }

        private static void ValidateParameter(RoutineParameter param, List<string> p)
        {
            string who = "parameter '" + param.Name + "': ";
            if (param.Description != null && param.Description.Length > 300) { p.Add(who + "description is longer than 300 characters"); }

            bool numeric = param.Type == RoutineParamType.Number || param.Type == RoutineParamType.Integer || param.Type == RoutineParamType.LengthMm;
            if (!numeric && (param.Min.HasValue || param.Max.HasValue)) { p.Add(who + "min and max only apply to number, integer and length_mm"); }
            if (param.Min.HasValue && param.Max.HasValue && param.Min.Value > param.Max.Value) { p.Add(who + "min is larger than max"); }

            if (param.Type == RoutineParamType.Choice)
            {
                if (param.Options == null || param.Options.Count == 0) { p.Add(who + "a choice needs at least one option"); return; }
                if (param.Options.Count > MaxOptions) { p.Add(who + "at most " + MaxOptions + " options"); }
                var opts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string o in param.Options)
                {
                    if (string.IsNullOrWhiteSpace(o) || o.Length > MaxOptionLength || HasControl(o)) { p.Add(who + "each option must be 1 to " + MaxOptionLength + " characters of plain text"); break; }
                    if (!opts.Add(o)) { p.Add(who + "option '" + Shorten(o) + "' is listed twice"); }
                }
            }
            else if (param.Options != null && param.Options.Count > 0) { p.Add(who + "options only apply to a choice"); }

            if (param.Default != null)
            {
                object ignored; string err;
                if (!ParameterBinder.TryConvert(param, param.Default, out ignored, out err)) { p.Add(who + "the default is not valid: " + err); }
            }
        }

        private static void Limit(List<string> p, string field, string value, int max, bool allowNewlines)
        {
            if (value == null) { return; }
            if (value.Length > max) { p.Add(field + " is longer than " + max + " characters"); }
            if (!allowNewlines && HasControl(value)) { p.Add(field + " must be one line of plain text"); }
        }

        internal static bool HasControl(string s)
        {
            foreach (char c in s) { if (c < ' ' || c == '\u007f') { return true; } }
            return false;
        }

        public static bool IsTimestamp(string s)
        {
            DateTime ignored;
            return DateTime.TryParseExact(s, "yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out ignored);
        }

        public static string Timestamp(DateTime utc)
        {
            return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Printable(char c) { return c < ' ' ? "control character" : c.ToString(); }

        private static string Shorten(string s) { return s.Length <= 40 ? s : s.Substring(0, 40) + "..."; }
    }
}
