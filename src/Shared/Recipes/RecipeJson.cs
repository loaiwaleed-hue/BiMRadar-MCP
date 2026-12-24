using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Recipes
{
    /// <summary>recipe.json: snake_case, indented, stable key order. Unknown top-level keys are ignored, unknown step keys are not.</summary>
    public static class RecipeJson
    {
        private static readonly string[] StepKeys = { "tool", "app", "routine", "store", "arguments", "skip_if_empty", "enabled" };

        public static Dictionary<string, object> ToDictionary(RecipeDefinition d)
        {
            var o = new Dictionary<string, object>();
            o["format_version"] = d.FormatVersion;
            o["id"] = d.Id;
            o["name"] = d.Name;
            o["description"] = d.Description ?? "";
            o["author"] = d.Author ?? "";
            if (!string.IsNullOrEmpty(d.Group)) { o["group"] = d.Group; }
            o["created"] = d.Created ?? "";
            o["updated"] = d.Updated ?? "";
            var parameters = new List<object>();
            foreach (RoutineParameter p in d.Parameters) { parameters.Add(p.ToDictionary()); }
            o["parameters"] = parameters;
            var steps = new List<object>();
            foreach (RecipeStep s in d.Steps) { steps.Add(s.ToDictionary()); }
            o["steps"] = steps;
            return o;
        }

        public static string ToJson(RecipeDefinition d) { return RoutineJson.WriteIndented(ToDictionary(d)); }

        public static RecipeDefinition FromJson(string json)
        {
            object parsed;
            try { parsed = Json.Parse(json); }
            catch (JsonParseException ex) { throw new RecipeException("recipe.json is not valid JSON (" + ex.Message + ")"); }
            var o = parsed as Dictionary<string, object>;
            if (o == null) { throw new RecipeException("recipe.json must contain a JSON object"); }

            object format;
            if (!o.TryGetValue("format_version", out format) || !(format is long) || (long)format < 1)
            {
                throw new RecipeException("format_version is missing or not a positive whole number");
            }
            if ((long)format > RecipeDefinition.CurrentFormat)
            {
                throw new RecipeException("this recipe uses format version " + format + ", newer than this BIMRadar build understands. Update BIMRadar MCP.");
            }
            var d = new RecipeDefinition
            {
                Id = Text(o, "id"),
                Name = Text(o, "name"),
                Description = Text(o, "description") ?? "",
                Author = Text(o, "author") ?? "",
                Group = Text(o, "group") ?? "",
                Created = Text(o, "created") ?? "",
                Updated = Text(o, "updated") ?? ""
            };
            object v;
            o.TryGetValue("parameters", out v);
            d.Parameters = ParseParameters(v);
            o.TryGetValue("steps", out v);
            d.Steps = ParseSteps(v);
            return d;
        }

        public static List<RoutineParameter> ParseParameters(object value)
        {
            var list = new List<RoutineParameter>();
            if (value == null) { return list; }
            var items = value as List<object>;
            if (items == null) { throw new RecipeException("parameters must be a list"); }
            for (int i = 0; i < items.Count; i++)
            {
                var d = items[i] as Dictionary<string, object>;
                if (d == null) { throw new RecipeException("parameter " + (i + 1) + " must be an object"); }
                try { list.Add(RoutineJson.ParseParameter(d, i + 1)); }
                catch (RoutineException ex) { throw new RecipeException(ex.Message); }
            }
            return list;
        }

        public static List<RecipeStep> ParseSteps(object value)
        {
            var items = value as List<object>;
            if (items == null) { throw new RecipeException("steps must be a list"); }
            var steps = new List<RecipeStep>();
            for (int i = 0; i < items.Count; i++)
            {
                string who = "step " + (i + 1);
                var d = items[i] as Dictionary<string, object>;
                if (d == null) { throw new RecipeException(who + " must be an object"); }
                foreach (string key in d.Keys)
                {
                    if (Array.IndexOf(StepKeys, key) < 0) { throw new RecipeException(who + ": unknown key '" + key + "'"); }
                }
                var s = new RecipeStep { Tool = Text(d, "tool"), App = Text(d, "app"), Routine = Text(d, "routine"), Store = Text(d, "store") };
                if (s.Routine != null && s.App == null) { s.App = RecipeStep.Revit; }
                object v;
                if (d.TryGetValue("arguments", out v) && v != null)
                {
                    s.Arguments = v as Dictionary<string, object>;
                    if (s.Arguments == null) { throw new RecipeException(who + ": arguments must be an object"); }
                }
                if (d.TryGetValue("skip_if_empty", out v) && v != null)
                {
                    if (!(v is bool)) { throw new RecipeException(who + ": skip_if_empty must be true or false"); }
                    s.SkipIfEmpty = (bool)v;
                }
                if (d.TryGetValue("enabled", out v) && v != null)
                {
                    if (!(v is bool)) { throw new RecipeException(who + ": enabled must be true or false"); }
                    s.Disabled = !(bool)v;
                }
                steps.Add(s);
            }
            return steps;
        }

        private static string Text(Dictionary<string, object> o, string key)
        {
            object v;
            if (!o.TryGetValue(key, out v) || v == null) { return null; }
            var s = v as string;
            if (s == null) { throw new RecipeException(key + " must be text"); }
            return s;
        }
    }
}
