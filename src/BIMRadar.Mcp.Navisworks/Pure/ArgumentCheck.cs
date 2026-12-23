using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Refuses argument names a tool's schema does not list (a typo must never be silently ignored). One place for
    /// every Navisworks tool; nested objects are checked wherever the schema lists their properties.
    /// </summary>
    public static class ArgumentCheck
    {
        public static void Check(Dictionary<string, object> schema, Dictionary<string, object> arguments)
        {
            if (arguments != null) { Object(schema, arguments, ""); }
        }

        private static void Object(Dictionary<string, object> schema, Dictionary<string, object> value, string where)
        {
            var properties = Get(schema, "properties") as Dictionary<string, object>;
            if (properties == null) { return; }
            foreach (var pair in value)
            {
                object child;
                if (!properties.TryGetValue(pair.Key, out child))
                {
                    var names = new List<string>(properties.Keys);
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown argument '" + TextLimit.Cap(where + pair.Key, 80) + "'. Expected: "
                        + (names.Count == 0 ? "no arguments" : string.Join(", ", names.ToArray())) + ".");
                }
                Value(child as Dictionary<string, object>, pair.Value, where + pair.Key);
            }
        }

        private static void Value(Dictionary<string, object> schema, object value, string where)
        {
            if (schema == null) { return; }
            var map = value as Dictionary<string, object>;
            if (map != null) { Object(schema, map, where + "."); return; }
            var list = value as List<object>;
            if (list != null) { Items(Get(schema, "items") as Dictionary<string, object>, list, where); }
        }

        /// <summary>Lists inside lists (OR groups of conditions) use the same item schema at every level.</summary>
        private static void Items(Dictionary<string, object> items, List<object> list, string where)
        {
            if (items == null) { return; }
            for (int i = 0; i < list.Count; i++)
            {
                var inner = list[i] as List<object>;
                if (inner != null)
                {
                    Items(Get(items, "items") as Dictionary<string, object> ?? items, inner, where + "[" + i + "]");
                }
                else { Value(items, list[i], where + "[" + i + "]"); }
            }
        }

        private static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
    }
}
