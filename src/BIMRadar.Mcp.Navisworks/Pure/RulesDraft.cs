using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The edits of the Rules window on a copy of the rules. Every change is checked like a file; a refused one
    /// returns why and leaves the rules as they were. Nothing is prefilled: the values are the project's.
    /// </summary>
    public sealed class RulesDraft
    {
        public ClashRuleSet Rules { get; private set; }

        public RulesDraft(ClashRuleSet rules) { Rules = rules.Copy(); }

        private string Try(Action<ClashRuleSet> change)
        {
            try
            {
                ClashRuleSet next = Rules.Copy();
                change(next);
                Rules = next.Copy();
                return null;
            }
            catch (ClashRulesException ex) { return ex.Message; }
        }

        /// <summary>Adds (index -1) or replaces a rule. A priority typed for the first time goes to the end of the priorities.</summary>
        public string SaveRule(int index, ClashRule rule)
        {
            return Try(next =>
            {
                if (!string.IsNullOrEmpty(rule.Priority) && next.Priority(rule.Priority) == null)
                {
                    next.Priorities.Add(new ClashPriority { Name = rule.Priority.Trim() });
                }
                if (index < 0) { next.Rules.Add(rule); }
                else { next.Rules[index] = rule; }
            });
        }

        public void RemoveRule(int index) { Try(next => next.Rules.RemoveAt(index)); }

        public void RemoveTest(int index) { Try(next => next.Tests.RemoveAt(index)); }

        /// <summary>Adds (index -1) or changes a priority; a new name is carried into the rules and tests that use it.</summary>
        public string SavePriority(int index, string name, string color, bool needsAttention)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) { return "Give the priority a name."; }
            ClashPriority same = Rules.Priority(name);
            if (same != null && (index < 0 || same != Rules.Priorities[index])) { return "There is already a priority '" + name + "'."; }
            return Try(next =>
            {
                var priority = new ClashPriority { Name = name, Color = color, NeedsAttention = needsAttention };
                if (index < 0) { next.Priorities.Add(priority); return; }
                string old = next.Priorities[index].Name;
                next.Priorities[index] = priority;
                foreach (ClashRule r in next.Rules) { if (string.Equals(r.Priority, old, StringComparison.OrdinalIgnoreCase)) { r.Priority = name; } }
                foreach (ClashTestOverride t in next.Tests) { if (string.Equals(t.Priority, old, StringComparison.OrdinalIgnoreCase)) { t.Priority = name; } }
            });
        }

        public string RemovePriority(int index)
        {
            string name = Rules.Priorities[index].Name;
            bool used = Rules.Rules.Exists(r => string.Equals(r.Priority, name, StringComparison.OrdinalIgnoreCase))
                || Rules.Tests.Exists(t => string.Equals(t.Priority, name, StringComparison.OrdinalIgnoreCase));
            if (used) { return "'" + name + "' is still used by a rule or a test. Change those first."; }
            return Try(next => next.Priorities.RemoveAt(index));
        }

        /// <summary>Moves a rule or a priority one place; returns where it is now.</summary>
        public int Move(bool priorities, int index, int direction)
        {
            int to = index + direction;
            int count = priorities ? Rules.Priorities.Count : Rules.Rules.Count;
            if (index < 0 || index >= count || to < 0 || to >= count) { return index; }
            Try(next =>
            {
                if (priorities) { Swap(next.Priorities, index, to); }
                else { Swap(next.Rules, index, to); }
            });
            return to;
        }

        private static void Swap<TItem>(List<TItem> list, int a, int b)
        {
            TItem held = list[a];
            list[a] = list[b];
            list[b] = held;
        }

        /// <summary>Test or Side A / Side B, Min overlap, Priority, Tolerance, Responsible, Source.</summary>
        public static string[] Columns(ClashRule r)
        {
            return new[] { r.MatchText, Mm(r.MinOverlapMm), r.Priority, Mm(r.ToleranceMm), r.Responsible ?? "", r.Source ?? "" };
        }

        public static string Mm(double? value) { return value.HasValue ? LengthUnits.Text(value.Value) + " mm" : ""; }

        /// <summary>"Ducts, Pipes" to names; empty text is an empty list.</summary>
        public static List<string> Names(string text)
        {
            var list = new List<string>();
            foreach (string part in (text ?? "").Split(','))
            {
                if (part.Trim().Length > 0) { list.Add(part.Trim()); }
            }
            return list;
        }

        /// <summary>A typed length in mm: empty is "not set", and a decimal comma is accepted. False when it is not a number.</summary>
        public static bool TryMm(string text, out double? mm)
        {
            mm = null;
            string s = (text ?? "").Trim().Replace(',', '.');
            if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - 2).Trim(); }
            if (s.Length == 0) { return true; }
            double d;
            if (!double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d)) { return false; }
            mm = d;
            return true;
        }
    }
}
