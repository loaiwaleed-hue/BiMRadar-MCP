using System;
using System.Collections.Generic;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    public enum MenuSlotKind { Empty, Header, Routine }

    /// <summary>One row of the Routines dropdown. A slot is a fixed command class in the add-in; this says what the row shows and what it runs right now.</summary>
    public sealed class MenuSlot
    {
        public int Index;
        public MenuSlotKind Kind;
        public string Text = "";
        public string Tooltip = "";
        public bool Enabled;
        /// <summary>"personal" or "team" (routine rows only).</summary>
        public string Store;
        public string Id;
        public bool ModifiesModel;

        public bool IsRoutine { get { return Kind == MenuSlotKind.Routine; } }
        public string Key { get { return IsRoutine ? RoutineMenu.KeyOf(Store, Id) : null; } }
    }

    /// <summary>
    /// What the Routines dropdown shows. The ribbon cannot remove items (Revit only lets us hide an item or change its text), so the add-in creates a fixed pool
    /// of command slots once and this layout says which slot shows which routine. Revit-free: the same layout feeds the add-in's dropdown and the pyRevit one.
    /// </summary>
    public sealed class RoutineMenu
    {
        /// <summary>Routine rows plus group heading rows that the dropdown can hold. "More..." and "Manage..." are two extra fixed items on top of this.</summary>
        public const int DefaultSlots = 50;
        public const string ManageText = "Manage…";

        public readonly IList<MenuSlot> Slots;
        /// <summary>Valid routines that did not fit into the slots (they are still reachable through Manage).</summary>
        public readonly int NotShown;
        public readonly int ShownRoutines;

        public RoutineMenu(IList<MenuSlot> slots, int notShown, int shownRoutines)
        {
            Slots = slots;
            NotShown = notShown;
            ShownRoutines = shownRoutines;
        }

        public bool ShowMore { get { return NotShown > 0; } }

        public string MoreText
        {
            get { return NotShown > 0 ? "More… (" + NotShown + " not shown)" : "More…"; }
        }

        public static string KeyOf(string store, string id) { return store + "/" + id; }

        public static RoutineMenu Empty(int slotCount)
        {
            var slots = new List<MenuSlot>();
            for (int i = 0; i < slotCount; i++) { slots.Add(new MenuSlot { Index = i, Kind = MenuSlotKind.Empty }); }
            return new RoutineMenu(slots, 0, 0);
        }

        /// <summary>The slot at an index, or null when the index is outside the pool.</summary>
        public MenuSlot At(int index)
        {
            return index >= 0 && index < Slots.Count ? Slots[index] : null;
        }

        /// <summary>The slot that currently shows the routine with this key (store/id); null if it is not shown.</summary>
        public MenuSlot Find(string key)
        {
            foreach (MenuSlot s in Slots) { if (s.IsRoutine && s.Key == key) { return s; } }
            return null;
        }
    }

    public static class RoutineMenuBuilder
    {
        public const string General = "General";
        private const int MaxTextLength = 60;
        private const int MaxTipLength = 300;

        /// <summary>
        /// Builds the layout. Rules:
        /// - only valid routines are listed (a damaged one cannot run; Manage shows it with its error);
        /// - sorted by group, then name, then store (personal before team), ignoring case, so the same routines always give the same layout whatever order they arrive in;
        /// - Revit's dropdown has no sub-menus and an API separator cannot be hidden again, so groups are heading rows (disabled), shown only when there are two or more groups;
        /// - a routine whose id or name also exists in the other store gets a "(personal)" or "(team)" label;
        /// - when the pool is full the rest is counted in NotShown (the ribbon then shows "More...").
        /// </summary>
        public static RoutineMenu Build(IEnumerable<RoutineEntry> entries, int slotCount)
        {
            var valid = new List<RoutineEntry>();
            if (entries != null) { foreach (RoutineEntry e in entries) { if (e != null && e.IsValid) { valid.Add(e); } } }
            valid.Sort(Compare);

            var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RoutineEntry e in valid) { groups.Add(GroupOf(e)); }
            bool headers = groups.Count >= 2;

            var slots = new List<MenuSlot>();
            string lastGroup = null;
            int shown = 0;
            int i = 0;
            for (; i < valid.Count; i++)
            {
                RoutineEntry e = valid[i];
                string group = GroupOf(e);
                bool newGroup = lastGroup == null || !string.Equals(lastGroup, group, StringComparison.OrdinalIgnoreCase);
                int need = headers && newGroup ? 2 : 1;
                if (slots.Count + need > slotCount) { break; }
                if (headers && newGroup)
                {
                    slots.Add(new MenuSlot
                    {
                        Index = slots.Count, Kind = MenuSlotKind.Header, Enabled = false,
                        Text = "— " + Shorten(group, MaxTextLength - 4) + " —",
                        Tooltip = "Group: " + group
                    });
                }
                lastGroup = group;
                slots.Add(new MenuSlot
                {
                    Index = slots.Count, Kind = MenuSlotKind.Routine, Enabled = true,
                    Store = e.Store, Id = e.Id, ModifiesModel = e.Definition.ModifiesModel,
                    Text = Shorten(NeedsLabel(valid, e) ? e.DisplayName + " (" + e.Store + ")" : e.DisplayName, MaxTextLength),
                    Tooltip = Tip(e)
                });
                shown++;
            }
            int notShown = valid.Count - i;
            while (slots.Count < slotCount) { slots.Add(new MenuSlot { Index = slots.Count, Kind = MenuSlotKind.Empty }); }
            return new RoutineMenu(slots, notShown, shown);
        }

        private static string GroupOf(RoutineEntry e) { return e.Definition.GroupOrDefault; }

        private static int Compare(RoutineEntry a, RoutineEntry b)
        {
            int c = string.Compare(GroupOf(a), GroupOf(b), StringComparison.OrdinalIgnoreCase);
            if (c != 0) { return c; }
            c = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            if (c != 0) { return c; }
            c = string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            if (c != 0) { return c; }
            // personal before team; any other label last
            return StoreRank(a.Store).CompareTo(StoreRank(b.Store));
        }

        private static int StoreRank(string store)
        {
            return store == RoutineStore.Personal ? 0 : store == RoutineStore.Team ? 1 : 2;
        }

        /// <summary>True when the other store has a routine with the same id or the same name, so the two rows would look alike.</summary>
        private static bool NeedsLabel(List<RoutineEntry> all, RoutineEntry e)
        {
            foreach (RoutineEntry o in all)
            {
                if (ReferenceEquals(o, e) || o.Store == e.Store) { continue; }
                if (string.Equals(o.Id, e.Id, StringComparison.OrdinalIgnoreCase)) { return true; }
                if (string.Equals(o.DisplayName, e.DisplayName, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        private static string Tip(RoutineEntry e)
        {
            var sb = new StringBuilder();
            string d = (e.Definition.Description ?? "").Trim();
            if (d.Length > 0) { sb.Append(Shorten(d.Replace("\r", " ").Replace("\n", " "), MaxTipLength)).Append('\n'); }
            sb.Append(e.Definition.ModifiesModel ? "Changes the model (asks first; one Ctrl+Z undoes it)." : "Read-only: never changes the model.");
            sb.Append("\nStore: ").Append(e.Store);
            if (e.Definition.Parameters.Count > 0) { sb.Append("; asks for ").Append(e.Definition.Parameters.Count).Append(" value(s)"); }
            return sb.ToString();
        }

        internal static string Shorten(string s, int max)
        {
            if (s == null) { return ""; }
            string t = s.Trim().Replace("\r", " ").Replace("\n", " ");
            return t.Length <= max ? t : t.Substring(0, Math.Max(1, max - 1)) + "…";
        }
    }

    /// <summary>The Manage window's search box: every word must appear in the name, id, group, description, author, store or error text, ignoring case.</summary>
    public static class RoutineSearch
    {
        public static List<RoutineEntry> Filter(IEnumerable<RoutineEntry> entries, string query)
        {
            var result = new List<RoutineEntry>();
            string[] words = (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (entries == null) { return result; }
            foreach (RoutineEntry e in entries)
            {
                if (e == null) { continue; }
                string hay = Haystack(e);
                bool all = true;
                foreach (string w in words)
                {
                    if (hay.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { all = false; break; }
                }
                if (all) { result.Add(e); }
            }
            return result;
        }

        private static string Haystack(RoutineEntry e)
        {
            var sb = new StringBuilder();
            sb.Append(e.Id).Append(' ').Append(e.Store).Append(' ').Append(e.Error);
            if (e.Definition != null)
            {
                sb.Append(' ').Append(e.Definition.Name).Append(' ').Append(e.Definition.GroupOrDefault).Append(' ')
                  .Append(e.Definition.Description).Append(' ').Append(e.Definition.Author);
            }
            return sb.ToString();
        }
    }
}
