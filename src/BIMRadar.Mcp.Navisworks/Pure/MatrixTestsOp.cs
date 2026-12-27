using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>What the matrix window asks for.</summary>
    public sealed class MatrixRequest
    {
        public ClashMatrix Matrix;
        /// <summary>One per matrix element.</summary>
        public IList<MatrixFind> Finds;
        /// <summary>Items found per element; null when it was not counted.</summary>
        public IList<int?> Counts;
        /// <summary>Per element the numbers of the models its items are in; null when not known.</summary>
        public IList<List<int>> In;
        /// <summary>Per element why its search failed, or null.</summary>
        public IList<string> Errors;
        /// <summary>The set folder; empty for the top level.</summary>
        public string Folder;
        /// <summary>For tests the matrix gives no value; null when the user gave none.</summary>
        public double? HardMm;
        public double? ClearanceMm;
        /// <summary>Only tests where both sides find items now.</summary>
        public bool OnlyFilled;
        /// <summary>Change tests that are there already; else they are left as they are.</summary>
        public bool UpdateExisting;
        /// <summary>"A_Walls_VS_Doors" instead of the matrix's own test name.</summary>
        public bool PriorityInName;
        public string File;
    }

    /// <summary>
    /// The clash matrix as search sets and clash tests: one set per element, one test per cell, the priority of each
    /// test in the project's clash rules. One undo step for the sets and tests.
    /// </summary>
    public sealed class MatrixTestsOp<T> : IWriteOp<IClashTestStore<T>> where T : class
    {
        private readonly MatrixRequest _request;
        private readonly ISetStore<T> _sets;
        private readonly ClashRulesStore _rules;

        private sealed class State
        {
            internal readonly Dictionary<int, SetTarget> Sets = new Dictionary<int, SetTarget>();
            internal readonly List<KeyValuePair<MatrixTest, ClashTestSpec<T>>> Tests = new List<KeyValuePair<MatrixTest, ClashTestSpec<T>>>();
            internal int Created;
            internal int Updated;
            internal int Left;
            internal int Empty;
        }

        public MatrixTestsOp(MatrixRequest request, ISetStore<T> sets, ClashRulesStore rules)
        {
            _request = request;
            _sets = sets;
            _rules = rules;
        }

        public string Name { get { return "matrix_clash_tests"; } }
        public string ActionTitle { get { return "Clash tests from matrix"; } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        /// <summary>The tests this request would make, before looking at what is there.</summary>
        public static List<MatrixTest> Wanted(MatrixRequest r)
        {
            Func<int, bool> ready = i => r.OnlyFilled ? r.Finds[i].Usable && r.Counts[i].GetValueOrDefault() > 0 : r.Finds[i].HasSearch;
            return r.Matrix.Tests.Where(t => ready(t.A) && ready(t.B)).ToList();
        }

        /// <summary>What is still missing, in words for the user; null when it can go ahead.</summary>
        public static string Missing(MatrixRequest r)
        {
            List<MatrixTest> tests = Wanted(r);
            if (tests.Count == 0)
            {
                return r.OnlyFilled ? "No test has items on both sides. Correct the elements that find nothing, or untick 'Only tests where both sides find something'."
                    : "No test has a rule on both sides yet.";
            }
            if (!r.HardMm.HasValue && tests.Any(t => !t.Mm.HasValue && !IsClearance(t) && t.Type != MatrixTestType.Duplicates))
            {
                return "The matrix gives no tolerance for some hard tests. Type the tolerance your BEP asks for.";
            }
            if (!r.ClearanceMm.HasValue && tests.Any(t => !t.Mm.HasValue && IsClearance(t)))
            {
                return "The matrix gives no distance for some clearance tests. Type the clearance your BEP asks for.";
            }
            return null;
        }

        /// <summary>Nothing is found for this element now. An element not counted yet is not called empty.</summary>
        internal static bool IsEmpty(MatrixRequest r, int element) { return !r.Finds[element].Usable || r.Counts[element] == 0; }

        private static bool IsClearance(MatrixTest t) { return t.Type == MatrixTestType.Clearance; }

        /// <summary>What applying this plan does, in words for the confirmation; null when there is nothing to do.</summary>
        public static string Effect(Plan plan)
        {
            var state = (State)plan.State;
            if (state.Tests.Count == 0) { return null; }
            Func<int, string> text = n => n.ToString("N0", CultureInfo.CurrentCulture);
            int replaced = state.Sets.Values.Count(s => s.Existing != null);
            return text(state.Created) + " clash test(s) are created and " + text(state.Updated) + " changed, with " + text(state.Sets.Count) + " search sets."
                + (state.Empty == 0 ? "" : "\n" + text(state.Empty) + " of these tests have an empty side: nothing is found there now.")
                + (replaced == 0 ? "" : "\n" + text(replaced) + " set(s) of these names exist already and are replaced, with any change made to them by hand.")
                + (state.Left == 0 ? "" : "\n" + text(state.Left) + " test(s) of these names exist already and stay as they are.");
        }

        public Plan BuildPlan(IClashTestStore<T> store, Dictionary<string, object> arguments)
        {
            string missing = Missing(_request);
            if (missing != null) { throw new RpcException(ErrorCodes.InvalidParams, missing); }
            var plan = new Plan();
            var state = new State();
            List<MatrixTest> tests = Wanted(_request);
            List<string> folder = SetPaths.Folder(_request.Folder);
            IList<SetNode> tree = _sets.Tree();
            double mm = LengthUnits.RequireMillimetres(store.Units);

            var existing = new Dictionary<string, List<ClashTestEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (ClashTestEntry t in store.Tests())
            {
                List<ClashTestEntry> same;
                if (!existing.TryGetValue(t.Name ?? "", out same)) { existing[t.Name ?? ""] = same = new List<ClashTestEntry>(); }
                same.Add(t);
            }
            int left = 0;
            Dictionary<MatrixTest, string> testNames = TestNames(_request);
            foreach (MatrixTest t in tests)
            {
                string name = testNames[t];
                List<ClashTestEntry> same;
                existing.TryGetValue(name, out same);
                if (same != null && (!_request.UpdateExisting || same.Count > 1)) { left++; continue; }
                double value = t.Mm ?? (IsClearance(t) ? _request.ClearanceMm : t.Type == MatrixTestType.Duplicates ? 0 : _request.HardMm) ?? 0;
                string type = t.Type == MatrixTestType.Clearance ? "clearance" : t.Type == MatrixTestType.HardConservative ? "hard_conservative"
                    : t.Type == MatrixTestType.Duplicates ? "duplicates" : "hard";
                state.Tests.Add(new KeyValuePair<MatrixTest, ClashTestSpec<T>>(t, new ClashTestSpec<T>
                {
                    ExistingId = same == null ? null : same[0].Id, Name = name, Type = ClashTestTypes.ToHost(type), Tolerance = value / mm
                }));
                if (same == null) { state.Created++; } else { state.Updated++; }
                if (IsEmpty(_request, t.A) || IsEmpty(_request, t.B)) { state.Empty++; }
                plan.Items.Add(new PlanItem
                {
                    UniqueId = same == null ? name : same[0].Id, Label = "clash test " + name, Before = same == null ? "does not exist" : "existing test",
                    After = type + ", " + LengthUnits.Text(value) + " mm" + (t.Priority == null ? "" : ", priority " + t.Priority)
                });
            }
            state.Left = left;
            if (left > 0) { plan.Warnings.Add(left + " clash test(s) of these names exist already and stay as they are."); }

            List<string> setNames = SetNames(_request.Matrix);
            foreach (int i in state.Tests.SelectMany(t => new[] { t.Key.A, t.Key.B }).Distinct().OrderBy(i => i))
            {
                SetTarget target = SetTarget.Locate(tree, folder, setNames[i]);
                target.Preview(plan, "search set: " + _request.Finds[i].Text, true);
                state.Sets[i] = target;
            }
            plan.Warnings.Add(ClashWriteOp<T>.UndoNotVerified);
            plan.State = state;
            return plan;
        }

        /// <summary>
        /// The set name of every element. Numbered over the whole matrix, not only the elements used now, so that an
        /// element keeps its set from one run to the next.
        /// </summary>
        private static List<string> SetNames(ClashMatrix matrix)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return matrix.Elements.Select(e => Unique(taken, SetName(e.Label), 180)).ToList();
        }

        /// <summary>The name, or "name (2)", "name (3)" when it is taken.</summary>
        private static string Unique(HashSet<string> taken, string name, int max)
        {
            string unique = name;
            for (int n = 2; !taken.Add(unique); n++)
            {
                string number = " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                unique = (name.Length + number.Length <= max ? name : name.Substring(0, max - number.Length).Trim()) + number;
            }
            return unique;
        }

        /// <summary>Two elements can have the same label: their tests are numbered, over the whole matrix.</summary>
        internal static Dictionary<MatrixTest, string> TestNames(MatrixRequest r)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return r.Matrix.Tests.ToDictionary(t => t, t => Unique(taken, TestName(r, t), SetPaths.MaxName));
        }

        private static string TestName(MatrixRequest r, MatrixTest t)
        {
            string name = r.PriorityInName && t.Priority != null
                ? t.Priority + "_" + r.Matrix.Elements[t.A].Label + "_VS_" + r.Matrix.Elements[t.B].Label : t.Name;
            return name.Length <= SetPaths.MaxName ? name : name.Substring(0, SetPaths.MaxName).Trim();
        }

        /// <summary>'/' would make a folder.</summary>
        private static string SetName(string label)
        {
            string s = new string(label.Select(c => c == '/' || char.IsControl(c) ? '-' : c).ToArray()).Trim();
            return s.Length <= 180 ? s : s.Substring(0, 180).Trim();
        }

        public Dictionary<string, object> Apply(IClashTestStore<T> store, Plan plan)
        {
            var state = (State)plan.State;
            foreach (var kv in state.Sets) { _sets.SaveSearchSet(kv.Value.Folder, kv.Value.Name, _request.Finds[kv.Key].Search()); }
            // Positions can shift while sets are inserted, so all are looked up after the last one.
            IList<SetNode> tree = _sets.Tree();
            var nodes = new Dictionary<int, SetNode>();
            foreach (var kv in state.Sets)
            {
                SetNode node = SetPaths.Child(tree, kv.Value.Folder, kv.Value.Name);
                if (node == null) { throw new InvalidOperationException("The set '" + kv.Value.Path + "' was not found after saving it."); }
                nodes[kv.Key] = node;
            }
            foreach (var test in state.Tests)
            {
                test.Value.A.Set = nodes[test.Key.A];
                test.Value.B.Set = nodes[test.Key.B];
                store.SaveTest(test.Value);
            }
            var result = new Dictionary<string, object> { { "sets", state.Sets.Count }, { "testsCreated", state.Created }, { "testsChanged", state.Updated } };
            // Last, because Undo does not reach this file.
            string problem = SavePriorities(state);
            if (problem != null) { result["prioritiesProblem"] = problem; }
            return result;
        }

        private string SavePriorities(State state)
        {
            if (_rules == null || state.Tests.All(t => t.Key.Priority == null)) { return null; }
            ClashRulesFile file = _rules.Load();
            if (file.Problem != null) { return file.Problem; }
            try
            {
                ClashRuleSet rules = file.Rules.Copy();
                foreach (var test in state.Tests.Where(t => t.Key.Priority != null)) { Set(rules, test.Value.Name, test.Key.Priority); }
                // Read it as the next load will: a file over its limits would switch off all rules of the project.
                ClashRuleSet.Read(Json.Parse(Json.Serialize(rules.ToDictionary())));
                _rules.Save(file, rules);
                return null;
            }
            catch (ClashRulesException ex) { return ex.Message; }
        }

        private void Set(ClashRuleSet rules, string test, string priority)
        {
            if (rules.Priority(priority) == null)
            {
                // All of the matrix, in its order: the first one is the most important.
                foreach (var p in _request.Matrix.Priorities)
                {
                    if (rules.Priority(p.Key) == null) { rules.Priorities.Add(new ClashPriority { Name = p.Key, Color = p.Value }); }
                }
                if (rules.Priority(priority) == null) { rules.Priorities.Add(new ClashPriority { Name = priority }); }
            }
            ClashTestOverride entry = rules.Override(test);
            if (entry == null) { rules.Tests.Add(entry = new ClashTestOverride { Test = test }); }
            entry.Priority = rules.Priority(priority).Name;
        }
    }

    /// <summary>What the window remembers for a Navisworks file: the matrix, and how each element is found.</summary>
    public sealed class MatrixMemory
    {
        public const string FileName = "bimradar-clash-matrix.json";
        private const long MaxBytes = 4 * 1024 * 1024;

        public string File;
        public string Sheet;
        public bool IsGrid;
        public string Folder = "Clash matrix";
        public double? HardMm;
        public double? ClearanceMm;
        public bool PriorityInName;
        public bool OnlyFilled;
        /// <summary>The code parameter the user chose for the whole matrix, or null.</summary>
        public string Parameter;
        /// <summary>By element label; see <see cref="Key"/>.</summary>
        public readonly Dictionary<string, MatrixFind> Finds = new Dictionary<string, MatrixFind>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// What an element's choice is kept under: its label, and with its discipline (then a number) when the matrix has
        /// the label more than once, so that "Walls" of two disciplines stay apart.
        /// </summary>
        public static string Key(ClashMatrix matrix, int element)
        {
            MatrixElement e = matrix.Elements[element];
            Func<MatrixElement, bool> sameLabel = x => string.Equals(x.Label, e.Label, StringComparison.OrdinalIgnoreCase);
            if (matrix.Elements.Count(sameLabel) < 2) { return e.Label; }
            int before = matrix.Elements.Take(element).Count(x => sameLabel(x) && string.Equals(x.Discipline, e.Discipline, StringComparison.OrdinalIgnoreCase));
            return e.Discipline + "|" + e.Label + (before == 0 ? "" : "#" + (before + 1).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Never throws: without a readable file it starts empty.</summary>
        public static MatrixMemory Load(ClashRulesPlaces places)
        {
            var m = new MatrixMemory();
            try
            {
                ProjectFile at = ProjectFile.Find(places, FileName);
                var d = at.Exists ? Json.Parse(ProjectFile.Read(at.Path, MaxBytes) ?? "null") as Dictionary<string, object> : null;
                if (d == null) { return m; }
                Func<string, object> get = key => { object v; return d.TryGetValue(key, out v) ? v : null; };
                Func<string, double?> number = key => { object v = get(key); return v is long || v is double ? (double?)Convert.ToDouble(v, CultureInfo.InvariantCulture) : null; };
                m.File = get("file") as string;
                m.Sheet = get("sheet") as string;
                m.IsGrid = true.Equals(get("grid"));
                m.Folder = get("folder") as string ?? m.Folder;
                m.HardMm = number("hard_mm");
                m.ClearanceMm = number("clearance_mm");
                m.PriorityInName = true.Equals(get("priority_in_name"));
                m.OnlyFilled = true.Equals(get("only_filled"));
                m.Parameter = get("parameter") as string;
                var finds = get("elements") as Dictionary<string, object>;
                if (finds != null) { foreach (var kv in finds) { m.Finds[kv.Key] = MatrixFind.Read(kv.Value); } }
            }
            catch (Exception) { return new MatrixMemory(); }
            return m;
        }

        /// <summary>Null when saved, else why not.</summary>
        public string Save(ClashRulesPlaces places)
        {
            try
            {
                ProjectFile at = ProjectFile.Find(places, FileName);
                if (at.Path == null) { return "there is no place for it yet: save the Navisworks file first"; }
                var finds = new Dictionary<string, object>();
                foreach (var kv in Finds) { finds[kv.Key] = kv.Value.ToDictionary(); }
                string text = Json.Serialize(new Dictionary<string, object>
                {
                    { "version", 1 }, { "file", File }, { "sheet", Sheet }, { "grid", IsGrid }, { "folder", Folder }, { "hard_mm", HardMm }, { "clearance_mm", ClearanceMm },
                    { "priority_in_name", PriorityInName }, { "only_filled", OnlyFilled }, { "parameter", Parameter }, { "elements", finds }
                });
                string before = at.Exists ? System.IO.File.ReadAllText(at.Path, System.Text.Encoding.UTF8) : null;
                return ProjectFile.Write(at.Path, text, at.Exists, before) ? null : "someone else changed it meanwhile";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
