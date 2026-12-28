using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One priority of the project, in the words of its BEP. The position in the list is its rank.</summary>
    public sealed class ClashPriority
    {
        public string Name;
        /// <summary>"#RRGGBB", or null.</summary>
        public string Color;
        public bool NeedsAttention;
        /// <summary>0 is the most important. Set from the list position.</summary>
        public int Order;
    }

    /// <summary>One side of a rule: categories and / or a search set. A side with neither means "anything".</summary>
    public sealed class RuleSide
    {
        public readonly List<string> Categories = new List<string>();
        public string Set;

        public bool Empty { get { return Categories.Count == 0 && Set == null; } }

        public string Text
        {
            get
            {
                if (Empty) { return "anything"; }
                string categories = string.Join(", ", Categories.ToArray());
                if (Set == null) { return categories; }
                return (categories.Length == 0 ? "" : categories + " in ") + "set " + Set;
            }
        }
    }

    /// <summary>One line of the clash matrix: a clash test name, or side A against side B.</summary>
    public sealed class ClashRule
    {
        public string Test;
        public RuleSide SideA = new RuleSide();
        public RuleSide SideB = new RuleSide();
        public double? MinOverlapMm;
        public string Level;
        public string Priority;
        public double? ToleranceMm;
        public string Responsible;
        public string Source;

        public string MatchText
        {
            get
            {
                string text = Test != null ? "Test " + Test : SideA.Text + "  /  " + SideB.Text;
                return Level == null ? text : text + "  (level " + Level + ")";
            }
        }
    }

    /// <summary>What was set for one clash test when it was created, changed or run. Wins over the matrix.</summary>
    public sealed class ClashTestOverride
    {
        public string Test;
        public string Priority;
        public string Responsible;
    }

    /// <summary>What a rule can ask about one side of a clash (or of a clash test).</summary>
    public sealed class SideFacts
    {
        /// <summary>The categories the side is known to consist of; empty when not known.</summary>
        public IList<string> Categories = new string[0];
        /// <summary>Is the side in a set matching this name pattern; null when not known.</summary>
        public Func<string, bool> InSet;
    }

    public sealed class ClashFacts
    {
        public string Test;
        /// <summary>Null when unknown: then no rule with a minimum overlap matches.</summary>
        public double? OverlapMm;
        public string Level;
        public SideFacts A = new SideFacts();
        public SideFacts B = new SideFacts();
    }

    /// <summary>The outcome for one clash.</summary>
    public sealed class RuleHit
    {
        public ClashPriority Priority;
        public string Responsible;
        /// <summary>The matrix rule that gave the priority; null when it was set on the test.</summary>
        public ClashRule Rule;
        /// <summary>1-based position of <see cref="Rule"/>.</summary>
        public int Number;

        /// <summary>"High: rule 2 (Ducts / Walls), source: BEP section 7.3."</summary>
        public string Reason
        {
            get
            {
                if (Priority == null) { return null; }
                if (Rule == null) { return Priority.Name + ": set for this clash test."; }
                return Priority.Name + ": rule " + Number.ToString(CultureInfo.InvariantCulture) + " (" + Rule.MatchText
                    + (Rule.MinOverlapMm.HasValue ? ", overlap from " + LengthUnits.Text(Rule.MinOverlapMm.Value) + " mm" : "") + ")"
                    + (Rule.Source == null ? "." : ", source: " + Rule.Source + ".");
            }
        }
    }

    /// <summary>A rules file (or rules given to a tool) that cannot be used.</summary>
    public sealed class ClashRulesException : Exception
    {
        public ClashRulesException(string message) : base(message) { }
    }

    /// <summary>
    /// The project's clash matrix. There are no built-in priorities, thresholds or category lists: what is not in the
    /// file has no priority.
    /// </summary>
    public sealed class ClashRuleSet
    {
        public const int Version = 1;
        public const int MaxPriorities = 20;
        public const int MaxRules = 500;
        public const int MaxTests = 5000;
        public const int MaxText = 200;
        public const double MaxMm = 100000;

        public readonly List<ClashPriority> Priorities = new List<ClashPriority>();
        public readonly List<ClashRule> Rules = new List<ClashRule>();
        public readonly List<ClashTestOverride> Tests = new List<ClashTestOverride>();

        public ClashPriority Priority(string name)
        {
            for (int i = 0; i < Priorities.Count; i++)
            {
                if (Same(Priorities[i].Name, name)) { Priorities[i].Order = i; return Priorities[i]; }
            }
            return null;
        }

        public ClashTestOverride Override(string test)
        {
            foreach (ClashTestOverride t in Tests) { if (Same(t.Test, test)) { return t; } }
            return null;
        }

        /// <summary>The priorities a rule gives, or that are set on one of these tests.</summary>
        public HashSet<string> UsedPriorities(IEnumerable<string> tests)
        {
            var names = new HashSet<string>(tests, StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ClashRule r in Rules) { if (r.Priority != null) { used.Add(r.Priority); } }
            foreach (ClashTestOverride t in Tests) { if (t.Priority != null && names.Contains(t.Test)) { used.Add(t.Priority); } }
            return used;
        }

        /// <summary>True when something here can give a clash of this test a priority.</summary>
        public bool AppliesTo(string test)
        {
            ClashTestOverride o = Override(test);
            return Rules.Count > 0 || (o != null && o.Priority != null);
        }

        public bool MarksAttention
        {
            get
            {
                foreach (ClashPriority p in Priorities) { if (p.NeedsAttention) { return true; } }
                return false;
            }
        }

        /// <summary>The first matching matrix rule, then what was set for the test on top of it. Null when neither says anything.</summary>
        public RuleHit Evaluate(ClashFacts facts)
        {
            RuleHit hit = null;
            for (int i = 0; i < Rules.Count; i++)
            {
                if (!Matches(Rules[i], facts)) { continue; }
                hit = new RuleHit { Rule = Rules[i], Number = i + 1, Priority = Priority(Rules[i].Priority), Responsible = Rules[i].Responsible };
                break;
            }
            ClashTestOverride set = Override(facts.Test);
            if (set == null) { return hit; }
            if (hit == null) { hit = new RuleHit(); }
            if (set.Priority != null) { hit.Priority = Priority(set.Priority); hit.Rule = null; hit.Number = 0; }
            if (set.Responsible != null) { hit.Responsible = set.Responsible; }
            return hit;
        }

        /// <summary>
        /// The first rule with a tolerance that fits a test as a whole: by test name or by its sides. Level rules are
        /// about single results and are skipped; a minimum overlap does not matter here.
        /// </summary>
        public RuleHit ToleranceFor(ClashFacts facts)
        {
            for (int i = 0; i < Rules.Count; i++)
            {
                ClashRule rule = Rules[i];
                if (!rule.ToleranceMm.HasValue || rule.Level != null || !MatchesSubject(rule, facts)) { continue; }
                return new RuleHit { Rule = rule, Number = i + 1, Priority = Priority(rule.Priority) };
            }
            return null;
        }

        public static bool Matches(ClashRule rule, ClashFacts facts)
        {
            if (rule.MinOverlapMm.HasValue && !(facts.OverlapMm.HasValue && facts.OverlapMm.Value >= rule.MinOverlapMm.Value)) { return false; }
            if (rule.Level != null && !Wildcard(rule.Level, facts.Level)) { return false; }
            return MatchesSubject(rule, facts);
        }

        private static bool MatchesSubject(ClashRule rule, ClashFacts facts)
        {
            if (rule.Test != null) { return Wildcard(rule.Test, facts.Test); }
            return (Side(rule.SideA, facts.A) && Side(rule.SideB, facts.B)) || (Side(rule.SideA, facts.B) && Side(rule.SideB, facts.A));
        }

        private static bool Side(RuleSide rule, SideFacts side)
        {
            if (rule.Empty) { return true; }
            if (side == null) { return false; }
            if (rule.Categories.Count > 0)
            {
                if (side.Categories == null || side.Categories.Count == 0) { return false; }
                foreach (string category in side.Categories)
                {
                    bool listed = false;
                    foreach (string wanted in rule.Categories) { if (Wildcard(wanted, category)) { listed = true; break; } }
                    if (!listed) { return false; }
                }
            }
            return rule.Set == null || (side.InSet != null && side.InSet(rule.Set));
        }

        /// <summary>Whole-text match ignoring case; '*' stands for any run of characters. Nothing else is special.</summary>
        public static bool Wildcard(string pattern, string text)
        {
            if (pattern == null || text == null) { return false; }
            int p = 0, t = 0, star = -1, resume = 0;
            while (t < text.Length)
            {
                if (p < pattern.Length && pattern[p] == '*') { star = p++; resume = t; }
                else if (p < pattern.Length && char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t])) { p++; t++; }
                else if (star >= 0) { p = star + 1; t = ++resume; }
                else { return false; }
            }
            while (p < pattern.Length && pattern[p] == '*') { p++; }
            return p == pattern.Length;
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // ------------------------------------------------------------------ read

        /// <summary>Reads and checks parsed JSON. Unknown keys are refused: a misspelt condition must not widen a rule.</summary>
        public static ClashRuleSet Read(object parsed)
        {
            var root = Map(parsed, "the file", "version", "priorities", "rules", "tests");
            object v = Get(root, "version");
            if (v != null && !(v is long && (long)v == Version))
            {
                throw new ClashRulesException("'version' is " + v + "; this BIMRadar reads version " + Version + " only");
            }
            var set = new ClashRuleSet();
            List<object> priorities = List(root, "priorities", MaxPriorities);
            for (int i = 0; i < priorities.Count; i++)
            {
                string where = "priority " + (i + 1);
                var map = Map(priorities[i], where, "name", "color", "needs_attention");
                var p = new ClashPriority { Name = Text(map, "name", where), Color = Text(map, "color", where), Order = i };
                if (p.Name == null) { throw new ClashRulesException(where + " has no 'name'"); }
                if (set.Priority(p.Name) != null) { throw new ClashRulesException("the priority '" + p.Name + "' is listed twice"); }
                if (p.Color != null && !IsColor(p.Color)) { throw new ClashRulesException(where + ": 'color' must look like #E05000"); }
                object attention = Get(map, "needs_attention");
                if (attention != null && !(attention is bool)) { throw new ClashRulesException(where + ": 'needs_attention' must be true or false"); }
                p.NeedsAttention = attention != null && (bool)attention;
                set.Priorities.Add(p);
            }
            List<object> rules = List(root, "rules", MaxRules);
            for (int i = 0; i < rules.Count; i++)
            {
                string where = "rule " + (i + 1);
                var map = Map(rules[i], where, "test", "side_a", "side_b", "min_overlap_mm", "level", "priority", "tolerance_mm", "responsible", "source");
                var rule = new ClashRule
                {
                    Test = Text(map, "test", where),
                    SideA = ReadSide(map, "side_a", where),
                    SideB = ReadSide(map, "side_b", where),
                    MinOverlapMm = Number(map, "min_overlap_mm", where),
                    Level = Text(map, "level", where),
                    Priority = Text(map, "priority", where),
                    ToleranceMm = Number(map, "tolerance_mm", where),
                    Responsible = Text(map, "responsible", where),
                    Source = Text(map, "source", where)
                };
                bool sides = !rule.SideA.Empty || !rule.SideB.Empty;
                if (rule.Test != null && sides) { throw new ClashRulesException(where + " has both a test name and sides; use one of them"); }
                if (rule.Test == null && !sides) { throw new ClashRulesException(where + " needs a test name, or side_a / side_b with categories or a set"); }
                if (rule.Priority == null) { throw new ClashRulesException(where + " has no 'priority'"); }
                rule.Priority = set.Listed(rule.Priority, where);
                set.Rules.Add(rule);
            }
            List<object> tests = List(root, "tests", MaxTests);
            for (int i = 0; i < tests.Count; i++)
            {
                string where = "test entry " + (i + 1);
                var map = Map(tests[i], where, "test", "priority", "responsible");
                var entry = new ClashTestOverride { Test = Text(map, "test", where), Priority = Text(map, "priority", where), Responsible = Text(map, "responsible", where) };
                if (entry.Test == null) { throw new ClashRulesException(where + " has no 'test'"); }
                if (entry.Priority == null && entry.Responsible == null) { throw new ClashRulesException(where + " has neither 'priority' nor 'responsible'"); }
                if (set.Override(entry.Test) != null) { throw new ClashRulesException("the test '" + entry.Test + "' has two entries"); }
                if (entry.Priority != null) { entry.Priority = set.Listed(entry.Priority, where); }
                set.Tests.Add(entry);
            }
            return set;
        }

        private string Listed(string priority, string where)
        {
            ClashPriority p = Priority(priority);
            if (p == null) { throw new ClashRulesException(where + " uses the priority '" + priority + "', which is not in 'priorities'"); }
            return p.Name;
        }

        private static RuleSide ReadSide(Dictionary<string, object> rule, string key, string where)
        {
            var side = new RuleSide();
            object v = Get(rule, key);
            if (v == null) { return side; }
            var map = Map(v, where + " " + key, "categories", "set");
            foreach (object o in List(map, "categories", 100))
            {
                string s = o as string;
                if (s == null || s.Trim().Length == 0 || s.Length > MaxText) { throw new ClashRulesException(where + " " + key + ": 'categories' must be a list of names"); }
                side.Categories.Add(s.Trim());
            }
            side.Set = Text(map, "set", where + " " + key);
            return side;
        }

        public static bool IsColor(string text)
        {
            int ignored;
            return text != null && text.Length == 7 && text[0] == '#'
                && int.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ignored);
        }

        private static object Get(Dictionary<string, object> map, string key)
        {
            object v;
            return map.TryGetValue(key, out v) ? v : null;
        }

        private static Dictionary<string, object> Map(object value, string where, params string[] keys)
        {
            var map = value as Dictionary<string, object>;
            if (map == null) { throw new ClashRulesException(where + " must be a { } object"); }
            foreach (string key in map.Keys)
            {
                if (Array.IndexOf(keys, key) < 0)
                {
                    throw new ClashRulesException(where + " has the unknown key '" + TextLimit.Cap(key, 40) + "' (known: " + string.Join(", ", keys) + ")");
                }
            }
            return map;
        }

        private static List<object> List(Dictionary<string, object> map, string key, int max)
        {
            object v = Get(map, key);
            if (v == null) { return new List<object>(); }
            var list = v as List<object>;
            if (list == null) { throw new ClashRulesException("'" + key + "' must be a [ ] list"); }
            if (list.Count > max) { throw new ClashRulesException("'" + key + "' has more than " + max + " entries"); }
            return list;
        }

        private static string Text(Dictionary<string, object> map, string key, string where)
        {
            object v = Get(map, key);
            if (v == null) { return null; }
            string s = v as string;
            if (s == null) { throw new ClashRulesException(where + ": '" + key + "' must be a text"); }
            s = s.Trim();
            if (s.Length > MaxText) { throw new ClashRulesException(where + ": '" + key + "' is longer than " + MaxText + " characters"); }
            return s.Length == 0 ? null : s;
        }

        private static double? Number(Dictionary<string, object> map, string key, string where)
        {
            object v = Get(map, key);
            if (v == null) { return null; }
            double d = v is long ? (long)v : v is double ? (double)v : double.NaN;
            if (!(d >= 0 && d <= MaxMm)) { throw new ClashRulesException(where + ": '" + key + "' must be a number from 0 to " + MaxMm); }
            return d;
        }

        // ------------------------------------------------------------------ write

        public Dictionary<string, object> ToDictionary()
        {
            var priorities = new List<object>();
            foreach (ClashPriority p in Priorities) { priorities.Add(ToDictionary(p)); }
            var rules = new List<object>();
            foreach (ClashRule r in Rules) { rules.Add(ToDictionary(r)); }
            var tests = new List<object>();
            foreach (ClashTestOverride t in Tests) { tests.Add(ToDictionary(t)); }
            return new Dictionary<string, object>
            {
                { "version", (long)Version }, { "priorities", priorities }, { "rules", rules }, { "tests", tests }
            };
        }

        public static Dictionary<string, object> ToDictionary(ClashPriority p)
        {
            var d = new Dictionary<string, object> { { "name", p.Name } };
            if (p.Color != null) { d["color"] = p.Color; }
            if (p.NeedsAttention) { d["needs_attention"] = true; }
            return d;
        }

        public static Dictionary<string, object> ToDictionary(ClashRule r)
        {
            var d = new Dictionary<string, object>();
            Add(d, "test", r.Test);
            AddSide(d, "side_a", r.SideA);
            AddSide(d, "side_b", r.SideB);
            if (r.MinOverlapMm.HasValue) { d["min_overlap_mm"] = r.MinOverlapMm.Value; }
            Add(d, "level", r.Level);
            Add(d, "priority", r.Priority);
            if (r.ToleranceMm.HasValue) { d["tolerance_mm"] = r.ToleranceMm.Value; }
            Add(d, "responsible", r.Responsible);
            Add(d, "source", r.Source);
            return d;
        }

        public static Dictionary<string, object> ToDictionary(ClashTestOverride t)
        {
            var d = new Dictionary<string, object> { { "test", t.Test } };
            Add(d, "priority", t.Priority);
            Add(d, "responsible", t.Responsible);
            return d;
        }

        private static void Add(Dictionary<string, object> d, string key, string value) { if (value != null) { d[key] = value; } }

        private static void AddSide(Dictionary<string, object> d, string key, RuleSide side)
        {
            if (side.Empty) { return; }
            var map = new Dictionary<string, object>();
            if (side.Categories.Count > 0) { map["categories"] = new List<object>(side.Categories.ToArray()); }
            Add(map, "set", side.Set);
            d[key] = map;
        }

        public ClashRuleSet Copy() { return Read(Json.Parse(Json.Serialize(ToDictionary()))); }
    }
}
