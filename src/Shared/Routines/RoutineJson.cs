using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>
    /// routine.json: reading (tolerant of hand edits, strict about what matters) and writing (indented, stable key order, so diffs are small
    /// and a human can edit the file). Keys are snake_case. Unknown keys are ignored when reading (a newer minor addition does not break an older build).
    /// </summary>
    public static class RoutineJson
    {
        // ---------------------------------------------------------------- write

        /// <summary>The metadata as a dictionary in file order (no code: that lives in code.cs).</summary>
        public static Dictionary<string, object> ToDictionary(RoutineDefinition d)
        {
            var o = new Dictionary<string, object>();
            o["format_version"] = d.FormatVersion;
            o["id"] = d.Id;
            o["name"] = d.Name;
            o["description"] = d.Description ?? "";
            o["group"] = d.Group ?? "";
            o["author"] = d.Author ?? "";
            o["modifies_model"] = d.ModifiesModel;
            o["created"] = d.Created ?? "";
            o["updated"] = d.Updated ?? "";
            o["engine_version"] = d.EngineVersion ?? "";
            o["template_version"] = d.TemplateVersion ?? "";
            if (!string.IsNullOrEmpty(d.Icon)) { o["icon"] = d.Icon; }
            var ps = new List<object>();
            foreach (RoutineParameter p in d.Parameters) { ps.Add(p.ToDictionary()); }
            o["parameters"] = ps;
            return o;
        }

        public static string ToJson(RoutineDefinition d)
        {
            return WriteIndented(ToDictionary(d));
        }

        /// <summary>Any JSON value (dictionary, list, scalar) as indented text with a trailing newline, in the same style as routine.json. Key order is the dictionary's order.</summary>
        public static string WriteIndented(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value, int indent)
        {
            var dict = value as Dictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    sb.Append(' ', (indent + 1) * 2).Append(Json.Serialize(kv.Key)).Append(": ");
                    Write(sb, kv.Value, indent + 1);
                    sb.Append(++i < dict.Count ? ",\n" : "\n");
                }
                sb.Append(' ', indent * 2).Append('}');
                return;
            }
            var list = value as IList;
            if (list != null && !(value is string))
            {
                bool allScalar = true;
                foreach (object x in list) { if (x is IDictionary || (x is IList && !(x is string))) { allScalar = false; } }
                if (list.Count == 0) { sb.Append("[]"); return; }
                if (allScalar)
                {
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++) { if (i > 0) { sb.Append(", "); } sb.Append(Json.Serialize(list[i])); }
                    sb.Append(']');
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < list.Count; i++)
                {
                    sb.Append(' ', (indent + 1) * 2);
                    Write(sb, list[i], indent + 1);
                    sb.Append(i + 1 < list.Count ? ",\n" : "\n");
                }
                sb.Append(' ', indent * 2).Append(']');
                return;
            }
            sb.Append(Json.Serialize(value));
        }

        // ---------------------------------------------------------------- read

        /// <summary>
        /// Parses routine.json text and attaches the code. Throws <see cref="RoutineException"/> with a message a person can act on.
        /// Format migration happens here: <c>format_version</c> 1 is the only one so far; a newer file is refused with a clear message.
        /// </summary>
        public static RoutineDefinition FromJson(string json, string code)
        {
            object parsed;
            try { parsed = Json.Parse(json); }
            catch (JsonParseException ex) { throw new RoutineException("routine.json is not valid JSON (" + ex.Message + ")"); }
            var o = parsed as Dictionary<string, object>;
            if (o == null) { throw new RoutineException("routine.json must contain a JSON object"); }

            long format = 1;
            object fv;
            if (o.TryGetValue("format_version", out fv) && fv != null)
            {
                if (!(fv is long)) { throw new RoutineException("format_version must be a whole number"); }
                format = (long)fv;
            }
            else { throw new RoutineException("format_version is missing (this build writes " + RoutineDefinition.CurrentFormat + ")"); }
            if (format > RoutineDefinition.CurrentFormat)
            {
                throw new RoutineException("this routine uses format version " + format + ", newer than this BIMRadar build understands (" + RoutineDefinition.CurrentFormat + "). Update BIMRadar MCP.");
            }
            if (format < 1) { throw new RoutineException("format_version " + format + " is not valid"); }
            // Migration hook: when format 2 exists, upgrade here (format 1 -> 2) before reading the fields below.

            var d = new RoutineDefinition();
            d.FormatVersion = (int)format;
            d.Id = Text(o, "id");
            d.Name = Text(o, "name");
            d.Description = Text(o, "description") ?? "";
            d.Group = Text(o, "group") ?? "";
            d.Author = Text(o, "author") ?? "";
            d.Created = Text(o, "created") ?? "";
            d.Updated = Text(o, "updated") ?? "";
            d.EngineVersion = Text(o, "engine_version") ?? "";
            d.TemplateVersion = Text(o, "template_version") ?? "";
            d.Icon = Text(o, "icon");
            object mm;
            if (o.TryGetValue("modifies_model", out mm) && mm != null)
            {
                if (!(mm is bool)) { throw new RoutineException("modifies_model must be true or false"); }
                d.ModifiesModel = (bool)mm;
            }
            d.Code = code ?? "";

            object plist;
            if (o.TryGetValue("parameters", out plist) && plist != null)
            {
                var items = plist as List<object>;
                if (items == null) { throw new RoutineException("parameters must be a list"); }
                int n = 0;
                foreach (object item in items)
                {
                    n++;
                    var pd = item as Dictionary<string, object>;
                    if (pd == null) { throw new RoutineException("parameter " + n + " must be an object"); }
                    d.Parameters.Add(ParseParameter(pd, n));
                }
            }
            return d;
        }

        /// <summary>Reads one parameter definition (used by routine.json and by the save_routine tool arguments). Throws RoutineException.</summary>
        public static RoutineParameter ParseParameter(Dictionary<string, object> pd, int position)
        {
            string who = "parameter " + position;
            var p = new RoutineParameter();
            p.Name = Text(pd, "name");
            if (p.Name != null) { who = "parameter '" + p.Name + "'"; }
            if (p.Name == null) { throw new RoutineException(who + ": name is required"); }

            string type = Text(pd, "type") ?? "string";
            RoutineParamType t;
            if (!RoutineParameter.TryParseType(type, out t))
            {
                throw new RoutineException(who + ": unknown type '" + type + "'. Types: " + string.Join(", ", RoutineParameter.TypeNames));
            }
            p.Type = t;
            p.Description = Text(pd, "description") ?? "";

            object v;
            if (pd.TryGetValue("required", out v) && v != null)
            {
                if (!(v is bool)) { throw new RoutineException(who + ": required must be true or false"); }
                p.Required = (bool)v;
            }
            if (pd.TryGetValue("default", out v)) { p.Default = v; }
            if (pd.TryGetValue("options", out v) && v != null)
            {
                var opts = v as List<object>;
                if (opts == null) { throw new RoutineException(who + ": options must be a list of text"); }
                foreach (object o in opts)
                {
                    string s = o as string;
                    if (s == null) { throw new RoutineException(who + ": options must be a list of text"); }
                    p.Options.Add(s);
                }
            }
            p.Min = Number(pd, "min", who);
            p.Max = Number(pd, "max", who);
            return p;
        }

        private static double? Number(Dictionary<string, object> o, string key, string who)
        {
            object v;
            if (!o.TryGetValue(key, out v) || v == null) { return null; }
            if (v is long) { return (long)v; }
            if (v is double) { return (double)v; }
            throw new RoutineException(who + ": " + key + " must be a number");
        }

        private static string Text(Dictionary<string, object> o, string key)
        {
            object v;
            if (!o.TryGetValue(key, out v) || v == null) { return null; }
            string s = v as string;
            if (s == null) { throw new RoutineException(key + " must be text"); }
            return s;
        }
    }
}
