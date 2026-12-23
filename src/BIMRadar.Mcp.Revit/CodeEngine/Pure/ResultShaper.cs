using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>Lets the host turn its own types (Revit ElementId, XYZ ...) into plain JSON values.</summary>
    public interface IValueConverter
    {
        /// <summary>True when the value was handled; converted may be any plain value (it is shaped again).</summary>
        bool TryConvert(object value, out object converted);
    }

    public sealed class ShapeLimits
    {
        public int MaxDepth = 8;
        public int MaxItems = 500;
        public int MaxStringChars = 4000;
        /// <summary>Most values (at any depth) one result may hold, so nesting cannot multiply the per-list limit.</summary>
        public int MaxNodes = 50000;
        /// <summary>Longest JSON text a result may have; bigger results are replaced by a short preview.</summary>
        public int MaxJsonChars = 100000;
    }

    public sealed class ShapedValue
    {
        public object Value;        // null, bool, number, string, Dictionary&lt;string, object&gt; or List&lt;object&gt;
        public bool Truncated;
        public int JsonLength;
    }

    /// <summary>
    /// Turns whatever a script returns into a bounded value the in-repo Json writer accepts: numbers, strings, lists and
    /// dictionaries are kept, anonymous objects become dictionaries of their properties, enums and other unknown objects
    /// become text, collections and strings are cut at the limits.
    /// </summary>
    public static class ResultShaper
    {
        public static ShapedValue Shape(object value, IValueConverter converter, ShapeLimits limits)
        {
            if (limits == null) { limits = new ShapeLimits(); }
            var state = new State { Converter = converter, Limits = limits };
            object shaped = Convert(value, 0, state);

            string json;
            try { json = Json.Serialize(shaped); }
            catch (Exception ex) { json = Json.Serialize("(result could not be written as JSON: " + ex.Message + ")"); shaped = null; }

            if (json.Length > limits.MaxJsonChars)
            {
                int keep = Math.Min(2000, json.Length);
                var d = new Dictionary<string, object>();
                d["truncated"] = true;
                d["jsonChars"] = json.Length;
                d["note"] = "The result is larger than " + limits.MaxJsonChars + " characters of JSON, so only the start is shown. Return less (a count, the first items, or a summary).";
                d["preview"] = json.Substring(0, keep);
                return new ShapedValue { Value = d, Truncated = true, JsonLength = json.Length };
            }
            return new ShapedValue { Value = shaped, Truncated = state.Truncated, JsonLength = json.Length };
        }

        private sealed class State
        {
            public IValueConverter Converter;
            public ShapeLimits Limits;
            public bool Truncated;
            public int Nodes;
        }

        private static object Convert(object v, int depth, State st)
        {
            if (v == null) { return null; }
            if (depth > st.Limits.MaxDepth) { st.Truncated = true; return "(nested too deep)"; }
            if (++st.Nodes > st.Limits.MaxNodes) { st.Truncated = true; return "(result too large)"; }

            string s = v as string;
            if (s != null) { return Cut(s, st); }
            if (v is bool || v is long || v is int || v is short || v is byte || v is sbyte || v is ushort || v is uint || v is ulong) { return v; }
            if (v is double || v is float || v is decimal) { return v; }
            if (v is char) { return v.ToString(); }
            if (v is Enum) { return v.ToString(); }
            if (v is DateTime) { return v; }
            if (v is Guid) { return v.ToString(); }
            if (v is TimeSpan) { return ((TimeSpan)v).ToString("c", CultureInfo.InvariantCulture); }

            if (st.Converter != null)
            {
                object converted;
                bool handled;
                try { handled = st.Converter.TryConvert(v, out converted); }
                catch (Exception) { handled = false; converted = null; }
                if (handled) { return Convert(converted, depth + 1, st); }
            }

            var generic = v as IDictionary<string, object>;
            if (generic != null)
            {
                var d = new Dictionary<string, object>();
                foreach (KeyValuePair<string, object> kv in generic)
                {
                    if (d.Count >= st.Limits.MaxItems) { st.Truncated = true; d["..."] = "(more entries not shown)"; break; }
                    d[kv.Key] = Convert(kv.Value, depth + 1, st);
                }
                return d;
            }

            var dict = v as IDictionary;
            if (dict != null)
            {
                var d = new Dictionary<string, object>();
                foreach (DictionaryEntry kv in dict)
                {
                    if (d.Count >= st.Limits.MaxItems) { st.Truncated = true; d["..."] = "(more entries not shown)"; break; }
                    d[KeyText(kv.Key)] = Convert(kv.Value, depth + 1, st);
                }
                return d;
            }

            var seq = v as IEnumerable;
            if (seq != null)
            {
                var list = new List<object>();
                foreach (object item in seq)
                {
                    if (list.Count >= st.Limits.MaxItems) { st.Truncated = true; list.Add("(more items not shown)"); break; }
                    list.Add(Convert(item, depth + 1, st));
                }
                return list;
            }

            if (IsAnonymous(v.GetType()))
            {
                var d = new Dictionary<string, object>();
                foreach (PropertyInfo p in v.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (p.GetIndexParameters().Length > 0) { continue; }
                    if (d.Count >= st.Limits.MaxItems) { st.Truncated = true; d["..."] = "(more entries not shown)"; break; }
                    object value;
                    try { value = p.GetValue(v, null); }
                    catch (Exception ex) { value = "(error: " + (ex.InnerException ?? ex).GetType().Name + ")"; }
                    d[p.Name] = Convert(value, depth + 1, st);
                }
                return d;
            }

            string text;
            try { text = v.ToString(); }
            catch (Exception) { text = v.GetType().Name; }
            return Cut(text ?? "", st);
        }

        /// <summary>
        /// The compiler's "new { a, b }" types. Only these are reflected over: a general object (a Revit API object in
        /// particular) can have getters that throw, do work or lead into a huge graph.
        /// </summary>
        private static bool IsAnonymous(Type t)
        {
            return t.Name.Contains("AnonymousType") && t.IsDefined(typeof(CompilerGeneratedAttribute), false);
        }

        private static string KeyText(object key)
        {
            return key == null ? "null" : System.Convert.ToString(key, CultureInfo.InvariantCulture);
        }

        private static string Cut(string s, State st)
        {
            if (s.Length <= st.Limits.MaxStringChars) { return s; }
            st.Truncated = true;
            return s.Substring(0, st.Limits.MaxStringChars) + "... (" + (s.Length - st.Limits.MaxStringChars) + " more characters)";
        }
    }
}
