using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Decides which group each clash goes into.</summary>
    public static class ClashGrouping
    {
        public const int MaxMoves = 500;
        public const int MaxGroups = 100;
        public const int MaxGroupName = 200;

        /// <summary>Where a level name is looked for, first rule first (category / property display names).</summary>
        internal static readonly string[][] LevelRules =
        {
            new[] { "Level", "Name" }, new[] { "Element", "Level" }, new[] { "Element", "Reference Level" },
            new[] { "Element", "Base Constraint" }, new[] { "Item", "Layer" }
        };

        /// <summary>
        /// The value of one of the rules on the item or else its nearest ancestor. Null when none has it.
        /// </summary>
        public static string FromItem<T>(INavisModel<T> model, T item, IList<string[]> rules) where T : class
        {
            T current = item;
            for (int level = 0; current != null && level < ItemId.MaxPathLength; level++)
            {
                IList<PropertyRow> rows = model.Properties(current);
                foreach (string[] rule in rules)
                {
                    foreach (PropertyRow row in rows)
                    {
                        if (string.Equals(row.Category.Trim(), rule[0], StringComparison.OrdinalIgnoreCase)
                            && string.Equals(row.Name.Trim(), rule[1], StringComparison.OrdinalIgnoreCase)
                            && row.Value.Trim().Length > 0)
                        {
                            return row.Value.Trim();
                        }
                    }
                }
                current = model.Parent(current);
            }
            return null;
        }

        public static string Level<T>(INavisModel<T> model, T item) where T : class
        {
            return FromItem(model, item, LevelRules);
        }
    }

    /// <summary>group_clashes: by an explicit list, or by level, grid intersection or a property of item 1.</summary>
    public sealed class GroupClashesOp<T> : ClashWriteOp<T> where T : class
    {
        private readonly INavisModel<T> _model;
        private readonly ScanBudget _budget;

        public GroupClashesOp(INavisModel<T> model, ScanBudget budget)
        {
            _model = model;
            _budget = budget;
        }

        public override string Name { get { return "group_clashes"; } }
        public override string ActionTitle { get { return "Group clashes"; } }

        private sealed class Move
        {
            public ClashTestEntry Test;
            public ClashResultEntry Result;
        }

        protected override void Build(IClashStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            string by = ReadArgs.Text(arguments, "by", true);
            string testName = ReadArgs.Text(arguments, "test", true);
            ClashTestEntry test = ClashArgs.FindTest(store.Tests(), testName);
            if (by == "list")
            {
                string name = GroupName(ReadArgs.Text(arguments, "group_name", true));
                foreach (var hit in ClashArgs.FindResults(store, new[] { test }, ClashArgs.ResultIds(arguments)))
                {
                    Add(plan, test, hit.Value, name);
                }
                return;
            }

            Func<ClashResultEntry, string> key;
            if (by == "level")
            {
                key = r => { T item = store.Details(r).Item1; return item == null ? null : ClashGrouping.Level(_model, item); };
            }
            else if (by == "grid")
            {
                key = store.GridName;
            }
            else if (by == "item1_property")
            {
                var rule = new[] { new[] { ReadArgs.Text(arguments, "category", true), ReadArgs.Text(arguments, "property", true) } };
                key = r => { T item = store.Details(r).Item1; return item == null ? null : ClashGrouping.FromItem(_model, item, rule); };
            }
            else
            {
                throw ClashArgs.Bad("'by' must be one of: list, level, grid, item1_property.");
            }

            // Automatic grouping only touches results that are not in a group yet: existing groups are someone's work.
            var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int noKey = 0, left = 0;
            foreach (ClashResultEntry r in store.Results(test))
            {
                if (r.GroupName != null) { continue; }
                if (plan.Items.Count >= ClashGrouping.MaxMoves || !_budget.Take()) { left++; continue; }
                string value = key(r);
                if (string.IsNullOrEmpty(value)) { noKey++; continue; }
                value = TextLimit.Cap(value, ClashGrouping.MaxGroupName);
                if (!groups.Contains(value) && groups.Count >= ClashGrouping.MaxGroups) { left++; continue; }
                groups.Add(value);
                Add(plan, test, r, value);
            }
            if (noKey > 0) { plan.Warnings.Add(noKey + " ungrouped result(s) have no value to group by and stay ungrouped."); }
            if (left > 0)
            {
                plan.Warnings.Add(left + " ungrouped result(s) were left out (limits: " + ClashGrouping.MaxMoves + " results, "
                    + ClashGrouping.MaxGroups + " groups per call, and the request time). Run the call again for the rest.");
            }
        }

        private static string GroupName(string name)
        {
            string s = name.Trim();
            if (s.Length == 0 || s.Length > ClashGrouping.MaxGroupName)
            {
                throw ClashArgs.Bad("'group_name' must have 1 to " + ClashGrouping.MaxGroupName + " characters.");
            }
            return s;
        }

        private static void Add(Plan plan, ClashTestEntry test, ClashResultEntry r, string group)
        {
            plan.Items.Add(new PlanItem
            {
                UniqueId = r.Id,
                Label = test.Name + " / " + r.Name,
                Before = r.GroupName ?? "",
                After = group,
                Unchanged = string.Equals(r.GroupName, group, StringComparison.OrdinalIgnoreCase),
                State = new Move { Test = test, Result = r }
            });
        }

        public override Dictionary<string, object> Apply(IClashStore<T> store, Plan plan)
        {
            var order = new List<string>();
            var groups = new Dictionary<string, List<ClashResultEntry>>(StringComparer.OrdinalIgnoreCase);
            ClashTestEntry test = null;
            foreach (PlanItem item in plan.Items)
            {
                if (item.Unchanged) { continue; }
                var move = (Move)item.State;
                test = move.Test;
                string name = (string)item.After;
                List<ClashResultEntry> list;
                if (!groups.TryGetValue(name, out list))
                {
                    groups[name] = list = new List<ClashResultEntry>();
                    order.Add(name);
                }
                list.Add(move.Result);
            }
            var done = new List<object>();
            foreach (string name in order)
            {
                store.MoveIntoGroup(test, name, groups[name]);
                done.Add(new Dictionary<string, object> { { "group", name }, { "moved", groups[name].Count } });
            }
            return new Dictionary<string, object> { { "groups", done } };
        }
    }
}
