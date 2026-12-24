using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>One row of the parameter table in Manage, as the person sees it: plain text, friendly type names.</summary>
    public sealed class ParameterRow
    {
        public string Name = "";
        public RoutineParamType Type = RoutineParamType.String;
        /// <summary>Empty = no default. Yes/No uses "Yes" or "No"; Elements are ids separated by commas.</summary>
        public string Default = "";
        public bool Required;
        public string Description = "";
        /// <summary>Choice only: one option per line.</summary>
        public string Options = "";

        /// <summary>What the row was read from: keeps the limits and the stored form of an unchanged default.</summary>
        public RoutineParameter Original;

        public string TypeLabel { get { return ParameterTable.FriendlyName(Type); } }
        public string RequiredLabel { get { return Required ? "Yes" : ""; } }
        public string NameLabel { get { return Name; } }
        public string DefaultLabel { get { return Default; } }
        public string DescriptionLabel { get { return Description; } }
    }

    /// <summary>Between parameter definitions and the table. The person never sees the stored form.</summary>
    public static class ParameterTable
    {
        public static readonly RoutineParamType[] Types =
        {
            RoutineParamType.String, RoutineParamType.Number, RoutineParamType.Integer, RoutineParamType.Bool,
            RoutineParamType.LengthMm, RoutineParamType.ElementId, RoutineParamType.ElementIds, RoutineParamType.Choice
        };

        public static string FriendlyName(RoutineParamType t)
        {
            switch (t)
            {
                case RoutineParamType.Number: return "Number";
                case RoutineParamType.Integer: return "Whole number";
                case RoutineParamType.Bool: return "Yes/No";
                case RoutineParamType.LengthMm: return "Length (mm)";
                case RoutineParamType.ElementId: return "Element";
                case RoutineParamType.ElementIds: return "Elements";
                case RoutineParamType.Choice: return "Choice";
                default: return "Text";
            }
        }

        public static List<ParameterRow> FromParameters(IList<RoutineParameter> parameters)
        {
            var rows = new List<ParameterRow>();
            if (parameters == null) { return rows; }
            foreach (RoutineParameter p in parameters)
            {
                rows.Add(new ParameterRow
                {
                    Name = p.Name, Type = p.Type, Required = p.Required, Description = p.Description ?? "",
                    Default = Text(p, p.Default),
                    Options = string.Join("\n", (p.Options ?? new List<string>()).ToArray()),
                    Original = RoutineEditing.Clone(p)
                });
            }
            return rows;
        }

        /// <summary>A stored value as the person reads it.</summary>
        public static string Text(RoutineParameter p, object raw)
        {
            if (raw == null) { return ""; }
            if (p.Type == RoutineParamType.Bool)
            {
                object b; string err;
                if (ParameterBinder.TryConvert(p, raw, out b, out err)) { return (bool)b ? "Yes" : "No"; }
            }
            return ParameterInput.Display(p, raw);
        }

        public static List<string> OptionsOf(string text)
        {
            var list = new List<string>();
            foreach (string line in (text ?? "").Split('\n'))
            {
                string o = line.Trim();
                if (o.Length > 0) { list.Add(o); }
            }
            return list;
        }

        /// <summary>Typed text as the value that is stored. Empty text gives null (no value).</summary>
        public static bool TryValue(RoutineParameter p, string text, out object value, out string error)
        {
            value = null;
            error = null;
            text = text ?? "";
            if (p.Type == RoutineParamType.String) { value = text.Length == 0 ? null : text; return true; }
            if (text.Trim().Length == 0) { return true; }
            if (p.Type == RoutineParamType.Bool)
            {
                string b = text.Trim();
                if (b.Equals("yes", StringComparison.OrdinalIgnoreCase) || b.Equals("true", StringComparison.OrdinalIgnoreCase)) { value = true; return true; }
                if (b.Equals("no", StringComparison.OrdinalIgnoreCase) || b.Equals("false", StringComparison.OrdinalIgnoreCase)) { value = false; return true; }
                error = "Write Yes or No.";
                return false;
            }
            string norm = p.Type == RoutineParamType.ElementIds ? ParameterInput.NormalizeIds(text)
                : p.Type == RoutineParamType.Choice ? text.Trim() : ParameterInput.NormalizeNumber(text);
            object converted; string problem;
            if (!ParameterBinder.TryConvert(p, norm, out converted, out problem))
            {
                error = char.ToUpperInvariant(problem[0]) + problem.Substring(1) + ".";
                return false;
            }
            switch (p.Type)
            {
                case RoutineParamType.LengthMm: value = Number(norm); break;
                case RoutineParamType.Number: value = Number(norm); break;
                default: value = converted; break;   // whole number, element(s), choice
            }
            return true;
        }

        private static object Number(string text)
        {
            long n;
            if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) { return n; }
            return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>One row as a definition; null and a sentence when something is wrong with it.</summary>
        public static RoutineParameter ToParameter(ParameterRow row, out string error)
        {
            var p = new RoutineParameter
            {
                Name = (row.Name ?? "").Trim(), Type = row.Type, Required = row.Required, Description = (row.Description ?? "").Trim()
            };
            error = RoutineValidation.ParameterNameProblem(p.Name);
            if (error != null) { error = Sentence(error); return null; }
            if (p.Type == RoutineParamType.Choice)
            {
                p.Options = OptionsOf(row.Options);
                if (p.Options.Count == 0) { error = "A choice needs at least one option (one per line)."; return null; }
            }
            bool numeric = p.Type == RoutineParamType.Number || p.Type == RoutineParamType.Integer || p.Type == RoutineParamType.LengthMm;
            RoutineParameter o = row.Original;
            if (numeric && o != null) { p.Min = o.Min; p.Max = o.Max; }

            if (o != null && o.Type == p.Type && o.Default != null && Text(o, o.Default) == row.Default) { p.Default = o.Default; }
            else
            {
                object value; string problem;
                if (!TryValue(p, row.Default, out value, out problem)) { error = "Default: " + problem; return null; }
                p.Default = value;
            }
            // The same rules the store applies (limits, options listed twice, default out of range ...).
            List<string> all = RoutineValidation.Validate(new RoutineDefinition { Id = "x", Name = "x", Code = "-", Parameters = { p } });
            if (all.Count > 0) { error = Sentence(all[0]); return null; }
            return p;
        }

        public static bool TryBuild(IList<ParameterRow> rows, out List<RoutineParameter> parameters, out string error)
        {
            parameters = new List<RoutineParameter>();
            error = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows.Count; i++)
            {
                string problem;
                RoutineParameter p = ToParameter(rows[i], out problem);
                if (p == null) { error = "Parameter " + (i + 1) + " (" + rows[i].Name + "): " + problem; return false; }
                if (!seen.Add(p.Name)) { error = "Two parameters are called '" + p.Name + "'."; return false; }
                parameters.Add(p);
            }
            if (parameters.Count > RoutineValidation.MaxParameters) { error = "At most " + RoutineValidation.MaxParameters + " parameters."; return false; }
            return true;
        }

        private static string Sentence(string s)
        {
            s = char.ToUpperInvariant(s[0]) + s.Substring(1);
            return s.EndsWith(".", StringComparison.Ordinal) ? s : s + ".";
        }
    }
}
