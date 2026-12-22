using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The id of one model item (docs/decisions/N1b-item-ids.md): its InstanceGuid when it has one, otherwise
    /// "path:&lt;model index&gt;/&lt;child index&gt;/...", all indexes starting at 0.
    /// </summary>
    public sealed class ItemId
    {
        public const string PathPrefix = "path:";
        public const int MaxPathLength = 128;

        public Guid Guid { get; private set; }
        /// <summary>Model index then child indexes; null for a GUID id.</summary>
        public int[] Path { get; private set; }

        public bool IsPath { get { return Path != null; } }

        private ItemId() { }

        public static string FromGuid(Guid guid) { return guid.ToString("D"); }

        public static string FromPath(IList<int> path)
        {
            if (path == null || path.Count == 0) { throw new ArgumentException("A path needs at least the model index."); }
            var sb = new StringBuilder(PathPrefix);
            for (int i = 0; i < path.Count; i++)
            {
                if (i > 0) { sb.Append('/'); }
                sb.Append(path[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static ItemId Parse(string text)
        {
            string s = (text ?? "").Trim();
            if (s.StartsWith(PathPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = s.Substring(PathPrefix.Length).Split('/');
                if (parts.Length <= MaxPathLength)
                {
                    var path = new int[parts.Length];
                    bool ok = true;
                    for (int i = 0; i < parts.Length && ok; i++)
                    {
                        ok = int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out path[i]);
                    }
                    if (ok) { return new ItemId { Path = path }; }
                }
            }
            else
            {
                Guid g;
                if (System.Guid.TryParse(s, out g) && g != System.Guid.Empty) { return new ItemId { Guid = g }; }
            }
            throw new RpcException(ErrorCodes.InvalidParams, "'" + TextLimit.Cap(text ?? "", 80) + "' is not an item id. "
                + "Use an id returned by get_selection_tree, search_items or get_current_selection (a GUID, or path:0/2/5).");
        }
    }
}
