using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Ordered: a lower value sorts first.</summary>
    public enum PanelPriority { High, Medium, Low }

    /// <summary>
    /// THE priority rules of the Clashes panel (docs/decisions/N3-clash-viewer.md). Fixed, simple, no settings.
    /// Only open clashes (not Resolved, not Approved) are counted before this is asked.
    /// </summary>
    public static class PriorityRules
    {
        public const double VeryDeepMm = 100;
        public const double DeepMm = 25;
        public const int ManyPairs = 10;

        /// <summary>Category display names counted as structure (English exports).</summary>
        public static readonly string[] StructuralCategories =
        {
            "Structural Framing", "Structural Columns", "Structural Foundations", "Structural Connections",
            "Structural Trusses", "Structural Stiffeners", "Structural Rebar"
        };

        public static bool IsStructural(string category) { return Contains(StructuralCategories, category); }

        internal static bool Contains(string[] list, string value)
        {
            foreach (string s in list)
            {
                if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        /// <param name="depthMm">Deepest overlap; null when unknown.</param>
        public static PanelPriority Decide(bool structural, double? depthMm, int pairs, out string reason)
        {
            double depth = depthMm ?? 0;
            string deep = "overlap up to " + Math.Round(depth).ToString("0", CultureInfo.InvariantCulture) + " mm";
            if (depth >= VeryDeepMm) { reason = "High: deep " + deep + "."; return PanelPriority.High; }
            if (structural && depth >= DeepMm) { reason = "High: hits structure, " + deep + "."; return PanelPriority.High; }
            if (structural && depth > 0) { reason = "Medium: touches structure, " + deep + "."; return PanelPriority.Medium; }
            if (depth >= DeepMm) { reason = "Medium: " + deep + "."; return PanelPriority.Medium; }
            if (pairs >= ManyPairs) { reason = "Medium: " + pairs + " different element pairs."; return PanelPriority.Medium; }
            reason = "Low: " + (depthMm.HasValue ? (depth > 0 ? "small " + deep : "no overlap") : "depth not known")
                + ", " + pairs + (pairs == 1 ? " element pair." : " element pairs.");
            return PanelPriority.Low;
        }
    }

    /// <summary>One card: the open clashes of (level, main run or element, the other side's category).</summary>
    public sealed class PanelGroup<T> where T : class
    {
        public string Key;
        public string Title;
        public string Level;
        public PanelPriority Priority;
        public string Reason;
        /// <summary>Element id of the main element when the card is about one element; else null.</summary>
        public long? MainElementId;
        public readonly List<PanelClash<T>> Clashes = new List<PanelClash<T>>();

        public double? DepthMm { get; internal set; }
        public int Pairs { get; internal set; }

        public string Subtitle
        {
            get
            {
                string count = Clashes.Count.ToString("N0", CultureInfo.InvariantCulture) + (Clashes.Count == 1 ? " clash" : " clashes");
                string text = Level == null ? count : Level + ", " + count;
                return MainElementId.HasValue ? text + " \u00B7 id " + MainElementId.Value.ToString(CultureInfo.InvariantCulture) : text;
            }
        }

        public string DepthText
        {
            get { return DepthMm.HasValue ? Math.Round(DepthMm.Value).ToString("0", CultureInfo.InvariantCulture) + " mm" : "not known"; }
        }

        /// <summary>"12 New, 3 Active".</summary>
        public string StatusText
        {
            get
            {
                var parts = new List<string>();
                foreach (string status in ClashStatus.All)
                {
                    int n = 0;
                    foreach (PanelClash<T> c in Clashes) { if (string.Equals(c.Status, status, StringComparison.OrdinalIgnoreCase)) { n++; } }
                    if (n > 0) { parts.Add(n + " " + status); }
                }
                return parts.Count == 0 ? "not known" : string.Join(", ", parts);
            }
        }

        public string AssignedText
        {
            get
            {
                var names = new List<string>();
                int nobody = 0;
                foreach (PanelClash<T> c in Clashes)
                {
                    if (string.IsNullOrEmpty(c.AssignedTo)) { nobody++; }
                    else if (!names.Contains(c.AssignedTo)) { names.Add(c.AssignedTo); }
                }
                if (names.Count == 0) { return "nobody"; }
                string text = string.Join(", ", names.GetRange(0, Math.Min(3, names.Count))) + (names.Count > 3 ? " and others" : "");
                return nobody > 0 ? text + " (" + nobody + " not assigned)" : text;
            }
        }

        public IList<string> Ids
        {
            get
            {
                var ids = new List<string>();
                foreach (PanelClash<T> c in Clashes) { ids.Add(c.Id); }
                return ids;
            }
        }

        /// <summary>The distinct elements on one side: item 1 (red) or item 2 (green).</summary>
        public IList<ElementInfo<T>> Elements(bool first)
        {
            var list = new List<ElementInfo<T>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PanelClash<T> c in Clashes)
            {
                PanelSide<T> side = first ? c.First : c.Second;
                if (side != null && seen.Add(side.Element.Key)) { list.Add(side.Element); }
            }
            return list;
        }

        /// <summary>Up to <paramref name="max"/> names, then "+N more".</summary>
        public string Names(bool first, int max)
        {
            IList<ElementInfo<T>> elements = Elements(first);
            if (elements.Count == 0) { return "nothing reported"; }
            var names = new List<string>();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ElementInfo<T> e in elements)
            {
                string name = string.IsNullOrEmpty(e.Name) ? "Unnamed item" : e.Name;
                int n;
                if (!counts.TryGetValue(name, out n)) { names.Add(name); }
                counts[name] = n + 1;
            }
            var parts = new List<string>();
            int shown = 0;
            for (int i = 0; i < names.Count && i < max; i++)
            {
                int n = counts[names[i]];
                parts.Add(n > 1 ? names[i] + " \u00D7" + n : names[i]);
                shown += n;
            }
            string text = string.Join(", ", parts);
            return shown < elements.Count ? text + " +" + (elements.Count - shown) + " more" : text;
        }
    }

    /// <summary>Turns clash results into cards. Pure and fast: one pass to count, one to group.</summary>
    public static class PanelGrouping
    {
        /// <summary>Categories of services (pipes, ducts, cables): these are "the run" a card is about.</summary>
        private static readonly string[] ServiceCategories =
        {
            "Ducts", "Duct Fittings", "Duct Accessories", "Flex Ducts", "Air Terminals", "Mechanical Equipment",
            "Pipes", "Pipe Fittings", "Pipe Accessories", "Flex Pipes", "Plumbing Fixtures", "Sprinklers",
            "Cable Trays", "Cable Tray Fittings", "Conduits", "Conduit Fittings", "Electrical Equipment", "Electrical Fixtures",
            "Lighting Fixtures"
        };

        private static readonly string[] BuildingCategories = { "Walls", "Floors", "Roofs", "Ceilings" };

        private sealed class Draft<T> where T : class
        {
            internal PanelGroup<T> Group;
            internal bool Structural;
            internal readonly HashSet<string> Pairs = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>Cards of the open clashes: High first, then Medium, then Low; bigger and deeper first.</summary>
        public static List<PanelGroup<T>> Build<T>(IList<PanelClash<T>> clashes) where T : class
        {
            // How many open clashes each run or element is in: breaks the tie when neither side is clearly the run.
            var weight = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (PanelClash<T> c in clashes)
            {
                if (!c.Open) { continue; }
                Count(weight, c.First);
                Count(weight, c.Second);
            }

            var drafts = new Dictionary<string, Draft<T>>(StringComparer.Ordinal);
            foreach (PanelClash<T> c in clashes)
            {
                if (!c.Open) { continue; }
                bool firstIsMain = FirstIsMain(c, weight);
                PanelSide<T> main = firstIsMain ? c.First : c.Second;
                PanelSide<T> other = firstIsMain ? c.Second : c.First;
                string level = (main == null ? null : main.Level) ?? (other == null ? null : other.Level);
                string category = other == null ? null : other.Element.Category;
                string key = (level ?? "") + "\n" + (main == null ? "?" + c.Id : MainKey(main)) + "\n" + (category ?? "").ToUpperInvariant();

                Draft<T> draft;
                if (!drafts.TryGetValue(key, out draft))
                {
                    drafts[key] = draft = new Draft<T> { Group = new PanelGroup<T> { Key = key, Level = level } };
                    draft.Group.Title = Title(main, other);
                    if (main != null && main.SystemName == null && main.Element.Revit != null) { draft.Group.MainElementId = main.Element.Revit.ElementId; }
                }
                PanelGroup<T> group = draft.Group;
                group.Clashes.Add(c);
                if (c.DepthMm.HasValue && (!group.DepthMm.HasValue || c.DepthMm.Value > group.DepthMm.Value)) { group.DepthMm = c.DepthMm; }
                draft.Structural |= (main != null && PriorityRules.IsStructural(main.Element.Category)) || PriorityRules.IsStructural(category);
                draft.Pairs.Add((c.First == null ? "" : c.First.Element.Key) + "\n" + (c.Second == null ? "" : c.Second.Element.Key));
            }

            var list = new List<PanelGroup<T>>();
            foreach (Draft<T> draft in drafts.Values)
            {
                PanelGroup<T> group = draft.Group;
                group.Pairs = draft.Pairs.Count;
                group.Priority = PriorityRules.Decide(draft.Structural, group.DepthMm, group.Pairs, out group.Reason);
                list.Add(group);
            }
            list.Sort((a, b) =>
            {
                int c = a.Priority.CompareTo(b.Priority);
                if (c == 0) { c = b.Pairs.CompareTo(a.Pairs); }
                if (c == 0) { c = (b.DepthMm ?? -1).CompareTo(a.DepthMm ?? -1); }
                if (c == 0) { c = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase); }
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            return list;
        }

        /// <summary>The system name when the file has one (the same run across many elements), else the element.</summary>
        private static string MainKey<T>(PanelSide<T> side) where T : class
        {
            return side.SystemName != null
                ? "system|" + side.SystemName.ToUpperInvariant() + "|" + (side.Element.SourceFile ?? "").ToUpperInvariant()
                : side.Element.Key;
        }

        private static void Count<T>(Dictionary<string, int> weight, PanelSide<T> side) where T : class
        {
            if (side == null) { return; }
            string key = MainKey(side);
            int n;
            weight.TryGetValue(key, out n);
            weight[key] = n + 1;
        }

        private static bool IsService<T>(PanelSide<T> side) where T : class
        {
            return side.SystemName != null || PriorityRules.Contains(ServiceCategories, side.Element.Category);
        }

        private static bool FirstIsMain<T>(PanelClash<T> c, Dictionary<string, int> weight) where T : class
        {
            if (c.First == null) { return c.Second == null; }
            if (c.Second == null) { return true; }
            // 1. the side with a system name, 2. the service, 3. not the structure, 4. the side in more clashes.
            bool a = c.First.SystemName != null, b = c.Second.SystemName != null;
            if (a != b) { return a; }
            a = IsService(c.First); b = IsService(c.Second);
            if (a != b) { return a; }
            a = PriorityRules.IsStructural(c.First.Element.Category); b = PriorityRules.IsStructural(c.Second.Element.Category);
            if (a != b) { return b; }
            return weight[MainKey(c.First)] >= weight[MainKey(c.Second)];
        }

        /// <summary>"Supply Air 6 through structural framing". Only words the file gave, or a plain "unnamed".</summary>
        private static string Title<T>(PanelSide<T> main, PanelSide<T> other) where T : class
        {
            string name = main == null ? null : main.SystemName ?? main.Element.Name;
            if (string.IsNullOrEmpty(name)) { name = "Unnamed item"; }
            if (other == null) { return name + " (second item not reported)"; }
            string category = other.Element.Category;
            if (category == null)
            {
                return name + " against " + (string.IsNullOrEmpty(other.Element.Name) ? "an unnamed item" : other.Element.Name);
            }
            bool through = main != null && IsService(main)
                && (PriorityRules.IsStructural(category) || PriorityRules.Contains(BuildingCategories, category));
            return name + (through ? " through " : " against ") + category.ToLowerInvariant();
        }
    }
}
