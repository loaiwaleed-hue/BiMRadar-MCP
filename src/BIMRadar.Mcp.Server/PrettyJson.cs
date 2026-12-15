using System.Collections;
using System.Collections.Generic;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>Indented JSON for the human-readable text part of tool results.</summary>
    internal static class PrettyJson
    {
        internal static string Format(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value, 0);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object v, int level)
        {
            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) { sb.Append(",\n"); }
                    first = false;
                    Indent(sb, level + 1);
                    sb.Append(Json.Serialize(kv.Key)).Append(": ");
                    Write(sb, kv.Value, level + 1);
                }
                sb.Append('\n');
                Indent(sb, level);
                sb.Append('}');
                return;
            }

            var seq = v as IEnumerable;
            if (seq != null && !(v is string))
            {
                var items = new List<object>();
                foreach (object o in seq) { items.Add(o); }
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) { sb.Append(",\n"); }
                    Indent(sb, level + 1);
                    Write(sb, items[i], level + 1);
                }
                sb.Append('\n');
                Indent(sb, level);
                sb.Append(']');
                return;
            }

            sb.Append(Json.Serialize(v));
        }

        private static void Indent(StringBuilder sb, int level)
        {
            sb.Append(' ', level * 2);
        }
    }
}
