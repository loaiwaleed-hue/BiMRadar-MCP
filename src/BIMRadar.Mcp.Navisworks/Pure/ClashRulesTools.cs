using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>get_clash_rules and save_clash_rules: arguments, descriptions, the read result.</summary>
    public static class ClashRulesTools
    {
        public const string GetName = "get_clash_rules";
        public const string SaveName = "save_clash_rules";

        public const string GetDescription =
            "The clash priority rules of this project: the file in use (path, and whether it exists), the priorities in order, the clash "
            + "matrix (first match wins) and what was set on single tests. There are no built-in rules: an empty answer means that nothing "
            + "has a priority. Permission: read (never changes the model or the file).";

        public const string SaveDescription =
            "Writes the project's clash priority rules (bimradar-clash-rules.json). Use it to enter the clash matrix from a BEP the user "
            + "supplies, or what the user states; NEVER invent rules, priorities or tolerances and never fill gaps with typical values: "
            + "leave out what the document does not say and tell the user. A list that is given (priorities, rules, tests) replaces that "
            + "list completely; a list that is left out stays. Call get_clash_rules first. dry_run defaults to true and shows old and new; "
            + "dry_run=false writes the file (the previous one is kept as .bak; Navisworks Undo does not apply to it). "
            + "Permission: write (preview allowed; applying requires the writes switch).";

        public static Dictionary<string, object> GetSchema()
        {
            return Obj(new Dictionary<string, object>());
        }

        public static Dictionary<string, object> SaveSchema()
        {
            var side = Obj(new Dictionary<string, object>
            {
                { "categories", new Dictionary<string, object> { { "type", "array" }, { "items", Type("string") }, { "description", "Category names, e.g. Ducts." } } },
                { "set", Str("Name or path of a search or selection set ('*' allowed).") }
            });
            var priority = Obj(new Dictionary<string, object>
            {
                { "name", Str("The BEP's own label, e.g. High, 1 or Critical.") },
                { "color", Str("#RRGGBB.") },
                { "needs_attention", Type("boolean") }
            }, "name");
            var rule = Obj(new Dictionary<string, object>
            {
                { "test", Str("Clash test name, '*' allowed. Use this OR side_a / side_b.") },
                { "side_a", side }, { "side_b", side },
                { "min_overlap_mm", Type("number") },
                { "level", Str("Level name, '*' allowed.") },
                { "priority", Str("A name from priorities.") },
                { "tolerance_mm", Type("number") },
                { "responsible", Str("Party that solves it.") },
                { "source", Str("Where the rule comes from, e.g. BEP section 7.3.") }
            }, "priority");
            var test = Obj(new Dictionary<string, object>
            {
                { "test", Str("Exact clash test name.") }, { "priority", Str("A name from priorities.") }, { "responsible", Str("Party.") }
            }, "test");

            var props = new Dictionary<string, object>
            {
                { "priorities", List(priority, "All priorities, most important first.") },
                { "rules", List(rule, "The whole clash matrix in order; the first match wins.") },
                { "tests", List(test, "Priority / responsible of single tests; wins over the matrix.") },
                { "dry_run", new Dictionary<string, object> { { "type", "boolean" }, { "default", true } } }
            };
            return Obj(props);
        }

        public static Dictionary<string, object> Get(ClashRulesStore store)
        {
            ClashRulesFile file = store.Load();
            Dictionary<string, object> d = file.Rules.ToDictionary();
            d.Remove("version");
            var result = new Dictionary<string, object> { { "path", file.Path }, { "place", file.Place }, { "exists", file.Exists } };
            if (file.Problem != null) { result["problem"] = file.Problem; }
            foreach (var kv in d) { result[kv.Key] = kv.Value; }
            return result;
        }

        private static Dictionary<string, object> Type(string type) { return new Dictionary<string, object> { { "type", type } }; }

        private static Dictionary<string, object> Str(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        private static Dictionary<string, object> List(Dictionary<string, object> items, string description)
        {
            return new Dictionary<string, object> { { "type", "array" }, { "items", items }, { "description", description } };
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> props, params string[] required)
        {
            var d = new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "additionalProperties", false } };
            if (required.Length > 0) { d["required"] = new List<object>(required); }
            return d;
        }
    }

    /// <summary>A rules file is no part of the Navisworks document: no transaction is opened for it.</summary>
    public sealed class NoUndoScope : IUndoScope
    {
        private readonly List<FailureNote> _none = new List<FailureNote>();
        public void BeginGroup(string name) { }
        public void BeginStep(string name) { }
        public void CommitStep() { }
        public void RollbackStep() { }
        public void Assimilate() { }
        public void RollbackGroup() { }
        public IList<FailureNote> Warnings { get { return _none; } }
        public IList<FailureNote> Errors { get { return _none; } }
    }

    public sealed class SaveClashRulesOp : IWriteOp<ClashRulesStore>
    {
        private sealed class State
        {
            internal ClashRulesFile File;
            internal ClashRuleSet Rules;
        }

        public string Name { get { return ClashRulesTools.SaveName; } }
        public string ActionTitle { get { return "Save clash rules"; } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        public Plan BuildPlan(ClashRulesStore store, Dictionary<string, object> arguments)
        {
            ClashRulesFile file = store.Load();
            if (file.Problem != null) { throw new RpcException(ErrorCodes.ToolFailed, file.Problem + " Fix or remove the file first."); }
            Dictionary<string, object> merged = file.Rules.ToDictionary();
            var given = new List<string>();
            foreach (string key in new[] { "priorities", "rules", "tests" })
            {
                object v;
                if (arguments != null && arguments.TryGetValue(key, out v) && v != null) { merged[key] = v; given.Add(key); }
            }
            if (given.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "Nothing to save: give priorities, rules or tests."); }
            ClashRuleSet rules;
            try { rules = ClashRuleSet.Read(merged); }
            catch (ClashRulesException ex) { throw new RpcException(ErrorCodes.InvalidParams, "Not saved: " + ex.Message + "."); }

            var plan = new Plan { State = new State { File = file, Rules = rules } };
            Dictionary<string, object> before = file.Rules.ToDictionary(), after = rules.ToDictionary();
            foreach (string key in given) { Compare(plan, key, (List<object>)before[key], (List<object>)after[key]); }
            plan.Warnings.Add("File: " + file.Path + (file.Exists ? "" : " (new)") + ".");
            return plan;
        }

        /// <summary>Position by position: the order of rules decides which one wins.</summary>
        private static void Compare(Plan plan, string key, List<object> before, List<object> after)
        {
            string label = key == "priorities" ? "priority " : key == "rules" ? "rule " : "test entry ";
            for (int i = 0; i < Math.Max(before.Count, after.Count); i++)
            {
                string a = i < before.Count ? Json.Serialize(before[i]) : "(none)";
                string b = i < after.Count ? Json.Serialize(after[i]) : "(removed)";
                string at = (i + 1).ToString(CultureInfo.InvariantCulture);
                plan.Items.Add(new PlanItem { UniqueId = key + "[" + at + "]", Label = label + at, Before = a, After = b, Unchanged = a == b });
            }
        }

        public Dictionary<string, object> Apply(ClashRulesStore store, Plan plan)
        {
            var state = (State)plan.State;
            try { store.Save(state.File, state.Rules); }
            catch (ClashRulesException ex) { throw new RpcException(ErrorCodes.ToolFailed, ex.Message); }
            return new Dictionary<string, object> { { "path", state.File.Path } };
        }

        /// <summary>The runner's notes promise an undo step; there is none for a file.</summary>
        public static Dictionary<string, object> Tidied(Dictionary<string, object> result)
        {
            object v;
            bool dry = result.TryGetValue("dryRun", out v) && v is bool && (bool)v;
            object can, enabled;
            if (dry && result.TryGetValue("canApply", out can) && can is bool && (bool)can
                && result.TryGetValue("applyEnabled", out enabled) && enabled is bool && (bool)enabled)
            {
                result["note"] = "Preview only: nothing was written. Call again with dry_run=false to save.";
            }
            else if (result.TryGetValue("applied", out v) && v is bool && (bool)v)
            {
                result["note"] = "Saved. The previous file, if there was one, is kept as .bak. Navisworks Undo does not apply to this file.";
            }
            result.Remove("undoName");
            return ClashWriteOp<object>.Tidy(result);
        }
    }

    /// <summary>The optional 'priority' and 'responsible' of the test tools: one entry per test in the rules file.</summary>
    public sealed class TestRuleChange
    {
        private ClashRulesStore _store;
        private ClashRulesFile _file;
        private ClashRuleSet _rules;

        public string Path { get { return _file.Path; } }

        /// <summary>True when the call asks to set or clear something.</summary>
        public static bool Asked(Dictionary<string, object> arguments)
        {
            return Given(arguments, "priority") != null || Given(arguments, "responsible") != null;
        }

        /// <summary>null = not given; "" = clear.</summary>
        private static string Given(Dictionary<string, object> arguments, string name)
        {
            object v;
            if (arguments == null || !arguments.TryGetValue(name, out v) || v == null) { return null; }
            var s = v as string;
            if (s == null || s.Trim().Length > ClashRuleSet.MaxText)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' must be a text of at most " + ClashRuleSet.MaxText + " characters.");
            }
            return s.Trim();
        }

        /// <summary>Adds the preview of the entry of one test to the plan. Null when nothing is asked or it is already so.</summary>
        public static TestRuleChange Plan(ClashRulesStore store, Dictionary<string, object> arguments, string test, Plan plan)
        {
            if (!Asked(arguments)) { return null; }
            if (store == null) { throw new RpcException(ErrorCodes.ToolFailed, "The clash rules file is not available here."); }
            string priority = Given(arguments, "priority"), responsible = Given(arguments, "responsible");
            var item = new PlanItem { UniqueId = test, Label = "priority rules, test " + test };
            plan.Items.Add(item);
            ClashRulesFile file = store.Load();
            if (file.Problem != null)
            {
                item.Error = file.Problem;
                return null;
            }
            ClashRuleSet rules = file.Rules.Copy();
            ClashTestOverride entry = rules.Override(test);
            item.Before = Text(entry);
            if (entry == null) { entry = new ClashTestOverride { Test = test }; rules.Tests.Add(entry); }
            if (priority != null)
            {
                entry.Priority = null;
                if (priority.Length > 0)
                {
                    ClashPriority known = rules.Priority(priority);
                    if (known == null)
                    {
                        rules.Priorities.Add(known = new ClashPriority { Name = priority });
                        plan.Warnings.Add("'" + priority + "' is a new priority: it is added at the END of the priorities (least important), "
                            + "without a colour. Order, colour and 'needs attention' can be changed in the Rules window.");
                    }
                    entry.Priority = known.Name;
                }
            }
            if (responsible != null) { entry.Responsible = responsible.Length > 0 ? responsible : null; }
            if (entry.Priority == null && entry.Responsible == null) { rules.Tests.Remove(entry); entry = null; }
            item.After = Text(entry);
            item.Unchanged = (string)item.Before == (string)item.After;
            if (item.Unchanged) { return null; }
            plan.Warnings.Add("Priority and responsible are kept in " + file.Path + ", not in the Navisworks file; Undo does not revert them.");
            return new TestRuleChange { _store = store, _file = file, _rules = rules };
        }

        private static string Text(ClashTestOverride entry)
        {
            if (entry == null) { return "not set"; }
            return "priority " + (entry.Priority ?? "not set") + ", responsible " + (entry.Responsible ?? "not set");
        }

        public void Write()
        {
            try { _store.Save(_file, _rules); }
            catch (ClashRulesException ex) { throw new RpcException(ErrorCodes.ToolFailed, ex.Message); }
        }

        /// <summary>
        /// The tolerance of the first rule fitting this test, in mm, said in the preview. Null when no rule has one
        /// (or the file cannot be used, which is said too).
        /// </summary>
        public static double? Tolerance(ClashRulesStore store, ClashFacts facts, Plan plan)
        {
            if (store == null) { return null; }
            ClashRulesFile file = store.Load();
            if (file.Problem != null)
            {
                if (file.Exists) { plan.Warnings.Add(file.Problem); }
                return null;
            }
            RuleHit hit = file.Rules.ToleranceFor(facts);
            if (hit == null) { return null; }
            double mm = hit.Rule.ToleranceMm.Value;
            plan.Warnings.Add("tolerance_mm was not given: " + LengthUnits.Text(mm) + " mm is taken from rule "
                + hit.Number.ToString(CultureInfo.InvariantCulture) + " (" + hit.Rule.MatchText + ")"
                + (hit.Rule.Source == null ? "" : ", source: " + hit.Rule.Source) + ", in " + file.Path + ".");
            return mm;
        }

        /// <summary>
        /// What is known about a test side that is given as a set and / or search conditions. Categories are known only
        /// when every OR group requires one.
        /// </summary>
        public static SideFacts Side(string setPath, SearchSpec spec)
        {
            var side = new SideFacts();
            if (setPath != null)
            {
                string name = setPath.Substring(setPath.LastIndexOf('/') + 1);
                side.InSet = pattern => ClashRuleSet.Wildcard(pattern, setPath) || ClashRuleSet.Wildcard(pattern, name);
            }
            if (spec == null) { return side; }
            var categories = new List<string>();
            foreach (List<ConditionSpec> group in spec.Groups)
            {
                string category = null;
                foreach (ConditionSpec c in group)
                {
                    if (c.Op == ConditionOp.EqualTo && c.Value is string
                        && string.Equals(c.Property, "Category", StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(c.Category, "Element", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(c.Category, "Element Properties", StringComparison.OrdinalIgnoreCase)))
                    {
                        category = (string)c.Value;
                        break;
                    }
                }
                if (category == null) { return side; }
                categories.Add(category);
            }
            side.Categories = categories;
            return side;
        }
    }
}
