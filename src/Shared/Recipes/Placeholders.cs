using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Shared.Recipes
{
    /// <summary>What one {{...}} points at: a recipe parameter, or a value in the result of an earlier step.</summary>
    public sealed class RecipeReference
    {
        public string Text;
        public string Parameter;
        /// <summary>1-based; 0 for a parameter.</summary>
        public int Step;
        /// <summary>Below the step's result: string keys and int list indexes.</summary>
        public List<object> Path = new List<object>();
    }

    /// <summary>A reference that has no value at run time.</summary>
    public sealed class UnresolvedException : Exception
    {
        public readonly RecipeReference Reference;
        public UnresolvedException(RecipeReference reference, string message) : base(message) { Reference = reference; }
    }

    /// <summary>
    /// {{name}} and {{steps.N.result.key[0].key}}. Text substitution into argument VALUES only: nothing is evaluated,
    /// keys are never substituted, and a substituted value is never looked at again, so a value that itself contains
    /// {{...}} stays as it is.
    /// </summary>
    public static class Placeholders
    {
        private const int MaxDepth = 16;

        private static readonly Regex StepShape = new Regex(
            @"^steps\.([1-9][0-9]?)\.result((?:\.[A-Za-z0-9_\-]+|\[[0-9]{1,5}\])*)$", RegexOptions.CultureInvariant);
        private static readonly Regex NameShape = new Regex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant);
        private static readonly Regex PathPart = new Regex(@"\.([A-Za-z0-9_\-]+)|\[([0-9]+)\]", RegexOptions.CultureInvariant);

        /// <summary>The literal texts and references of a string, in order. Throws on a malformed placeholder.</summary>
        public static List<object> Split(string text)
        {
            var parts = new List<object>();
            int at = 0;
            while (at < text.Length)
            {
                int open = text.IndexOf("{{", at, StringComparison.Ordinal);
                if (open < 0) { parts.Add(text.Substring(at)); break; }
                if (open > at) { parts.Add(text.Substring(at, open - at)); }
                int close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
                if (close < 0) { throw new RecipeException("'{{' without '}}' in \"" + Short(text) + "\""); }
                parts.Add(Parse(text.Substring(open + 2, close - open - 2).Trim()));
                at = close + 2;
            }
            return parts;
        }

        private static RecipeReference Parse(string expression)
        {
            Match m = StepShape.Match(expression);
            if (m.Success)
            {
                var r = new RecipeReference { Text = expression, Step = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) };
                foreach (Match part in PathPart.Matches(m.Groups[2].Value))
                {
                    if (part.Groups[1].Success) { r.Path.Add(part.Groups[1].Value); }
                    else { r.Path.Add(int.Parse(part.Groups[2].Value, CultureInfo.InvariantCulture)); }
                }
                return r;
            }
            if (NameShape.IsMatch(expression)) { return new RecipeReference { Text = expression, Parameter = expression }; }
            throw new RecipeException("'{{" + Short(expression) + "}}' is not a placeholder: use {{name}} or {{steps.N.result.path}}");
        }

        /// <summary>Every reference in an argument tree. Throws on malformed placeholders, placeholders in keys and very deep trees.</summary>
        public static List<RecipeReference> All(object value)
        {
            var found = new List<RecipeReference>();
            Collect(value, found, 0);
            return found;
        }

        private static void Collect(object value, List<RecipeReference> found, int depth)
        {
            if (depth > MaxDepth) { throw new RecipeException("arguments are nested too deeply"); }
            var text = value as string;
            if (text != null)
            {
                foreach (object part in Split(text))
                {
                    var r = part as RecipeReference;
                    if (r != null) { found.Add(r); }
                }
                return;
            }
            var map = value as Dictionary<string, object>;
            if (map != null)
            {
                foreach (var kv in map)
                {
                    if (kv.Key.IndexOf("{{", StringComparison.Ordinal) >= 0) { throw new RecipeException("placeholders are not allowed in argument names"); }
                    Collect(kv.Value, found, depth + 1);
                }
                return;
            }
            var list = value as List<object>;
            if (list != null)
            {
                foreach (object item in list) { Collect(item, found, depth + 1); }
            }
        }

        private sealed class Omit
        {
            internal static readonly Omit Value = new Omit();
        }

        /// <summary>
        /// A copy of the arguments with every placeholder filled in. A string that is exactly one placeholder takes the
        /// value with its type; inside longer text only plain values fit. A parameter without any value removes the
        /// argument (or list item) that consists of it alone.
        /// </summary>
        /// <param name="lookup">Returns the value; false when a parameter has none; throws UnresolvedException otherwise.</param>
        public static Dictionary<string, object> Resolve(Dictionary<string, object> arguments, Lookup lookup)
        {
            return (Dictionary<string, object>)Fill(arguments, lookup);
        }

        public delegate bool Lookup(RecipeReference reference, out object value);

        private static object Fill(object value, Lookup lookup)
        {
            var text = value as string;
            if (text != null) { return FillText(text, lookup); }
            var map = value as Dictionary<string, object>;
            if (map != null)
            {
                var copy = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var kv in map)
                {
                    object filled = Fill(kv.Value, lookup);
                    if (!(filled is Omit)) { copy[kv.Key] = filled; }
                }
                return copy;
            }
            var list = value as List<object>;
            if (list != null)
            {
                var copy = new List<object>();
                foreach (object item in list)
                {
                    object filled = Fill(item, lookup);
                    if (!(filled is Omit)) { copy.Add(filled); }
                }
                return copy;
            }
            return value;
        }

        private static object FillText(string text, Lookup lookup)
        {
            List<object> parts = Split(text);
            var only = parts.Count == 1 ? parts[0] as RecipeReference : null;
            if (only != null)
            {
                object v;
                if (!lookup(only, out v)) { return Omit.Value; }
                // A private copy, so that a later change to the arguments cannot change a stored result.
                return v == null || v is string ? v : Json.Parse(Json.Serialize(v));
            }
            var sb = new StringBuilder();
            foreach (object part in parts)
            {
                var r = part as RecipeReference;
                if (r == null) { sb.Append((string)part); continue; }
                object v;
                if (!lookup(r, out v)) { throw new UnresolvedException(r, "'" + r.Text + "' has no value, so it cannot be part of a longer text"); }
                if (v == null || v is IDictionary || (v is IEnumerable && !(v is string)))
                {
                    throw new UnresolvedException(r, "'" + r.Text + "' is not a single value, so it cannot be part of a longer text");
                }
                sb.Append(v is bool ? ((bool)v ? "true" : "false") : Convert.ToString(v, CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Follows dictionary keys and list indexes of parsed JSON; nothing else is reachable.</summary>
        public static bool TryFollow(object root, IList<object> path, out object value)
        {
            value = root;
            foreach (object step in path)
            {
                var key = step as string;
                if (key != null)
                {
                    var map = value as Dictionary<string, object>;
                    if (map == null || !map.TryGetValue(key, out value)) { value = null; return false; }
                }
                else
                {
                    var list = value as List<object>;
                    int index = (int)step;
                    if (list == null || index >= list.Count) { value = null; return false; }
                    value = list[index];
                }
            }
            return true;
        }

        private static string Short(string s) { return s.Length <= 60 ? s : s.Substring(0, 60) + "..."; }
    }
}
