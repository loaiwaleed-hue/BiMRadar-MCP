using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One side of a clash test to be written. Set or Items or neither (keep what is there).</summary>
    public sealed class SideSpec<T> where T : class
    {
        public SetNode Set;
        public IList<T> Items;
        public bool? SelfIntersect;

        public bool Empty { get { return Set == null && Items == null && !SelfIntersect.HasValue; } }
    }

    /// <summary>A clash test to create (ExistingId null) or to change. Null members keep the current value.</summary>
    public sealed class ClashTestSpec<T> where T : class
    {
        public string ExistingId;
        public string Name;
        /// <summary>The host's name of the test type (Hard, HardConservative, Clearance, Duplicate).</summary>
        public string Type;
        /// <summary>In document units.</summary>
        public double? Tolerance;
        public SideSpec<T> A = new SideSpec<T>();
        public SideSpec<T> B = new SideSpec<T>();
    }

    public sealed class ClashTestSettings
    {
        public string Type;
        /// <summary>In document units.</summary>
        public double Tolerance;
    }

    /// <summary>The Clash Detective operations that create and change tests.</summary>
    public interface IClashTestStore<T> : IClashStore<T> where T : class
    {
        /// <summary>Null when they cannot be read in this version.</summary>
        ClashTestSettings Settings(ClashTestEntry test);
        void SaveTest(ClashTestSpec<T> spec);
    }

    public static class ClashTestTypes
    {
        public static readonly string[] Names = { "hard", "hard_conservative", "clearance", "duplicates" };
        private static readonly string[] Host = { "Hard", "HardConservative", "Clearance", "Duplicate" };

        public static string ToHost(string name)
        {
            string s = (name ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < Names.Length; i++)
            {
                if (Names[i] == s) { return Host[i]; }
            }
            throw new RpcException(ErrorCodes.InvalidParams, "Unknown clash type '" + TextLimit.Cap(s, 40) + "'. Use one of: " + string.Join(", ", Names) + ".");
        }
    }

    /// <summary>What the three test-writing tools share.</summary>
    public abstract class ClashTestOp<T> : IWriteOp<IClashTestStore<T>> where T : class
    {
        public const double MaxToleranceMm = 100000;
        public const int MaxSideIds = 5000;
        public const int DefaultResults = 20;
        public const int MaxResults = 50;

        protected readonly ISetStore<T> Sets;
        protected readonly INavisModel<T> Model;
        protected readonly PathCache Cache;
        protected readonly ScanBudget Budget;

        protected ClashTestOp(ISetStore<T> sets, INavisModel<T> model, PathCache cache, ScanBudget budget)
        {
            Sets = sets;
            Model = model;
            Cache = cache;
            Budget = budget;
        }

        public abstract string Name { get; }
        public abstract string ActionTitle { get; }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        /// <summary>Set while planning: a call that runs the test is treated like run_clash_test.</summary>
        public bool Irreversible { get; protected set; }

        public Plan BuildPlan(IClashTestStore<T> store, Dictionary<string, object> arguments)
        {
            var plan = new Plan();
            Build(store, arguments ?? new Dictionary<string, object>(), plan);
            plan.Warnings.Add(ClashWriteOp<T>.UndoNotVerified);
            if (Irreversible) { plan.Warnings.Add(RunClashTestOp<T>.RunWarning); }
            return plan;
        }

        protected abstract void Build(IClashTestStore<T> store, Dictionary<string, object> arguments, Plan plan);

        public abstract Dictionary<string, object> Apply(IClashTestStore<T> store, Plan plan);

        /// <summary>Tolerance in mm to document units; null when not given.</summary>
        protected static double? Tolerance(Dictionary<string, object> args, IClashTestStore<T> store, out double? mm)
        {
            mm = null;
            object v;
            if (!args.TryGetValue("tolerance_mm", out v) || v == null) { return null; }
            double d = v is long ? (long)v : v is double ? (double)v : double.NaN;
            if (!(d >= 0 && d <= MaxToleranceMm))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'tolerance_mm' must be a number from 0 to " + MaxToleranceMm + ".");
            }
            mm = d;
            return d / LengthUnits.RequireMillimetres(store.Units);
        }

        protected static bool? Optional(Dictionary<string, object> args, string name)
        {
            object v;
            return args.TryGetValue(name, out v) && v != null ? (bool?)SetArgs.Flag(args, name) : null;
        }

        /// <summary>A set name or path (string), or a list of item ids.</summary>
        protected SideSpec<T> Side(Dictionary<string, object> args, string name, out string text)
        {
            text = null;
            var side = new SideSpec<T>();
            object v;
            if (!args.TryGetValue(name, out v) || v == null) { return side; }
            if (v is string)
            {
                side.Set = SetPaths.Find(Sets.Tree(), (string)v, false);
                text = "set " + side.Set.Path;
                return side;
            }
            IList<string> ids = ReadArgs.Ids(args, name, MaxSideIds);
            if (ids.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "'" + name + "' is an empty list."); }
            var items = new List<T>();
            foreach (Located<T> found in new ItemLocator<T>(Model, Cache).Resolve(ids, Budget)) { items.Add(found.Item); }
            side.Items = items;
            text = items.Count + " item(s)";
            return side;
        }

        /// <summary>The test of this name, or null. Several of the same name cannot be addressed by name.</summary>
        protected static ClashTestEntry ByName(IClashTestStore<T> store, string name)
        {
            var found = new List<ClashTestEntry>();
            foreach (ClashTestEntry t in store.Tests())
            {
                if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) { found.Add(t); }
            }
            if (found.Count > 1)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Several clash tests are named '" + name + "'; rename them in Navisworks or use another name.");
            }
            return found.Count == 0 ? null : found[0];
        }

        protected static string Settings(IClashTestStore<T> store, ClashTestEntry test)
        {
            ClashTestSettings s = store.Settings(test);
            if (s == null) { return "existing test"; }
            double? mm = LengthUnits.ToMillimetres(store.Units);
            return s.Type + (mm.HasValue ? ", tolerance " + LengthUnits.Text(s.Tolerance * mm.Value) + " mm" : "");
        }

        protected static string After(string type, double? mm, string a, string b)
        {
            var parts = new List<string>();
            if (type != null) { parts.Add(type); }
            if (mm.HasValue) { parts.Add("tolerance " + LengthUnits.Text(mm.Value) + " mm"); }
            if (a != null) { parts.Add("A = " + a); }
            if (b != null) { parts.Add("B = " + b); }
            return parts.Count == 0 ? "self-intersect options" : string.Join(", ", parts);
        }

        /// <summary>Saves the test and returns it as Navisworks now lists it.</summary>
        protected static ClashTestEntry Save(IClashTestStore<T> store, ClashTestSpec<T> spec)
        {
            store.SaveTest(spec);
            foreach (ClashTestEntry t in store.Tests())
            {
                if (spec.ExistingId != null && string.Equals(t.Id, spec.ExistingId, StringComparison.OrdinalIgnoreCase)) { return t; }
            }
            ClashTestEntry saved = ByName(store, spec.Name);
            if (saved == null) { throw new InvalidOperationException("The clash test '" + spec.Name + "' was not found after saving it."); }
            return saved;
        }

        protected static void Counts(IClashTestStore<T> store, ClashTestEntry test, Dictionary<string, object> into)
        {
            int total;
            Dictionary<string, object> counts = ClashStatus.Count(store.Results(test), out total);
            into["resultCount"] = total;
            into["resultsByStatus"] = counts;
        }

        /// <summary>
        /// Moves the fields of the apply summary to the top of the tool result (so recipes can write
        /// {{steps.N.result.resultIds}}), and corrects the runner's note when a test was run.
        /// </summary>
        public static Dictionary<string, object> Tidied(Dictionary<string, object> result)
        {
            object v;
            if (result.TryGetValue("result", out v))
            {
                var summary = v as Dictionary<string, object>;
                if (summary != null)
                {
                    foreach (var kv in summary) { result[kv.Key] = kv.Value; }
                    result.Remove("result");
                    if (summary.ContainsKey("resultCount")) { result["note"] = "Saved and ran. " + RunClashTestOp<T>.RunWarning; }
                }
            }
            return ClashWriteOp<T>.Tidy(result);
        }
    }

    public sealed class CreateClashTestOp<T> : ClashTestOp<T> where T : class
    {
        public CreateClashTestOp(ISetStore<T> sets, INavisModel<T> model, PathCache cache, ScanBudget budget)
            : base(sets, model, cache, budget) { }

        public override string Name { get { return "create_clash_test"; } }
        public override string ActionTitle { get { return "Create clash test"; } }

        protected override void Build(IClashTestStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            string name = ReadArgs.Text(arguments, "name", true).Trim();
            if (name.Length == 0 || name.Length > SetPaths.MaxName)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'name' must have 1 to " + SetPaths.MaxName + " characters.");
            }
            string typeName = (ReadArgs.Text(arguments, "type", false) ?? "hard").ToLowerInvariant();
            double? mm;
            double? tolerance = Tolerance(arguments, store, out mm);
            if (!tolerance.HasValue) { tolerance = 0; mm = 0; }
            string textA, textB;
            var spec = new ClashTestSpec<T> { Name = name, Type = ClashTestTypes.ToHost(typeName), Tolerance = tolerance };
            spec.A = Side(arguments, "selection_a", out textA);
            spec.B = Side(arguments, "selection_b", out textB);
            if (textA == null || textB == null) { throw new RpcException(ErrorCodes.InvalidParams, "'selection_a' and 'selection_b' are required."); }
            spec.A.SelfIntersect = SetArgs.Flag(arguments, "self_intersect_a");
            spec.B.SelfIntersect = SetArgs.Flag(arguments, "self_intersect_b");

            ClashTestEntry existing = ByName(store, name);
            if (existing != null) { spec.ExistingId = existing.Id; }
            var item = new PlanItem
            {
                UniqueId = existing == null ? name : existing.Id,
                Label = "clash test " + name,
                Before = existing == null ? "does not exist" : Settings(store, existing),
                After = After(typeName, mm, textA, textB)
            };
            if (existing != null && !SetArgs.Flag(arguments, "overwrite"))
            {
                item.Error = "A clash test '" + name + "' already exists. Pass overwrite=true to change it, or use update_clash_test.";
            }
            plan.Items.Add(item);
            Irreversible = SetArgs.Flag(arguments, "run");
            plan.State = spec;
        }

        public override Dictionary<string, object> Apply(IClashTestStore<T> store, Plan plan)
        {
            ClashTestEntry test = Save(store, (ClashTestSpec<T>)plan.State);
            var result = new Dictionary<string, object> { { "test", test.Name }, { "testId", test.Id } };
            if (Irreversible)
            {
                store.RunTest(test);
                Counts(store, test, result);
            }
            return result;
        }
    }

    public sealed class UpdateClashTestOp<T> : ClashTestOp<T> where T : class
    {
        public UpdateClashTestOp(ISetStore<T> sets, INavisModel<T> model, PathCache cache, ScanBudget budget)
            : base(sets, model, cache, budget) { }

        public override string Name { get { return "update_clash_test"; } }
        public override string ActionTitle { get { return "Update clash test"; } }

        protected override void Build(IClashTestStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            ClashTestEntry test = ClashArgs.FindTest(store.Tests(), ReadArgs.Text(arguments, "test", true));
            string typeName = ReadArgs.Text(arguments, "type", false);
            double? mm;
            string textA, textB;
            var spec = new ClashTestSpec<T> { ExistingId = test.Id, Name = test.Name };
            if (typeName != null)
            {
                typeName = typeName.ToLowerInvariant();
                spec.Type = ClashTestTypes.ToHost(typeName);
            }
            spec.Tolerance = Tolerance(arguments, store, out mm);
            spec.A = Side(arguments, "selection_a", out textA);
            spec.B = Side(arguments, "selection_b", out textB);
            spec.A.SelfIntersect = Optional(arguments, "self_intersect_a");
            spec.B.SelfIntersect = Optional(arguments, "self_intersect_b");
            if (spec.Type == null && !spec.Tolerance.HasValue && spec.A.Empty && spec.B.Empty)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Nothing to change: give type, tolerance_mm, selection_a, selection_b or a self_intersect flag.");
            }
            plan.Items.Add(new PlanItem
            {
                UniqueId = test.Id,
                Label = "clash test " + test.Name,
                Before = Settings(store, test),
                After = After(typeName, mm, textA, textB)
            });
            plan.Warnings.Add("Existing results are not recalculated until the test is run again.");
            plan.State = spec;
        }

        public override Dictionary<string, object> Apply(IClashTestStore<T> store, Plan plan)
        {
            ClashTestEntry test = Save(store, (ClashTestSpec<T>)plan.State);
            return new Dictionary<string, object> { { "test", test.Name }, { "testId", test.Id } };
        }
    }

    /// <summary>clash_between: two search (or existing) sets, one test, one run, in one call.</summary>
    public sealed class ClashBetweenOp<T> : ClashTestOp<T> where T : class
    {
        public const string SetPrefix = "BIMRadar \u2013 ";

        public ClashBetweenOp(ISetStore<T> sets, INavisModel<T> model, PathCache cache, ScanBudget budget)
            : base(sets, model, cache, budget) { }

        public override string Name { get { return "clash_between"; } }
        public override string ActionTitle { get { return "Clash between"; } }

        private sealed class Half
        {
            internal SetNode Existing;
            internal SetTarget Target;
            internal SearchSpec Spec;
            internal string Path;
            internal int Count;
        }

        private sealed class State
        {
            internal Half A, B;
            internal ClashTestSpec<T> Spec;
            internal int Results;
            internal bool ByElement;
        }

        protected override void Build(IClashTestStore<T> store, Dictionary<string, object> arguments, Plan plan)
        {
            // Names end up in set names, so they follow the set name rules.
            string name = SetPaths.Name(ReadArgs.Text(arguments, "name", true), "name");
            string typeName = (ReadArgs.Text(arguments, "type", false) ?? "hard").ToLowerInvariant();
            double? mm;
            double? tolerance = Tolerance(arguments, store, out mm);
            if (!tolerance.HasValue) { tolerance = 0; mm = 0; }
            var state = new State
            {
                Results = ReadArgs.Whole(arguments, "results", DefaultResults, 1, MaxResults),
                ByElement = ClashQueries<T>.GroupByElement(arguments),
                Spec = new ClashTestSpec<T> { Name = name, Type = ClashTestTypes.ToHost(typeName), Tolerance = tolerance }
            };
            List<string> folder = SetPaths.Folder(ReadArgs.Text(arguments, "folder", false));
            IList<SetNode> tree = Sets.Tree();
            state.A = Build(arguments, "a", SetPrefix + name + " \u2013 A", folder, tree, plan);
            state.B = Build(arguments, "b", SetPrefix + name + " \u2013 B", folder, tree, plan);
            if (state.A.Target != null && state.B.Target != null && SetPaths.Same(state.A.Path, state.B.Path))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'a_name' and 'b_name' must differ.");
            }
            state.Spec.A.SelfIntersect = SetArgs.Flag(arguments, "self_intersect_a");
            state.Spec.B.SelfIntersect = SetArgs.Flag(arguments, "self_intersect_b");

            ClashTestEntry existing = ByName(store, name);
            if (existing != null) { state.Spec.ExistingId = existing.Id; }
            plan.Items.Add(new PlanItem
            {
                UniqueId = existing == null ? name : existing.Id,
                Label = "clash test " + name,
                Before = existing == null ? "does not exist" : Settings(store, existing),
                After = After(typeName, mm, "set " + state.A.Path, "set " + state.B.Path) + ", then run"
            });
            Irreversible = true;
            plan.State = state;
        }

        private Half Build(Dictionary<string, object> arguments, string key, string defaultName, List<string> folder, IList<SetNode> tree, Plan plan)
        {
            object v;
            if (!arguments.TryGetValue(key, out v) || v == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "' is required: an existing set name, or a list of conditions.");
            }
            string given = ReadArgs.Text(arguments, key + "_name", false);
            var half = new Half();
            if (v is string)
            {
                if (given != null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + key + "_name' only applies when '" + key + "' is a list of conditions."); }
                half.Existing = SetPaths.Find(tree, (string)v, false);
                half.Path = half.Existing.Path;
                half.Count = Sets.CountSet(half.Existing);
            }
            else
            {
                half.Spec = SearchSpec.Parse(v, key);
                half.Target = SetTarget.Locate(tree, folder, given == null ? defaultName : SetPaths.Name(given, key + "_name"));
                half.Path = half.Target.Path;
                half.Count = Sets.CountMatches(half.Spec);
                half.Target.Preview(plan, "search set: " + half.Spec.Text + " (" + half.Count + " item(s) now)", true);
            }
            if (half.Count == 0) { plan.Warnings.Add("Side " + key.ToUpperInvariant() + " has no items now, so the test will find nothing."); }
            return half;
        }

        public override Dictionary<string, object> Apply(IClashTestStore<T> store, Plan plan)
        {
            var state = (State)plan.State;
            foreach (Half half in new[] { state.A, state.B })
            {
                if (half.Spec != null) { Sets.SaveSearchSet(half.Target.Folder, half.Target.Name, half.Spec); }
            }
            // Positions can shift while sets are inserted, so both are looked up after both are saved.
            IList<SetNode> tree = Sets.Tree();
            state.Spec.A.Set = Saved(tree, state.A);
            state.Spec.B.Set = Saved(tree, state.B);

            ClashTestEntry test = Save(store, state.Spec);
            store.RunTest(test);

            var result = new Dictionary<string, object>
            {
                { "test", test.Name }, { "testId", test.Id },
                { "setA", state.A.Path }, { "setB", state.B.Path },
                { "itemsA", state.A.Count }, { "itemsB", state.B.Count }
            };
            Counts(store, test, result);

            double mm = LengthUnits.RequireMillimetres(store.Units);
            var locator = new ItemLocator<T>(Model, Cache);
            var results = new List<object>();
            var ids = new List<object>();
            var every = new List<ClashResultEntry>(store.Results(test));
            for (int i = 0; i < every.Count && i < state.Results; i++)
            {
                ids.Add(every[i].Id);
                if (!state.ByElement && Budget.Take()) { results.Add(ClashQueries<T>.Describe(store, Model, locator, every[i], mm)); }
            }
            result["resultIds"] = ids;
            if (state.ByElement)
            {
                ElementPairs<T> pairs = ElementPairs<T>.Build(store, Model, locator, every, Budget);
                result["pairCount"] = pairs.Count;
                result["pairs"] = pairs.Rows(0, state.Results, mm);
                if (!pairs.Complete) { result["pairsFromFirstResults"] = pairs.Examined; }
            }
            else { result["results"] = results; }
            return result;
        }

        private static SetNode Saved(IList<SetNode> tree, Half half)
        {
            if (half.Existing != null) { return SetPaths.Find(tree, half.Path, false); }
            SetNode node = SetPaths.Child(tree, half.Target.Folder, half.Target.Name);
            if (node == null) { throw new InvalidOperationException("The set '" + half.Path + "' was not found after saving it."); }
            return node;
        }
    }
}
