using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>A clash test BIMRadar made from the matrix, as kept in <see cref="MatrixMemory"/>.</summary>
    public sealed class MatrixMade
    {
        public string Id;
        public string Name;
        /// <summary>The two elements; see <see cref="MatrixMemory.Key"/>.</summary>
        public string A;
        public string B;
        /// <summary>The priority the matrix gave it, or null.</summary>
        public string Priority;
    }

    /// <summary>A clash test as it is now.</summary>
    public sealed class ClashTestState
    {
        public ClashTestEntry Test;
        /// <summary>Null when they cannot be read.</summary>
        public ClashTestSettings Settings;
        /// <summary>False when what the two sides are linked to cannot be read.</summary>
        public bool SidesKnown;
        /// <summary>Paths of the sets each side is linked to; empty when it holds something else.</summary>
        public List<string> A = new List<string>();
        public List<string> B = new List<string>();

        internal bool Uses(string path) { return A.Concat(B).Any(p => SetPaths.Same(p, path)); }

        /// <summary>Is one side this set and the other that one, either way round?</summary>
        internal bool SidesAre(string a, string b)
        {
            Func<List<string>, string, bool> only = (side, path) => side.Count == 1 && SetPaths.Same(side[0], path);
            return SidesKnown && (only(A, a) && only(B, b) || only(A, b) && only(B, a));
        }
    }

    /// <summary>Reads all tests with their settings and links in one pass.</summary>
    public interface IClashTestStates
    {
        IList<ClashTestState> States();
    }

    /// <summary>Reads what a stored set searches for.</summary>
    public interface ISetSearches
    {
        /// <summary>Null when it is no search set or cannot be read for certain: then it counts as changed.</summary>
        SearchSpec SearchOf(SetNode set);
    }

    public static class SearchSpecs
    {
        /// <summary>The same conditions in the same groups; the order of neither matters.</summary>
        public static bool Same(SearchSpec a, SearchSpec b) { return a != null && b != null && Text(a) == Text(b); }

        private static string Text(SearchSpec spec)
        {
            Func<ConditionSpec, string> condition = c => Json.Serialize(new List<object>
            {
                c.Category, c.Property, c.Op.ToString(), c.Value == null ? null : c.Value.GetType().Name, Convert.ToString(c.Value, CultureInfo.InvariantCulture)
            });
            var groups = spec.Groups.Select(g => string.Join("&", g.Select(condition).OrderBy(t => t, StringComparer.Ordinal).ToArray()));
            return string.Join("|", groups.OrderBy(t => t, StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>The review work on one test's results.</summary>
    public sealed class MatrixReview
    {
        public int Results;
        public int NotNew;
        /// <summary>Clashes with a comment or an assignment.</summary>
        public int Noted;
        public int Grouped;
        /// <summary>Not everything could be read: counted as review work.</summary>
        public bool Unsure;

        public bool Work { get { return Results > 0 && (NotNew > 0 || Noted > 0 || Grouped > 0 || Unsure); } }
    }

    /// <summary>Held: kept, because a test BIMRadar may not change uses it.</summary>
    public enum MatrixSetAction { Keep, Create, Replace, Held }

    public sealed class MatrixSetChange
    {
        public SetTarget Target;
        public MatrixSetAction Action;
    }

    /// <summary>One test of the matrix beside the test that is there for it.</summary>
    public sealed class MatrixTestChange
    {
        public MatrixTest Matrix;
        public string Name;
        /// <summary>The host's name of the type.</summary>
        public string Type;
        /// <summary>Null when neither the matrix nor the user gives one: the test keeps what it has.</summary>
        public double? Mm;
        /// <summary>Null for a new test.</summary>
        public ClashTestState Host;
        /// <summary>The name that test had before anything was written.</summary>
        public string HostName;
        /// <summary>Null when BIMRadar has not recorded it yet.</summary>
        public MatrixMade Record;

        public bool NameDiffers;
        public bool TypeDiffers;
        public bool ToleranceDiffers;
        public bool SidesDiffer;
        public bool SearchDiffers;
        public bool PriorityDiffers;
        /// <summary>Its new name is used by another test, so the old one stays.</summary>
        public bool NameTaken;

        public bool New { get { return Host == null; } }

        public bool Differs { get { return NameDiffers || TypeDiffers || ToleranceDiffers || SidesDiffer || SearchDiffers || PriorityDiffers; } }

        /// <summary>The test itself is written; a changed search or priority alone does not touch it.</summary>
        public bool Writes { get { return New || NameDiffers && !NameTaken || TypeDiffers || ToleranceDiffers || SidesDiffer; } }

        /// <summary>The name it has when this is done.</summary>
        public string FinalName(bool update)
        {
            return New || update && !NameTaken && NameDiffers ? Name : HostName;
        }
    }

    /// <summary>What a run of the matrix would do to what is there. Changes nothing.</summary>
    public sealed class MatrixChanges
    {
        /// <summary>Reading comments and assignments stops after this many clashes.</summary>
        public const int MaxNotesRead = 5000;

        public bool Update;
        public readonly List<MatrixTestChange> Tests = new List<MatrixTestChange>();
        /// <summary>Tests BIMRadar made that the matrix no longer has. Deleted only on request: see <see cref="DeleteOldTestsOp{T}"/>.</summary>
        public readonly List<ClashTestState> Removed = new List<ClashTestState>();
        /// <summary>Names of new tests that are not made because a test of that name is there already.</summary>
        public readonly List<string> Taken = new List<string>();
        /// <summary>Element pairs that several tests share, where a rename was therefore not guessed.</summary>
        public int Ambiguous;
        /// <summary>By element.</summary>
        public readonly SortedDictionary<int, MatrixSetChange> Sets = new SortedDictionary<int, MatrixSetChange>();
        /// <summary>Tests with results that would be changed, with their review work.</summary>
        public readonly List<MatrixReview> Reviews = new List<MatrixReview>();
        /// <summary>A test whose links cannot be read might use a set that is replaced.</summary>
        public bool LinksUnknown;
        /// <summary>The line of the confirmation about tests the matrix gives no distance; null when there are none.</summary>
        public string NoDistance;

        public IEnumerable<MatrixTestChange> Matched { get { return Tests.Where(t => !t.New); } }
        public int NewCount { get { return Tests.Count(t => t.New); } }
        public int RenamedCount { get { return Matched.Count(t => t.NameDiffers); } }
        public int ChangedCount { get { return Matched.Count(t => !t.NameDiffers && t.Differs); } }
        public int UnchangedCount { get { return Matched.Count(t => !t.Differs); } }

        /// <summary>"New 2, changed 1 (tolerance 1), renamed 0, unchanged 5, no longer in the matrix 0."</summary>
        public string Summary
        {
            get
            {
                var what = new List<string>();
                Action<string, Func<MatrixTestChange, bool>> add = (word, test) =>
                {
                    int n = Matched.Count(test);
                    if (n > 0) { what.Add(word + " " + Number(n)); }
                };
                add("name", t => t.NameDiffers);
                add("type", t => t.TypeDiffers);
                add("tolerance", t => t.ToleranceDiffers);
                add("priority", t => t.PriorityDiffers);
                add("sets of the test", t => t.SidesDiffer);
                add("search of a set", t => t.SearchDiffers);
                return "New " + Number(NewCount) + ", changed " + Number(ChangedCount) + ", renamed " + Number(RenamedCount) + ", unchanged " + Number(UnchangedCount)
                    + ", no longer in the matrix " + Number(Removed.Count) + "." + (what.Count == 0 ? "" : " Changes: " + string.Join(", ", what.ToArray()) + ".");
            }
        }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        // ------------------------------------------------------------------ compare

        /// <param name="setNames">The set name of every matrix element.</param>
        /// <param name="testNames">The name of every matrix test.</param>
        /// <param name="wanted">The tests that may be made new.</param>
        public static MatrixChanges Of<T>(MatrixRequest r, IClashTestStore<T> store, ISetStore<T> sets, ClashRuleSet rules,
            IList<string> setNames, IDictionary<MatrixTest, string> testNames, IList<MatrixTest> wanted) where T : class
        {
            var c = new MatrixChanges { Update = r.UpdateExisting };
            List<string> folder = SetPaths.Folder(r.Folder);
            IList<SetNode> tree = sets.Tree();
            List<SetTarget> targets = setNames.Select(n => SetTarget.Locate(tree, folder, n)).ToList();
            string[] paths = targets.Select(t => t.Path).ToArray();
            double mm = LengthUnits.RequireMillimetres(store.Units);
            var reader = store as IClashTestStates;
            IList<ClashTestState> states = reader != null ? reader.States()
                : store.Tests().Select(t => new ClashTestState { Test = t, Settings = store.Settings(t) }).ToList();

            Dictionary<ClashTestState, Owned> ours = Ours(r, states, paths, testNames);
            Match(c, r, ours, testNames);

            foreach (MatrixTestChange x in c.Matched) { Compare(x, r, paths, targets, rules, mm); }
            c.Removed.AddRange(states.Where(s => ours.ContainsKey(s) && !c.Tests.Any(x => x.Host == s)));

            HashSet<string> occupied = Names(states.Where(s => !c.Tests.Any(x => x.Host == s)).Select(s => s.Test.Name));
            var done = new HashSet<MatrixTest>(c.Tests.Select(x => x.Matrix));
            foreach (MatrixTest t in wanted.Where(t => !done.Contains(t)))
            {
                c.Tests.Add(Change(r, t, testNames[t]));
            }

            Plan(c, r, states, ours, sets, targets, store);

            // Names last: a test that is left alone keeps its name, and that may be a name another one wants.
            bool again = true;
            while (again)
            {
                again = false;
                HashSet<string> kept = Names(c.Matched.Where(x => x.FinalName(c.Update) != x.Name).Select(x => x.HostName));
                kept.UnionWith(occupied);
                foreach (MatrixTestChange x in c.Matched.Where(x => x.NameDiffers && !x.NameTaken && kept.Contains(x.Name) && !string.Equals(x.HostName, x.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    x.NameTaken = true;
                    again = true;
                }
            }
            HashSet<string> final = Names(c.Matched.Select(x => x.FinalName(c.Update)));
            final.UnionWith(occupied);
            foreach (MatrixTestChange x in c.Tests.Where(x => x.New && final.Contains(x.Name)).ToList())
            {
                c.Taken.Add(x.Name);
                c.Tests.Remove(x);
            }
            // A set nothing is made or changed for stays out.
            foreach (int i in c.Sets.Keys.ToList())
            {
                if (c.Sets[i].Action == MatrixSetAction.Create && !c.Tests.Any(x => x.Writes && (c.Update || x.New) && (x.Matrix.A == i || x.Matrix.B == i))) { c.Sets.Remove(i); }
            }
            return c;
        }

        private static HashSet<string> Names(IEnumerable<string> names)
        {
            return new HashSet<string>(names.Select(n => n ?? ""), StringComparer.OrdinalIgnoreCase);
        }

        private static MatrixTestChange Change(MatrixRequest r, MatrixTest t, string name)
        {
            string type = t.Type == MatrixTestType.Clearance ? "clearance" : t.Type == MatrixTestType.HardConservative ? "hard_conservative"
                : t.Type == MatrixTestType.Duplicates ? "duplicates" : "hard";
            return new MatrixTestChange
            {
                Matrix = t, Name = name, Type = ClashTestTypes.ToHost(type),
                Mm = t.Mm ?? Normal(r, t)
            };
        }

        /// <summary>What a test gets when the matrix gives it no distance; null when the user gave none.</summary>
        internal static double? Normal(MatrixRequest r, MatrixTest t)
        {
            return t.Type == MatrixTestType.Clearance ? r.ClearanceMm : t.Type == MatrixTestType.Duplicates ? 0 : r.HardMm;
        }

        /// <summary>Does the distance mean the same for both types? Hard and hard (conservative) do.</summary>
        private static bool SameDistance(string a, string b)
        {
            Func<string, string> kind = s => string.Equals(s, "HardConservative", StringComparison.OrdinalIgnoreCase) ? "HARD" : (s ?? "").ToUpperInvariant();
            return kind(a) == kind(b);
        }

        private sealed class Owned
        {
            internal MatrixMade Record;
            /// <summary>Element numbers; -1 when the matrix no longer has the element.</summary>
            internal int A = -1;
            internal int B = -1;
        }

        /// <summary>The element a kept key stands for, or -1. A label can get or lose a twin between two revisions.</summary>
        internal static int Element(ClashMatrix m, string key)
        {
            var all = Enumerable.Range(0, m.Elements.Count).ToList();
            foreach (Func<int, string> form in new Func<int, string>[] { i => MatrixMemory.Key(m, i), i => m.Elements[i].Discipline + "|" + m.Elements[i].Label, i => m.Elements[i].Label })
            {
                List<int> found = all.Where(i => string.Equals(form(i), key, StringComparison.OrdinalIgnoreCase)).ToList();
                if (found.Count == 1) { return found[0]; }
            }
            return -1;
        }

        /// <summary>The tests BIMRadar made: recorded ones, and earlier ones with the exact name between the sets of the elements.</summary>
        private static Dictionary<ClashTestState, Owned> Ours(MatrixRequest r, IList<ClashTestState> states, string[] paths, IDictionary<MatrixTest, string> testNames)
        {
            var ours = new Dictionary<ClashTestState, Owned>();
            var records = new List<MatrixMade>(r.Made ?? new MatrixMade[0]);
            Action<ClashTestState, MatrixMade> take = (state, record) =>
            {
                records.Remove(record);
                ours[state] = new Owned { Record = record, A = Element(r.Matrix, record.A), B = Element(r.Matrix, record.B) };
            };
            // A position is no id: it moves when tests are added or removed.
            Func<string, bool> position = id => id == null || id.StartsWith("test:", StringComparison.Ordinal);
            foreach (ClashTestState s in states.Where(s => !position(s.Test.Id)))
            {
                MatrixMade record = records.FirstOrDefault(x => string.Equals(x.Id, s.Test.Id, StringComparison.OrdinalIgnoreCase));
                if (record != null) { take(s, record); }
            }
            foreach (ClashTestState s in states.Where(s => !ours.ContainsKey(s)))
            {
                MatrixMade record = records.FirstOrDefault(x =>
                {
                    if (!string.Equals(x.Name, s.Test.Name, StringComparison.OrdinalIgnoreCase)) { return false; }
                    if (!s.SidesKnown) { return position(s.Test.Id); }
                    int a = Element(r.Matrix, x.A), b = Element(r.Matrix, x.B);
                    return a >= 0 && b >= 0 && s.SidesAre(paths[a], paths[b]);
                });
                if (record != null) { take(s, record); continue; }
                foreach (MatrixTest t in r.Matrix.Tests)
                {
                    if (!string.Equals(testNames[t], s.Test.Name, StringComparison.OrdinalIgnoreCase) || !s.SidesAre(paths[t.A], paths[t.B])) { continue; }
                    ours[s] = new Owned { A = t.A, B = t.B };
                    break;
                }
            }
            return ours;
        }

        private static string Pair(int a, int b) { return a < 0 || b < 0 ? null : Math.Min(a, b) + " " + Math.Max(a, b); }

        private static void Match(MatrixChanges c, MatrixRequest r, Dictionary<ClashTestState, Owned> ours, IDictionary<MatrixTest, string> testNames)
        {
            var tests = new List<MatrixTest>(r.Matrix.Tests);
            var hosts = ours.Keys.ToList();
            Action<MatrixTest, ClashTestState> match = (t, s) =>
            {
                MatrixTestChange x = Change(r, t, testNames[t]);
                x.Host = s;
                x.HostName = s.Test.Name;
                x.Record = ours[s].Record;
                c.Tests.Add(x);
                tests.Remove(t);
                hosts.Remove(s);
            };
            Func<ClashTestState, string> pairOf = s => Pair(ours[s].A, ours[s].B);
            Func<MatrixTest, ClashTestState, bool> sameName = (t, s) => string.Equals(testNames[t], s.Test.Name, StringComparison.OrdinalIgnoreCase);

            // The same two elements under the same name.
            foreach (MatrixTest t in tests.ToList())
            {
                List<ClashTestState> found = hosts.Where(s => pairOf(s) == Pair(t.A, t.B) && sameName(t, s)).ToList();
                if (found.Count == 1) { match(t, found[0]); }
            }
            // Renamed: only when one test of the matrix and one test here have these two elements.
            var shared = new HashSet<string>();
            foreach (MatrixTest t in tests.ToList())
            {
                string pair = Pair(t.A, t.B);
                List<ClashTestState> found = hosts.Where(s => pairOf(s) == pair).ToList();
                if (found.Count == 0) { continue; }
                if (found.Count == 1 && ours.Keys.Count(s => pairOf(s) == pair) == 1 && r.Matrix.Tests.Count(o => Pair(o.A, o.B) == pair) == 1) { match(t, found[0]); }
                else { shared.Add(pair); }
            }
            c.Ambiguous = shared.Count;
            // The same name, and an element the matrix no longer has under that key (renamed there): its sets change.
            foreach (MatrixTest t in tests.ToList())
            {
                List<ClashTestState> found = hosts.Where(s => sameName(t, s) && pairOf(s) == null).ToList();
                if (found.Count == 1) { match(t, found[0]); }
            }
        }

        private static void Compare(MatrixTestChange x, MatrixRequest r, string[] paths, List<SetTarget> targets, ClashRuleSet rules, double mm)
        {
            ClashTestSettings now = x.Host.Settings;
            x.NameDiffers = !string.Equals(x.Name, x.HostName, StringComparison.Ordinal);
            x.TypeDiffers = now == null || !string.Equals(now.Type, x.Type, StringComparison.OrdinalIgnoreCase);
            // No distance in the matrix: a tolerance typed by hand stays, unless the type changes what it means.
            if (!x.Matrix.Mm.HasValue && (now == null || SameDistance(now.Type, x.Type))) { x.Mm = null; }
            // More than the two decimals a tolerance is shown with.
            x.ToleranceDiffers = x.Mm.HasValue && (now == null || Math.Abs(now.Tolerance * mm - x.Mm.Value) > 0.01);
            int a = x.Matrix.A, b = x.Matrix.B;
            if (r.Finds[a].HasSearch && r.Finds[b].HasSearch)
            {
                // Links that cannot be read are taken as right, unless a set is not even there.
                x.SidesDiffer = x.Host.SidesKnown ? !x.Host.SidesAre(paths[a], paths[b]) : targets[a].Existing == null || targets[b].Existing == null;
            }
            if (rules == null) { return; }
            ClashTestOverride set = rules.Override(x.HostName);
            string current = set == null ? null : set.Priority;
            x.PriorityDiffers = x.Matrix.Priority != null ? !string.Equals(current, x.Matrix.Priority, StringComparison.OrdinalIgnoreCase)
                // Only a priority the matrix gave before is taken away again.
                : current != null && x.Record != null && x.Record.Priority != null;
        }

        /// <summary>Which sets are made, replaced or kept, and the review work of the tests that change.</summary>
        private static void Plan<T>(MatrixChanges c, MatrixRequest r, IList<ClashTestState> states, Dictionary<ClashTestState, Owned> ours,
            ISetStore<T> sets, List<SetTarget> targets, IClashTestStore<T> store) where T : class
        {
            var searches = sets as ISetSearches;
            var needed = c.Tests.Where(x => x.New || c.Update).SelectMany(x => new[] { x.Matrix.A, x.Matrix.B }).Distinct().Where(i => r.Finds[i].HasSearch);
            foreach (int i in needed)
            {
                SetNode there = targets[i].Existing;
                MatrixSetAction action = there == null ? MatrixSetAction.Create
                    : searches != null && there.Kind == SetKind.Search && SearchSpecs.Same(searches.SearchOf(there), r.Finds[i].Search()) ? MatrixSetAction.Keep
                    : MatrixSetAction.Replace;
                c.Sets[i] = new MatrixSetChange { Target = targets[i], Action = action };
            }

            var replaced = c.Sets.Where(s => s.Value.Action == MatrixSetAction.Replace).ToList();
            Func<ClashTestState, int, bool> uses = (s, i) =>
            {
                if (s.SidesKnown) { return s.Uses(targets[i].Path); }
                MatrixTestChange x = c.Matched.FirstOrDefault(m => m.Host == s);
                if (x != null) { return x.Matrix.A == i || x.Matrix.B == i; }
                return ours.ContainsKey(s) && (ours[s].A == i || ours[s].B == i);
            };
            foreach (MatrixTestChange x in c.Matched) { x.SearchDiffers = replaced.Any(s => uses(x.Host, s.Key)); }
            if (r.CountOnly) { return; }
            c.LinksUnknown = replaced.Count > 0 && states.Any(s => !s.SidesKnown && !ours.ContainsKey(s));

            // A set is replaced only when every test that uses it may be changed: not one made by hand, and none at all
            // while changing is off. Review work holds nothing: it is kept when a test or its set changes.
            foreach (var s in replaced)
            {
                if (!states.Any(t => uses(t, s.Key) && (!c.Update || !ours.ContainsKey(t)))) { continue; }
                s.Value.Action = MatrixSetAction.Held;
                foreach (MatrixTestChange x in c.Matched.Where(x => uses(x.Host, s.Key)))
                {
                    x.SearchDiffers = c.Sets.Any(o => o.Value.Action == MatrixSetAction.Replace && uses(x.Host, o.Key));
                }
            }
            if (!c.Update) { return; }
            int budget = MaxNotesRead;
            foreach (MatrixTestChange x in c.Matched.Where(x => x.NameDiffers || x.TypeDiffers || x.ToleranceDiffers || x.SidesDiffer || x.SearchDiffers))
            {
                MatrixReview found = Read(store, x.Host.Test, ref budget);
                if (found.Results > 0) { c.Reviews.Add(found); }
            }
        }

        internal static MatrixReview Read<T>(IClashTestStore<T> store, ClashTestEntry test, ref int budget) where T : class
        {
            var found = new MatrixReview();
            try
            {
                foreach (ClashResultEntry result in store.Results(test))
                {
                    found.Results++;
                    if (!string.Equals(result.Status, "New", StringComparison.OrdinalIgnoreCase)) { found.NotNew++; }
                    if (result.GroupId != null) { found.Grouped++; }
                    if (budget <= 0) { found.Unsure = true; continue; }
                    budget--;
                    try
                    {
                        if (!string.IsNullOrEmpty(store.Details(result).AssignedTo) || store.Comments(result).Count > 0) { found.Noted++; }
                    }
                    catch (Exception ex) when (ex is CommentsUnavailableException || ex is RpcException) { found.Unsure = true; }
                }
            }
            catch (RpcException)
            {
                found.Results = Math.Max(1, found.Results);
                found.Unsure = true;
            }
            return found;
        }
    }
}
