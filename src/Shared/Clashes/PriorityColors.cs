using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Clashes
{
    /// <summary>Elements that get one colour.</summary>
    public sealed class ColorGroup
    {
        /// <summary>"#RRGGBB".</summary>
        public string Color;
        public readonly List<object> Ids = new List<object>();
    }

    /// <summary>The clashing elements in the colour of their priority: item 1 in the colour itself, item 2 in a lighter one.</summary>
    public static class PriorityColors
    {
        private const string None = "#E6E9ED";

        /// <summary>The most important first; an element of several clashes is in the first that fits. Empty when no card has a priority.</summary>
        public static List<ColorGroup> Of(IEnumerable<ModelCard> cards)
        {
            List<ModelCard> all = cards.ToList();
            List<string> names = all.Select(c => c.Card.Priority).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var groups = new List<ColorGroup>();
            if (names.Count == 0) { return groups; }
            // "A, B" and "P1, P2" say their order; other names come in the order of the cards.
            if (names.All(n => n.Length == 1) || names.All(n => Number(n).HasValue))
            {
                names = names.OrderBy(n => Number(n) ?? 0).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            }
            names.Add(null);
            var seen = new HashSet<object>();
            foreach (string name in names)
            {
                List<ModelCard> mine = all.Where(c => string.Equals(string.IsNullOrEmpty(c.Card.Priority) ? null : c.Card.Priority, name, StringComparison.OrdinalIgnoreCase)).ToList();
                string color = name == null ? None : mine.Select(c => c.Card.PriorityColor).FirstOrDefault(IsColor) ?? None;
                foreach (bool first in new[] { true, false })
                {
                    var group = new ColorGroup { Color = first ? color : Lighter(color) };
                    group.Ids.AddRange(mine.SelectMany(c => c.Ids(first)).Where(seen.Add));
                    if (group.Ids.Count > 0) { groups.Add(group); }
                }
            }
            return groups;
        }

        public static bool IsColor(string hex)
        {
            int v;
            return hex != null && hex.Length == 7 && hex[0] == '#' && int.TryParse(hex.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v);
        }

        /// <summary>Half way to white.</summary>
        public static string Lighter(string hex)
        {
            int v = int.Parse(hex.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            Func<int, int> up = c => (c + 255) / 2;
            return "#" + (up(v >> 16 & 255) << 16 | up(v >> 8 & 255) << 8 | up(v & 255)).ToString("X6", CultureInfo.InvariantCulture);
        }

        private static int? Number(string name)
        {
            string digits = new string(name.SkipWhile(c => c < '0' || c > '9').TakeWhile(c => c >= '0' && c <= '9').ToArray());
            int n;
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : (int?)null;
        }
    }
}
