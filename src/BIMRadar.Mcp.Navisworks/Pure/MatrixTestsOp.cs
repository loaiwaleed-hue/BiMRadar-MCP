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
        /// <summary>The tests BIMRadar made before.</summary>
        public IList<MatrixMade> Made;
        /// <summary>Only the numbers of new, changed and removed tests are wanted: no clash results are read.</summary>
        public bool CountOnly;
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

        public MatrixTestsOp(MatrixRequest request, ISetStore<T> sets, ClashRulesStore rules)
        {
            _request = request;
            _sets = sets;
            _rules = rules;
        }

        /// <summary>The tests BIMRadar made, as to be remembered: set by BuildPlan, and again by Apply.</summary>
        public List<MatrixMade> Made { get; private set; }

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
        /// <param name="c">What is there; null: every wanted test counts as new.</param>
        public static string Missing(MatrixRequest r, MatrixChanges c = null)
        {
            List<MatrixTest> tests = Wanted(r);
            if (tests.Count == 0)
            {
                return r.OnlyFilled ? "No test has items on both sides. Correct the elements that find nothing, or untick 'Only tests where both sides find something'."
                    : "No test has a rule on both sides yet.";
            }
            // Only a value that would be written is asked for: tests that exist already keep theirs.
            if (c != null)
            {
                tests = c.Tests.Where(x => x.New || c.Update && x.TypeDiffers && x.Host.Settings != null && x.Mm == null && !SameKind(x)).Select(x => x.Matrix).ToList();
            }
            List<MatrixTest> open = tests.Where(t => !t.Mm.HasValue && t.Type != MatrixTestType.Duplicates).ToList();
            if (!r.HardMm.HasValue && open.Any(t => !IsClearance(t)))
            {
                return "The matrix gives no tolerance for some hard tests. Type the tolerance your BEP asks for.";
            }
            if (!r.ClearanceMm.HasValue && open.Any(IsClearance))
            {
                return "Some clearance tests have no distance in the matrix. Type one normal clearance; you can change single tests later in Clash Detective and they are kept.";
            }
            return null;
        }

        /// <summary>Hard and hard (conservative) share one tolerance.</summary>
        private static bool SameKind(MatrixTestChange x)
        {
            return x.Type.StartsWith("Hard", StringComparison.OrdinalIgnoreCase) && x.Host.Settings.Type.StartsWith("Hard", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary><see cref="Missing(MatrixRequest, MatrixChanges)"/> against the tests that are there.</summary>
        public string MissingIn(IClashTestStore<T> store)
        {
            return Missing(_request) == null ? null : Missing(_request, Compare(store));
        }

        /// <summary>"n tests have no distance in the matrix: new ones get x mm; existing ones keep theirs".</summary>
        private string NoDistanceNote(MatrixChanges c)
        {
            List<MatrixTestChange> tests = c.Tests.Where(x => (x.New || c.Update) && !x.Matrix.Mm.HasValue && x.Matrix.Type != MatrixTestType.Duplicates).ToList();
            if (tests.Count == 0) { return null; }
            var parts = new List<string>();
            List<MatrixTestChange> made = tests.Where(x => x.New).ToList();
            if (made.Count > 0)
            {
                bool hard = made.Any(x => !IsClearance(x.Matrix)), clearance = made.Any(x => IsClearance(x.Matrix));
                double? h = _request.HardMm, cl = _request.ClearanceMm;
                string value = hard && clearance && h != cl ? LengthUnits.Text(h.GetValueOrDefault()) + " mm (clearance " + LengthUnits.Text(cl.GetValueOrDefault()) + " mm)"
                    : LengthUnits.Text((clearance ? cl : h).GetValueOrDefault()) + " mm";
                parts.Add("new ones get " + value);
            }
            if (tests.Any(x => !x.New && x.Mm == null)) { parts.Add("existing ones keep theirs"); }
            if (parts.Count == 0) { return null; }
            return Number(tests.Count) + (tests.Count == 1 ? " test has" : " tests have") + " no distance in the matrix: " + string.Join("; ", parts.ToArray()) + ".";
        }

        /// <summary>Nothing is found for this element now. An element not counted yet is not called empty.</summary>
        internal static bool IsEmpty(MatrixRequest r, int element) { return !r.Finds[element].Usable || r.Counts[element] == 0; }

        private static bool IsClearance(MatrixTest t) { return t.Type == MatrixTestType.Clearance; }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        public static MatrixChanges Changes(Plan plan) { return (MatrixChanges)plan.State; }

        /// <summary>For the audit log.</summary>
        public static Dictionary<string, object> Counts(Plan plan)
        {
            MatrixChanges c = Changes(plan);
            return new Dictionary<string, object>
            {
                { "new", (long)c.NewCount }, { "changed", (long)c.ChangedCount }, { "renamed", (long)c.RenamedCount }, { "unchanged", (long)c.UnchangedCount },
                { "noLongerInMatrix", (long)c.Removed.Count }, { "changedWithReviewWork", (long)c.Reviews.Count(r => r.Work) },
                { "setsReplaced", (long)c.Sets.Values.Count(s => s.Action == MatrixSetAction.Replace) }
            };
        }

        /// <summary>The numbers before anything changes; reads no clash results and asks for no tolerance.</summary>
        public MatrixChanges Compare(IClashTestStore<T> store)
        {
            bool only = _request.CountOnly;
            _request.CountOnly = true;
            try { return Compare(store, _rules == null ? null : _rules.Load()); }
            finally { _request.CountOnly = only; }
        }

        private MatrixChanges Compare(IClashTestStore<T> store, ClashRulesFile file)
        {
            return MatrixChanges.Of(_request, store, _sets, file == null || file.Problem != null ? null : file.Rules,
                SetNames(_request.Matrix), TestNames(_request), Wanted(_request));
        }

        /// <summary>
        /// The tests that may be deleted on request: no longer in the matrix, and recorded under their host id as made by
        /// BIMRadar. A test made by hand has an id of its own and is never here. Reads no clash results.
        /// </summary>
        public List<MatrixOldTest> Old(MatrixChanges changes)
        {
            ClashMatrix m = _request.Matrix;
            // Both forms: ticking the other one must not turn a test of the matrix into an old one.
            var forms = new List<Dictionary<MatrixTest, string>>();
            bool prefix = _request.PriorityInName;
            try
            {
                foreach (bool form in new[] { false, true }) { _request.PriorityInName = form; forms.Add(TestNames(_request)); }
            }
            finally { _request.PriorityInName = prefix; }
            var old = new List<MatrixOldTest>();
            foreach (ClashTestState s in changes.Removed)
            {
                // A position ("test:3") is no id: it can point at another test later.
                if (s.Test.Id.StartsWith("test:", StringComparison.Ordinal)) { continue; }
                MatrixMade record = (_request.Made ?? new MatrixMade[0]).FirstOrDefault(x => string.Equals(x.Id, s.Test.Id, StringComparison.OrdinalIgnoreCase));
                if (record == null) { continue; }
                // Several tests between two elements are not matched one by one; one of the matrix's name is still in it.
                int a = MatrixChanges.Element(m, record.A), b = MatrixChanges.Element(m, record.B);
                if (m.Tests.Any(t => (t.A == a && t.B == b || t.A == b && t.B == a) && forms.Any(f => string.Equals(f[t], s.Test.Name, StringComparison.OrdinalIgnoreCase)))) { continue; }
                old.Add(new MatrixOldTest { Id = s.Test.Id, Name = s.Test.Name, State = s, Record = record });
            }
            return old;
        }

        /// <summary>The number of clashes and the review work of each, as they are now.</summary>
        public static void ReadReviews(IClashTestStore<T> store, IList<MatrixOldTest> tests)
        {
            int budget = MatrixChanges.MaxNotesRead;
            foreach (MatrixOldTest t in tests) { t.Review = MatrixChanges.Read(store, t.State.Test, ref budget); }
        }

        /// <summary>What is left as it is, and why; empty when nothing.</summary>
        public static string Notes(MatrixChanges c)
        {
            var lines = new List<string>();
            int existing = c.Matched.Count(x => x.Differs);
            if (!c.Update && existing > 0) { lines.Add(Number(existing) + " test(s) that differ from the matrix exist already and stay as they are."); }
            if (c.Removed.Count > 0) { lines.Add(Number(c.Removed.Count) + " test(s) BIMRadar made are no longer in the matrix; they are not touched."); }
            if (c.Taken.Count > 0)
            {
                lines.Add(Number(c.Taken.Count) + " test(s) are not created: a test of the same name that is not changed here (made by hand, no longer in the matrix, or not recognised) is there already, e.g. '" + c.Taken[0] + "'.");
            }
            if (c.Ambiguous > 0) { lines.Add(Number(c.Ambiguous) + " pair(s) of elements have several tests: a rename is not guessed, so these count as new and no longer in the matrix."); }
            int names = c.Matched.Count(x => c.Update && x.NameTaken);
            if (names > 0) { lines.Add(Number(names) + " test(s) keep their old name: the new one is in use."); }
            List<string> kept = c.Sets.Values.Where(s => s.Action == MatrixSetAction.Held).Select(s => s.Target.Name).ToList();
            if (kept.Count > 0)
            {
                lines.Add(Number(kept.Count) + " search set(s) keep their old search, because a test that is not changed uses them (" + string.Join(", ", kept.Take(5).ToArray()) + (kept.Count > 5 ? ", \u2026" : "") + ").");
            }
            if (c.LinksUnknown) { lines.Add("What some other tests are linked to cannot be read; a replaced set may be used by them."); }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>The review work on the tests that change; empty when they have none.</summary>
        private static string ReviewNote(MatrixChanges c)
        {
            List<MatrixReview> r = c.Reviews.Where(x => x.Work).ToList();
            if (r.Count == 0) { return ""; }
            return "Review work on " + Number(r.Count) + " of the tests that change. Clashes with a status other than New: " + Number(r.Sum(x => x.NotNew)) + ", "
                + "with comments or an assignment: " + Number(r.Sum(x => x.Noted)) + ", in groups: " + Number(r.Sum(x => x.Grouped)) + "."
                + (r.Any(x => x.Unsure) ? " Not all of it could be read, so the real numbers can be higher." : "")
                + "\nStatus, comments and assignments are kept.";
        }

        /// <summary>What applying this plan does, in words for the confirmation; null when there is nothing to do.</summary>
        public static string Effect(Plan plan)
        {
            MatrixChanges c = Changes(plan);
            if (plan.ChangeCount == 0) { return null; }
            int changed = c.Update ? c.Matched.Count(x => x.Writes) : 0;
            int sets = c.Sets.Values.Count(s => s.Action == MatrixSetAction.Create || s.Action == MatrixSetAction.Replace);
            int replaced = c.Sets.Values.Count(s => s.Action == MatrixSetAction.Replace);
            int empty = plan.Items.Count(i => i.State as string == "empty");
            string notes = Notes(c), review = ReviewNote(c);
            return c.Summary + "\n\n" + Number(c.NewCount) + " clash test(s) are created and " + Number(changed) + " changed; " + Number(sets) + " search set(s) are written."
                + (empty == 0 ? "" : "\n" + Number(empty) + " of these tests have an empty side: nothing is found there now.")
                + (replaced == 0 ? "" : "\n" + Number(replaced) + " set(s) of these names exist already and are replaced, with any change made to them by hand.")
                + (c.NoDistance == null ? "" : "\n" + c.NoDistance)
                + (review.Length == 0 ? "" : "\n" + review)
                + (notes.Length == 0 ? "" : "\n" + notes);
        }

        public Plan BuildPlan(IClashTestStore<T> store, Dictionary<string, object> arguments)
        {
            // Without a single wanted test there is nothing to compare.
            string missing = Wanted(_request).Count == 0 ? Missing(_request) : null;
            if (missing != null) { throw new RpcException(ErrorCodes.InvalidParams, missing); }
            var plan = new Plan();
            ClashRulesFile file = _rules == null ? null : _rules.Load();
            MatrixChanges c = Compare(store, file);
            missing = Missing(_request, c);
            if (missing != null) { throw new RpcException(ErrorCodes.InvalidParams, missing); }
            c.NoDistance = NoDistanceNote(c);
            double mm = LengthUnits.RequireMillimetres(store.Units);
            foreach (MatrixTestChange x in c.Tests.Where(x => x.New || c.Update))
            {
                if (x.Writes)
                {
                    plan.Items.Add(new PlanItem
                    {
                        UniqueId = x.New ? x.Name : x.Host.Test.Id, Label = "clash test " + x.Name,
                        Before = x.New ? "does not exist" : x.HostName + (x.Host.Settings == null ? "" : ", " + x.Host.Settings.Type + ", " + LengthUnits.Text(x.Host.Settings.Tolerance * mm) + " mm"),
                        After = x.Type + (x.Mm.HasValue ? ", " + LengthUnits.Text(x.Mm.Value) + " mm" : "") + (x.Matrix.Priority == null ? "" : ", priority " + x.Matrix.Priority),
                        State = IsEmpty(_request, x.Matrix.A) || IsEmpty(_request, x.Matrix.B) ? "empty" : null
                    });
                }
                if (!x.New && x.PriorityDiffers)
                {
                    plan.Items.Add(new PlanItem { UniqueId = x.Host.Test.Id + " priority", Label = "priority of " + x.FinalName(c.Update), Before = "other", After = x.Matrix.Priority ?? "none" });
                }
            }
            foreach (var s in c.Sets)
            {
                if (s.Value.Action == MatrixSetAction.Create || s.Value.Action == MatrixSetAction.Replace)
                {
                    s.Value.Target.Preview(plan, "search set: " + _request.Finds[s.Key].Text, true);
                }
            }
            string notes = Notes(c);
            if (notes.Length > 0) { plan.Warnings.Add(notes); }
            plan.Warnings.Add(ClashWriteOp<T>.UndoNotVerified);
            plan.State = c;
            Made = Records(c, null);
            return plan;
        }

        /// <summary>What to remember. <paramref name="after"/> is what is there after writing, or null before.</summary>
        private List<MatrixMade> Records(MatrixChanges c, IList<ClashTestEntry> after)
        {
            var records = new List<MatrixMade>(_request.Made ?? new MatrixMade[0]);
            foreach (MatrixTestChange x in c.Tests)
            {
                if (x.New && after == null) { continue; }
                bool written = after != null && (x.New || c.Update && x.Writes);
                string name = after != null ? x.FinalName(c.Update) : x.Host.Test.Name;
                ClashTestEntry now = after == null ? x.Host.Test : Find(after, x.New ? null : x.Host.Test.Id, name);
                if (now == null) { continue; }
                MatrixMade old = x.Record;
                if (old != null) { records.Remove(old); }
                // A test that was not changed to other elements stays recorded with its own.
                bool keys = old != null && x.SidesDiffer && !written;
                records.Add(new MatrixMade
                {
                    Id = now.Id, Name = now.Name,
                    A = keys ? old.A : MatrixMemory.Key(_request.Matrix, x.Matrix.A),
                    B = keys ? old.B : MatrixMemory.Key(_request.Matrix, x.Matrix.B),
                    Priority = c.Update && (after != null || !x.Differs) || x.New ? x.Matrix.Priority : old == null ? null : old.Priority
                });
            }
            // Those of other files that share the memory stay; the oldest go when the list gets too long.
            if (records.Count > ClashRuleSet.MaxTests) { records.RemoveRange(0, records.Count - ClashRuleSet.MaxTests); }
            return records;
        }

        private static ClashTestEntry Find(IList<ClashTestEntry> tests, string id, string name)
        {
            return tests.FirstOrDefault(t => id != null && string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? tests.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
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
            var c = (MatrixChanges)plan.State;
            double mm = LengthUnits.RequireMillimetres(store.Units);
            int saved = 0;
            foreach (var s in c.Sets)
            {
                if (s.Value.Action != MatrixSetAction.Create && s.Value.Action != MatrixSetAction.Replace) { continue; }
                _sets.SaveSearchSet(s.Value.Target.Folder, s.Value.Target.Name, _request.Finds[s.Key].Search());
                saved++;
            }
            // A replaced set can leave a test without its link: such a test gets its sides again.
            var reader = store as IClashTestStates;
            if (reader != null && c.Update && c.Sets.Values.Any(s => s.Action == MatrixSetAction.Replace))
            {
                IList<ClashTestState> now = reader.States();
                foreach (MatrixTestChange x in c.Matched.Where(x => x.SearchDiffers && x.Host.SidesKnown))
                {
                    ClashTestState after = now.FirstOrDefault(n => n.Test.Id == x.Host.Test.Id);
                    if (after != null && after.SidesKnown && x.Host.A.Concat(x.Host.B).Any(p => !after.Uses(p))) { x.SidesDiffer = true; }
                }
            }
            // Positions can shift while sets are inserted, so all are looked up after the last one.
            IList<SetNode> tree = _sets.Tree();
            Func<int, SetNode> node = i =>
            {
                MatrixSetChange s = c.Sets[i];
                SetNode found = SetPaths.Child(tree, s.Target.Folder, s.Target.Name);
                if (found == null) { throw new InvalidOperationException("The set '" + s.Target.Path + "' was not found after saving it."); }
                return found;
            };
            int created = 0, changed = 0;
            foreach (MatrixTestChange x in c.Tests.Where(x => x.Writes && (x.New || c.Update)))
            {
                var spec = new ClashTestSpec<T> { ExistingId = x.New ? null : x.Host.Test.Id, Name = x.FinalName(c.Update) };
                if (x.New || x.TypeDiffers) { spec.Type = x.Type; }
                if (x.New || x.ToleranceDiffers) { spec.Tolerance = (x.Mm ?? 0) / mm; }
                if (x.New || x.SidesDiffer)
                {
                    spec.A.Set = node(x.Matrix.A);
                    spec.B.Set = node(x.Matrix.B);
                }
                store.SaveTest(spec);
                if (x.New) { created++; } else { changed++; }
            }
            IList<ClashTestEntry> there = store.Tests();
            foreach (MatrixTestChange x in c.Matched.Where(x => c.Update && x.Writes && x.NameDiffers && !x.NameTaken))
            {
                ClashTestEntry renamed = Find(there, x.Host.Test.Id, x.Name);
                if (renamed == null || renamed.Name != x.Name) { throw new InvalidOperationException("Navisworks did not rename the test '" + x.HostName + "'."); }
            }
            Made = Records(c, there);
            var result = new Dictionary<string, object> { { "sets", saved }, { "testsCreated", created }, { "testsChanged", changed } };
            // Last, because Undo does not reach this file.
            string problem = SavePriorities(c, there);
            if (problem != null) { result["prioritiesProblem"] = problem; }
            return result;
        }

        private string SavePriorities(MatrixChanges c, IList<ClashTestEntry> there)
        {
            if (_rules == null) { return null; }
            List<MatrixTestChange> tests = c.Tests.Where(x => x.New || c.Update).ToList();
            ClashRulesFile file = _rules.Load();
            if (file.Problem != null) { return tests.Any(x => x.Matrix.Priority != null || x.PriorityDiffers) ? file.Problem : null; }
            try
            {
                ClashRuleSet rules = file.Rules.Copy();
                string before = Json.Serialize(rules.ToDictionary());
                // All old entries of renamed tests come out before any goes back in: two tests can swap names.
                var moved = new List<ClashTestOverride>();
                foreach (MatrixTestChange x in tests.Where(x => !x.New && x.FinalName(c.Update) != x.HostName))
                {
                    ClashTestOverride entry = rules.Override(x.HostName);
                    if (entry == null) { continue; }
                    rules.Tests.Remove(entry);
                    entry.Test = x.FinalName(c.Update);
                    moved.Add(entry);
                }
                foreach (ClashTestOverride entry in moved)
                {
                    rules.Tests.RemoveAll(o => SetPaths.Same(o.Test, entry.Test));
                    rules.Tests.Add(entry);
                }
                foreach (MatrixTestChange x in tests)
                {
                    string name = x.FinalName(c.Update);
                    if (x.Matrix.Priority != null) { Set(rules, name, x.Matrix.Priority); continue; }
                    ClashTestOverride entry = rules.Override(name);
                    if (entry == null || x.Record == null || x.Record.Priority == null) { continue; }
                    entry.Priority = null;
                    if (entry.Responsible == null) { rules.Tests.Remove(entry); }
                }
                if (_request.Matrix.Priorities.Count > 0) { DropOldPriorities(rules, there); }
                string after = Json.Serialize(rules.ToDictionary());
                if (after == before) { return null; }
                // Read it as the next load will: a file over its limits would switch off all rules of the project.
                ClashRuleSet.Read(Json.Parse(after));
                _rules.Save(file, rules);
                return null;
            }
            catch (ClashRulesException ex) { return ex.Message; }
        }

        /// <summary>
        /// The matrix decides the priorities: those of an earlier project go, unless a rule or a test of this document
        /// still uses them.
        /// </summary>
        private void DropOldPriorities(ClashRuleSet rules, IList<ClashTestEntry> there)
        {
            var keep = new HashSet<string>(_request.Matrix.Priorities.Select(p => p.Key), StringComparer.OrdinalIgnoreCase);
            keep.UnionWith(rules.UsedPriorities(there.Select(t => t.Name)));
            foreach (ClashTestOverride o in rules.Tests) { if (o.Priority != null && !keep.Contains(o.Priority)) { o.Priority = null; } }
            rules.Tests.RemoveAll(o => o.Priority == null && o.Responsible == null);
            rules.Priorities.RemoveAll(p => !keep.Contains(p.Name));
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
        /// <summary>Change tests that exist already.</summary>
        public bool UpdateExisting = true;
        /// <summary>The tests BIMRadar made from the matrix.</summary>
        public List<MatrixMade> Made = new List<MatrixMade>();
        /// <summary>The disciplines of the matrix, offered when a clash is assigned.</summary>
        public List<string> Disciplines = new List<string>();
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
                m.UpdateExisting = !false.Equals(get("update_tests"));
                foreach (object o in get("disciplines") as List<object> ?? new List<object>())
                {
                    if (o is string) { m.Disciplines.Add((string)o); }
                }
                foreach (object o in get("tests") as List<object> ?? new List<object>())
                {
                    var t = o as Dictionary<string, object>;
                    if (t == null) { continue; }
                    Func<string, string> text = key => { object v; return t.TryGetValue(key, out v) ? v as string : null; };
                    var made = new MatrixMade { Id = text("id"), Name = text("name"), A = text("a"), B = text("b"), Priority = text("priority") };
                    if (made.Name != null && made.A != null && made.B != null) { m.Made.Add(made); }
                }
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
                    { "priority_in_name", PriorityInName }, { "only_filled", OnlyFilled }, { "parameter", Parameter }, { "elements", finds },
                    { "update_tests", UpdateExisting }, { "disciplines", Disciplines.Cast<object>().ToList() },
                    { "tests", Made.Select(t => (object)new Dictionary<string, object> { { "id", t.Id }, { "name", t.Name }, { "a", t.A }, { "b", t.B }, { "priority", t.Priority } }).ToList() }
                });
                string before = at.Exists ? System.IO.File.ReadAllText(at.Path, System.Text.Encoding.UTF8) : null;
                return ProjectFile.Write(at.Path, text, at.Exists, before) ? null : "someone else changed it meanwhile";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    /// <summary>A test BIMRadar made that the matrix no longer has, as listed for deleting.</summary>
    public sealed class MatrixOldTest
    {
        public string Id;
        public string Name;
        /// <summary>Null until <see cref="MatrixTestsOp{T}.ReadReviews"/>.</summary>
        public MatrixReview Review;
        internal ClashTestState State;
        internal MatrixMade Record;
    }

    /// <summary>
    /// Deletes the ticked old tests. Everything is looked at again first; one test that is not as listed stops the whole
    /// call. The search sets stay.
    /// </summary>
    public sealed class DeleteOldTestsOp<T> : IWriteOp<IClashTestStore<T>>, IAsksBeforeLoss where T : class
    {
        private readonly MatrixRequest _request;
        private readonly IList<MatrixOldTest> _picked;
        private readonly ISetStore<T> _sets;
        private readonly ClashRulesStore _rules;

        /// <param name="request">With the records as they are now, not as they were when the list was made.</param>
        /// <param name="picked">The id and name of each test as listed.</param>
        public DeleteOldTestsOp(MatrixRequest request, IList<MatrixOldTest> picked, ISetStore<T> sets, ClashRulesStore rules)
        {
            _request = request;
            _picked = picked;
            _sets = sets;
            _rules = rules;
        }

        /// <summary>The records without the deleted tests; set by Apply.</summary>
        public List<MatrixMade> Made { get; private set; }

        public string Name { get { return "delete_matrix_tests"; } }
        public string ActionTitle { get { return "Delete old clash tests"; } }
        public PermissionLevel Level { get { return PermissionLevel.Delete; } }
        /// <summary>Whether Undo brings a test back is not verified.</summary>
        public bool Irreversible { get { return true; } }

        public Plan BuildPlan(IClashTestStore<T> store, Dictionary<string, object> arguments)
        {
            if (_picked.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "No test is ticked."); }
            if (!(store is IClashTestRemover)) { throw new RpcException(ErrorCodes.ToolFailed, "Clash tests cannot be deleted here."); }
            var compare = new MatrixTestsOp<T>(_request, _sets, _rules);
            List<MatrixOldTest> now = compare.Old(compare.Compare(store));
            var found = new List<MatrixOldTest>();
            var refused = new List<string>();
            foreach (MatrixOldTest picked in _picked)
            {
                MatrixOldTest t = now.FirstOrDefault(x => string.Equals(x.Id, picked.Id, StringComparison.OrdinalIgnoreCase) && x.Name == picked.Name);
                if (t == null) { refused.Add("'" + picked.Name + "'"); }
                else if (!found.Contains(t)) { found.Add(t); }
            }
            if (refused.Count > 0)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "Nothing was deleted. Changed since the list was made (gone, renamed, back in the matrix, or not recorded as made by BIMRadar): "
                    + string.Join(", ", refused.ToArray()) + ". Open the list again.");
            }
            MatrixTestsOp<T>.ReadReviews(store, found);
            var plan = new Plan { State = found };
            foreach (MatrixOldTest t in found)
            {
                plan.Items.Add(new PlanItem { UniqueId = t.Id, Label = "clash test " + t.Name, Before = t.Review.Results + " clash(es)", After = "deleted" });
            }
            plan.Warnings.Add(ClashWriteOp<T>.UndoNotVerified);
            return plan;
        }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        public string LossQuestion(Plan plan)
        {
            var tests = (List<MatrixOldTest>)plan.State;
            List<MatrixReview> r = tests.Select(t => t.Review).ToList();
            return "Delete " + Number(tests.Count) + " clash test(s) with " + Number(r.Sum(x => x.Results)) + " clash(es)?\n\n"
                + "Review work that is lost with them: " + Number(r.Sum(x => x.NotNew)) + " clash(es) with a status other than New, "
                + Number(r.Sum(x => x.Noted)) + " with comments or an assignment, " + Number(r.Sum(x => x.Grouped)) + " in groups."
                + (r.Any(x => x.Unsure) ? " Not all of it could be read, so the real numbers can be higher." : "")
                + "\n\nIt has not been verified that Undo brings them back.";
        }

        public Dictionary<string, object> Apply(IClashTestStore<T> store, Plan plan)
        {
            var tests = (List<MatrixOldTest>)plan.State;
            var remover = (IClashTestRemover)store;
            var deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MatrixOldTest t in tests)
            {
                remover.DeleteTest(t.Id);
                if (store.Tests().Any(x => string.Equals(x.Id, t.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException("Navisworks did not delete the test '" + t.Name + "'.");
                }
                deleted.Add(t.Id);
            }
            Made = (_request.Made ?? new MatrixMade[0]).Where(m => m.Id == null || !deleted.Contains(m.Id)).ToList();
            var result = new Dictionary<string, object> { { "testsDeleted", tests.Count }, { "clashesDeleted", tests.Sum(t => t.Review.Results) } };
            int? unused = Unused(store, tests);
            if (unused.HasValue) { result["setsUnused"] = unused.Value; }
            // Last, because Undo does not reach this file.
            string problem = RemovePriorities(store, tests);
            if (problem != null) { result["prioritiesProblem"] = problem; }
            return result;
        }

        /// <summary>Sets of the deleted tests that no test uses now; null when the links cannot all be read.</summary>
        private static int? Unused(IClashTestStore<T> store, List<MatrixOldTest> deleted)
        {
            var reader = store as IClashTestStates;
            if (reader == null || deleted.Any(t => !t.State.SidesKnown)) { return null; }
            IList<ClashTestState> left = reader.States();
            if (left.Any(s => !s.SidesKnown)) { return null; }
            return deleted.SelectMany(t => t.State.A.Concat(t.State.B)).Distinct(StringComparer.OrdinalIgnoreCase).Count(path => !left.Any(s => s.Uses(path)));
        }

        /// <summary>Only the priority BIMRadar gave: one that was typed or changed since stays.</summary>
        private string RemovePriorities(IClashTestStore<T> store, List<MatrixOldTest> deleted)
        {
            List<MatrixOldTest> given = deleted.Where(t => t.Record.Priority != null).ToList();
            if (_rules == null || given.Count == 0) { return null; }
            ClashRulesFile file = _rules.Load();
            if (file.Problem != null) { return file.Problem; }
            try
            {
                ClashRuleSet rules = file.Rules.Copy();
                IList<ClashTestEntry> left = store.Tests();
                bool changed = false;
                foreach (MatrixOldTest t in given)
                {
                    ClashTestOverride entry = rules.Override(t.Name);
                    // Another test of the same name keeps the entry: it is its priority too.
                    if (entry == null || !string.Equals(entry.Priority, t.Record.Priority, StringComparison.OrdinalIgnoreCase)
                        || left.Any(x => string.Equals(x.Name, t.Name, StringComparison.OrdinalIgnoreCase))) { continue; }
                    entry.Priority = null;
                    if (entry.Responsible == null) { rules.Tests.Remove(entry); }
                    changed = true;
                }
                if (changed) { _rules.Save(file, rules); }
                return null;
            }
            catch (ClashRulesException ex) { return ex.Message; }
        }

        /// <summary>What happened, in words for the user.</summary>
        public static string Done(Dictionary<string, object> made)
        {
            object unused, problem;
            return made["testsDeleted"] + " clash test(s) deleted, with " + made["clashesDeleted"] + " clash(es).\n\nThe search sets stay; "
                + (made.TryGetValue("setsUnused", out unused) ? unused + " of them are not used by any test any more." : "whether a test still uses them cannot be read.")
                + (made.TryGetValue("prioritiesProblem", out problem) ? "\n\nThe priorities were not removed: " + problem : "");
        }
    }
}
