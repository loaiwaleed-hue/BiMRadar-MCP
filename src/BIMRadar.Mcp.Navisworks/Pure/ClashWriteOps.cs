using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Base of the clash write tools: they run through the shared WriteRunner on an IClashStore.</summary>
    public abstract class ClashWriteOp<T> : IWriteOp<IClashStore<T>> where T : class
    {
        public const string UndoNotVerified =
            "It has not been verified in a live Navisworks that Undo reverts Clash Detective changes; check with a copy of the model first.";

        public abstract string Name { get; }
        public abstract string ActionTitle { get; }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public virtual bool Irreversible { get { return false; } }

        public Plan BuildPlan(IClashStore<T> store, Dictionary<string, object> arguments)
        {
            var plan = new Plan();
            Build(store, arguments, plan);
            plan.Warnings.Add(UndoNotVerified);
            return plan;
        }

        protected abstract void Build(IClashStore<T> store, Dictionary<string, object> arguments, Plan plan);

        public abstract Dictionary<string, object> Apply(IClashStore<T> store, Plan plan);

        /// <summary>
        /// Clash items have no Revit ids: rename uniqueId to id and drop elementId in the preview items.
        /// </summary>
        public static Dictionary<string, object> Tidy(Dictionary<string, object> result)
        {
            object items;
            var list = result.TryGetValue("items", out items) ? items as List<object> : null;
            if (list != null)
            {
                foreach (object o in list)
                {
                    var d = (Dictionary<string, object>)o;
                    if (!d.ContainsKey("uniqueId")) { continue; }
                    d["id"] = d["uniqueId"];
                    d.Remove("uniqueId");
                    d.Remove("elementId");
                }
            }
            return result;
        }
    }

    /// <summary>set_clash_status, assign_clash and comment_clash: one change per listed result.</summary>
    public abstract class ClashResultEditOp<T> : ClashWriteOp<T> where T : class
    {
        protected override void Build(IClashStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            IList<string> ids = ClashArgs.ResultIds(arguments);
            string value = Value(arguments);
            IList<ClashTestEntry> tests = store.Tests();
            string only = ReadArgs.Text(arguments, "test", false);
            if (only != null) { tests = new[] { ClashArgs.FindTest(tests, only) }; }
            var changed = new List<KeyValuePair<string, string>>();
            plan.State = changed;
            foreach (var hit in ClashArgs.FindResults(store, tests, ids))
            {
                string before = Before(store, hit.Value);
                plan.Items.Add(new PlanItem
                {
                    UniqueId = hit.Value.Id,
                    Label = hit.Key.Name + " / " + hit.Value.Name,
                    Before = before,
                    After = value,
                    Unchanged = IsSame(before, value),
                    State = hit.Value
                });
                if (!IsSame(before, value)) { changed.Add(new KeyValuePair<string, string>(hit.Key.Id, hit.Value.Id)); }
            }
        }

        protected abstract string Value(Dictionary<string, object> arguments);
        protected abstract string Before(IClashStore<T> store, ClashResultEntry result);
        protected abstract void Edit(IClashStore<T> store, ClashResultEntry result, string value);
        protected virtual bool IsSame(string before, string after) { return before == after; }

        public override Dictionary<string, object> Apply(IClashStore<T> store, Plan plan)
        {
            int changed = 0;
            foreach (PlanItem item in plan.Items)
            {
                if (item.Unchanged) { continue; }
                Edit(store, (ClashResultEntry)item.State, (string)item.After);
                changed++;
            }
            ClashEdits.Raise((List<KeyValuePair<string, string>>)plan.State);
            return new Dictionary<string, object> { { "changed", changed } };
        }
    }

    public sealed class SetClashStatusOp<T> : ClashResultEditOp<T> where T : class
    {
        public override string Name { get { return "set_clash_status"; } }
        public override string ActionTitle { get { return "Set clash status"; } }
        protected override string Value(Dictionary<string, object> a) { return ClashStatus.Parse(ReadArgs.Text(a, "status", true)); }
        protected override string Before(IClashStore<T> store, ClashResultEntry r) { return r.Status; }
        protected override void Edit(IClashStore<T> store, ClashResultEntry r, string value) { store.SetStatus(r, value); }
    }

    public sealed class AssignClashOp<T> : ClashResultEditOp<T> where T : class
    {
        public const int MaxName = 200;

        public override string Name { get { return "assign_clash"; } }
        public override string ActionTitle { get { return "Assign clashes"; } }

        protected override string Value(Dictionary<string, object> a)
        {
            object v;
            var s = a != null && a.TryGetValue("assigned_to", out v) ? v as string : null;
            if (s == null || s.Length > MaxName)
            {
                throw ClashArgs.Bad("'assigned_to' is required: a string of at most " + MaxName + " characters (\"\" clears it).");
            }
            return s.Trim();
        }

        protected override string Before(IClashStore<T> store, ClashResultEntry r) { return store.Details(r).AssignedTo ?? ""; }
        protected override void Edit(IClashStore<T> store, ClashResultEntry r, string value) { store.Assign(r, value); }
    }

    public sealed class CommentClashOp<T> : ClashResultEditOp<T> where T : class
    {
        public const int MaxComment = 2000;

        public override string Name { get { return "comment_clash"; } }
        public override string ActionTitle { get { return "Comment clashes"; } }

        protected override string Value(Dictionary<string, object> a)
        {
            string s = ReadArgs.Text(a, "comment", true).Trim();
            if (s.Length == 0 || s.Length > MaxComment) { throw ClashArgs.Bad("'comment' must have 1 to " + MaxComment + " characters."); }
            return s;
        }

        // A comment is always added, never replaced, so there is no "already as requested".
        protected override string Before(IClashStore<T> store, ClashResultEntry r)
        {
            try { return store.Comments(r).Count + " comment(s)"; }
            catch (CommentsUnavailableException) { return "comments cannot be read"; }
        }

        protected override bool IsSame(string before, string after) { return false; }
        protected override void Edit(IClashStore<T> store, ClashResultEntry r, string value) { store.AddComment(r, value); }
    }

    /// <summary>
    /// run_clash_test. Running replaces the test's results and it is not known whether Undo brings them back, so it
    /// is marked irreversible and the preview says so. No question: status, comments and assignments of the clashes
    /// were kept on a new run when tried live.
    /// </summary>
    public sealed class RunClashTestOp<T> : ClashWriteOp<T>, IAsksBeforeLoss where T : class
    {
        public const string RunWarning =
            "Running a test replaces its results. It may NOT be possible to undo this; save a copy of the file first if the current results matter.";

        public override string Name { get { return "run_clash_test"; } }
        public override string ActionTitle { get { return "Run clash test"; } }
        public override bool Irreversible { get { return true; } }
        public string LossQuestion(Plan plan) { return null; }

        /// <summary>The project's clash rules: where 'priority' and 'responsible' of a test are kept.</summary>
        public ClashRulesStore Rules;

        protected override void Build(IClashStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            string wanted = ReadArgs.Text(arguments, "test", false);
            object v;
            bool all = arguments != null && arguments.TryGetValue("all", out v) && v is bool && (bool)v;
            if ((wanted != null) == all) { throw ClashArgs.Bad("Give either 'test' (name or id) or 'all': true."); }
            IList<ClashTestEntry> tests = store.Tests();
            if (wanted != null) { tests = new[] { ClashArgs.FindTest(tests, wanted) }; }
            if (all && TestRuleChange.Asked(arguments)) { throw ClashArgs.Bad("'priority' and 'responsible' are set for one test: give 'test', not 'all'."); }
            foreach (ClashTestEntry t in tests)
            {
                int total;
                ClashStatus.Count(store.Results(t), out total);
                plan.Items.Add(new PlanItem
                {
                    UniqueId = t.Id,
                    Label = t.Name,
                    Before = t.Status + ", " + total + " result(s), last run " + (t.LastRun.HasValue ? ClashQueries<T>.Time(t.LastRun) : "never"),
                    After = "run again",
                    State = t
                });
            }
            if (wanted != null) { plan.State = TestRuleChange.Plan(Rules, arguments, tests[0].Name, plan); }
            plan.Warnings.Add(RunWarning);
        }

        public override Dictionary<string, object> Apply(IClashStore<T> store, Plan plan)
        {
            var ran = new List<object>();
            var change = plan.State as TestRuleChange;
            if (change != null) { change.Write(); } // first: a run cannot be taken back
            foreach (PlanItem item in plan.Items)
            {
                var test = item.State as ClashTestEntry;
                if (test == null) { continue; } // the rules entry
                store.RunTest(test);
                ClashEdits.Ran(test.Id);
                int total;
                Dictionary<string, object> counts = ClashStatus.Count(store.Results(test), out total);
                ran.Add(new Dictionary<string, object> { { "id", test.Id }, { "name", test.Name }, { "resultCount", total }, { "resultsByStatus", counts } });
            }
            var result = new Dictionary<string, object> { { "ran", ran } };
            if (change != null) { result["rulesFile"] = change.Path; }
            return result;
        }

        /// <summary>The runner's standard note promises a clean undo, which is not true for a test run.</summary>
        public static Dictionary<string, object> Tidied(Dictionary<string, object> result)
        {
            object applied;
            if (result.TryGetValue("applied", out applied) && applied is bool && (bool)applied)
            {
                result["note"] = "Ran. " + RunWarning;
                object summary;
                var map = result.TryGetValue("result", out summary) ? summary as Dictionary<string, object> : null;
                if (map != null && map.ContainsKey("rulesFile"))
                {
                    result["note"] = result["note"] + " The priority / responsible entry in the rules file is not part of Undo.";
                }
            }
            return Tidy(result);
        }
    }
}
