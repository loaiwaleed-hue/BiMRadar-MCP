using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class FakeSet
        {
            public string Name;
            public SetKind Kind;
            public int Items;
            public SearchSpec Spec;
            public readonly List<FakeSet> Kids = new List<FakeSet>();
        }

        private sealed class FakeSets : ISetStore<Node>
        {
            public readonly FakeSet Root = new FakeSet { Kind = SetKind.Folder };
            public readonly List<string> Calls = new List<string>();
            /// <summary>Items a search finds, by the text of its first condition.</summary>
            public Func<SearchSpec, int> Count = s => 5;

            public IList<SetNode> Tree() { return Read(Root, new List<string>(), new int[0]); }

            private static List<SetNode> Read(FakeSet parent, List<string> folder, int[] path)
            {
                return parent.Kids.Select((k, i) => new SetNode
                {
                    Name = k.Name, Kind = k.Kind, Folder = folder, IndexPath = path.Concat(new[] { i }).ToArray(),
                    ExplicitCount = k.Kind == SetKind.Selection ? (int?)k.Items : null,
                    Children = Read(k, folder.Concat(new[] { k.Name }).ToList(), path.Concat(new[] { i }).ToArray())
                }).ToList();
            }

            private FakeSet At(int[] path) { return path.Aggregate(Root, (s, i) => s.Kids[i]); }
            public int CountMatches(SearchSpec spec) { return Count(spec); }
            public int CountSet(SetNode set) { var s = At(set.IndexPath); return s.Kind == SetKind.Search ? Count(s.Spec) : s.Items; }

            private void Put(IList<string> folder, FakeSet set)
            {
                FakeSet at = Root;
                foreach (string part in folder)
                {
                    FakeSet next = at.Kids.FirstOrDefault(k => k.Kind == SetKind.Folder && SetPaths.Same(k.Name, part));
                    if (next == null) { next = new FakeSet { Name = part, Kind = SetKind.Folder }; at.Kids.Add(next); }
                    at = next;
                }
                int i = at.Kids.FindIndex(k => k.Kind != SetKind.Folder && SetPaths.Same(k.Name, set.Name));
                if (i < 0) { at.Kids.Add(set); } else { at.Kids[i] = set; }
                Calls.Add("save " + string.Join("/", folder.Concat(new[] { set.Name })));
            }

            public void SaveSearchSet(IList<string> folder, string name, SearchSpec spec) { Put(folder, new FakeSet { Name = name, Kind = SetKind.Search, Spec = spec }); }
            public void SaveSelectionSet(IList<string> folder, string name, IList<Node> items) { Put(folder, new FakeSet { Name = name, Kind = SetKind.Selection, Items = items.Count }); }

            public void Delete(SetNode node)
            {
                FakeSet parent = At(node.IndexPath.Take(node.IndexPath.Length - 1).ToArray());
                parent.Kids.RemoveAt(node.IndexPath[node.IndexPath.Length - 1]);
                Calls.Add("delete " + node.Path);
            }
        }

        private sealed class FakeTestStore : IClashTestStore<Node>
        {
            public readonly FakeClashStore Inner = new FakeClashStore { Units = "Meters" };
            public readonly List<ClashTestSpec<Node>> Saved = new List<ClashTestSpec<Node>>();
            public int ResultsPerRun = 3;
            public ClashTestSettings Current = new ClashTestSettings { Type = "Hard", Tolerance = 0.001 };

            public string Units { get { return Inner.Units; } }
            public IList<ClashTestEntry> Tests() { return Inner.Tests(); }
            public IEnumerable<ClashResultEntry> Results(ClashTestEntry t) { return Inner.Results(t); }
            public ClashDetails<Node> Details(ClashResultEntry r) { return Inner.Details(r); }
            public IList<ClashComment> Comments(ClashResultEntry r) { return Inner.Comments(r); }
            public string GridName(ClashResultEntry r) { return null; }
            public void SetStatus(ClashResultEntry r, string s) { }
            public void Assign(ClashResultEntry r, string s) { }
            public void AddComment(ClashResultEntry r, string s) { }
            public void MoveIntoGroup(ClashTestEntry t, string g, IList<ClashResultEntry> r) { }
            public ClashTestSettings Settings(ClashTestEntry t) { return Current; }

            public void SaveTest(ClashTestSpec<Node> spec)
            {
                Saved.Add(spec);
                if (spec.ExistingId == null) { Inner.Test("t" + (Inner.TestList.Count + 1), spec.Name); }
            }

            public void RunTest(ClashTestEntry test)
            {
                Inner.Calls.Add("run " + test.Id);
                Inner.Clashes[test.Id].Clear();
                for (int i = 0; i < ResultsPerRun; i++) { Inner.Add(test, test.Id + "-r" + i); }
            }
        }

        private static Dictionary<string, object> Cond(string property, string op, object value)
        {
            var d = A("category", "Element", "property", property, "op", op);
            if (value != null) { d["value"] = value; }
            return d;
        }

        private static Dictionary<string, object> RunSetOp(FakeSets sets, IWriteOp<ISetStore<Node>> op,
            Dictionary<string, object> args, FakeUndo undo = null, McpSettings settings = null, Answer answer = null)
        {
            var runner = new WriteRunner<ISetStore<Node>>(() => settings ?? McpSettings.AllOn(null), new NoAudit(), answer ?? new Answer { Yes = true }, () => "u");
            var steps = new List<WriteStep<ISetStore<Node>>>
            {
                new WriteStep<ISetStore<Node>> { Op = op, Arguments = WriteRunner<ISetStore<Node>>.WithoutDryRun(args) }
            };
            return ClashWriteOp<Node>.Tidy(runner.Execute(sets, undo ?? new FakeUndo(), "doc", op.Name, args, op.ActionTitle, steps));
        }

        private static Dictionary<string, object> RunTestOp(FakeTestStore store, IWriteOp<IClashTestStore<Node>> op,
            Dictionary<string, object> args, Answer answer = null, FakeUndo undo = null)
        {
            var runner = new WriteRunner<IClashTestStore<Node>>(() => McpSettings.AllOn(null), new NoAudit(), answer ?? new Answer { Yes = true }, () => "u");
            var steps = new List<WriteStep<IClashTestStore<Node>>>
            {
                new WriteStep<IClashTestStore<Node>> { Op = op, Arguments = WriteRunner<IClashTestStore<Node>>.WithoutDryRun(args) }
            };
            return ClashTestOp<Node>.Tidied(runner.Execute(store, undo ?? new FakeUndo(), "doc", op.Name, args, op.ActionTitle, steps));
        }

        private static ClashBetweenOp<Node> Between(FakeSets sets, FakeModel m)
        {
            return new ClashBetweenOp<Node>(sets, m, new PathCache(), ScanBudget.Default());
        }

        private static void RegisterNavisworksSets()
        {
            Add("sets: conditions parse, OR groups, bad input refused", () =>
            {
                SearchSpec and = SearchSpec.Parse(L(Cond("Category", "equals", "Ducts"), Cond("Level", "not_equals", "L1")), "conditions");
                Equal(1, and.Groups.Count, "one group");
                Equal("Element/Category equals 'Ducts' AND Element/Level not_equals 'L1'", and.Text, "text");
                SearchSpec or = SearchSpec.Parse(L(L(Cond("Category", "equals", "Ducts")), L(Cond("Mark", "exists", null), Cond("Width", "contains", 5L))), "or_groups");
                Equal(2, or.Groups.Count, "groups");
                Equal("5", or.Groups[1][1].Value, "contains compares text");
                foreach (object bad in new object[]
                {
                    "x", L(), L("x"), L(Cond("a", "like", "b")), L(Cond("a", "equals", null)), L(Cond("a", "contains", "")),
                    L(A("category", "Element", "op", "exists")), L(A("category", "c", "property", "p", "op", "exists", "extra", 1L)),
                    L(L(Cond("a", "exists", null)), Cond("a", "exists", null)),
                    Enumerable.Range(0, 21).Select(i => (object)Cond("a", "exists", null)).ToList()
                })
                {
                    Throws<RpcException>(() => SearchSpec.Parse(bad, "conditions"));
                }
            });

            Add("sets: create search set previews the count, creates once, replaces only with overwrite", () =>
            {
                var sets = new FakeSets();
                var args = A("name", "Ducts", "folder", "Coordination/MEP", "conditions", L(Cond("Category", "equals", "Ducts")));
                var preview = RunSetOp(sets, new CreateSearchSetOp<Node>(), args);
                Equal(true, preview["dryRun"], "dry run by default");
                True(((string)Dicts(preview, "items")[0]["after"]).Contains("(5 item(s) now)"), "count in preview");
                Equal(0, sets.Calls.Count, "nothing done");

                var undo = new FakeUndo();
                args["dry_run"] = false;
                RunSetOp(sets, new CreateSearchSetOp<Node>(), args, undo);
                Equal("save Coordination/MEP/Ducts", sets.Calls.Single(), "saved");
                Equal(1, undo.Groups, "one undo group");
                Throws<RpcException>(() => RunSetOp(sets, new CreateSearchSetOp<Node>(), args));
                args["overwrite"] = true;
                RunSetOp(sets, new CreateSearchSetOp<Node>(), args);
                Equal(1, sets.Tree()[0].Children[0].Children.Count, "replaced in place");

                args["name"] = "MEP";
                args["folder"] = "Coordination";
                Throws<RpcException>(() => RunSetOp(sets, new CreateSearchSetOp<Node>(), args)); // a folder has that name
                Throws<RpcException>(() => RunSetOp(sets, new CreateSearchSetOp<Node>(), A("name", "a/b", "conditions", L(Cond("a", "exists", null)))));
                Throws<RpcException>(() => RunSetOp(sets, new CreateSearchSetOp<Node>(), A("name", "x")));
                Throws<RpcException>(() => RunSetOp(sets, new CreateSearchSetOp<Node>(), A("name", "x", "folder", "Coordination/MEP/Ducts", "conditions", L(Cond("a", "exists", null)))));
            });

            Add("sets: selection set from ids or from the current selection", () =>
            {
                FakeModel m = SampleModel();
                var sets = new FakeSets();
                Func<CreateSelectionSetOp<Node>> op = () => new CreateSelectionSetOp<Node>(m, new PathCache(), ScanBudget.Default());
                RunSetOp(sets, op(), A("name", "s", "item_ids", L("path:0/0", "path:1"), "dry_run", false));
                Equal(2, sets.Root.Kids[0].Items, "from ids");
                Throws<RpcException>(() => RunSetOp(sets, op(), A("name", "t", "from_selection", true)));
                m.Selected = new List<Node> { m.RootList[0] };
                RunSetOp(sets, op(), A("name", "t", "from_selection", true, "dry_run", false));
                Equal(1, sets.Root.Kids[1].Items, "from selection");
                Throws<RpcException>(() => RunSetOp(sets, op(), A("name", "u")));
                Throws<RpcException>(() => RunSetOp(sets, op(), A("name", "u", "from_selection", true, "item_ids", L("path:0"))));
                Throws<RpcException>(() => RunSetOp(sets, op(), A("name", "u", "item_ids", L("path:9"))));
            });

            Add("sets: list, find by path or unique name, delete needs both switches", () =>
            {
                var sets = new FakeSets();
                var spec = SearchSpec.Parse(L(Cond("a", "exists", null)), "c");
                sets.SaveSearchSet(new[] { "F" }, "X", spec);
                sets.SaveSearchSet(new string[0], "X", spec);
                sets.SaveSelectionSet(new string[0], "Y", new Node[] { new Node() });
                sets.Calls.Clear();

                var list = Dicts(SetQueries<Node>.List(sets, A(), ScanBudget.Default()), "sets");
                Equal("F,F/X,X,Y", string.Join(",", list.Select(s => (string)s["path"])), "paths");
                True(!list[1].ContainsKey("itemCount"), "searches are not run by default");
                Equal(1, list[3]["itemCount"], "selection count");
                Equal(5, Dicts(SetQueries<Node>.List(sets, A("count_search", true), ScanBudget.Default()), "sets")[1]["itemCount"], "counted");

                Equal("F/X", SetPaths.Find(sets.Tree(), "f/x", false).Path, "by path");
                Equal("X", SetPaths.Find(sets.Tree(), "X", false).Path, "the top-level path wins over another folder's name");
                sets.SaveSearchSet(new[] { "G" }, "Z", spec);
                sets.SaveSearchSet(new[] { "H" }, "Z", spec);
                sets.Calls.Clear();
                Throws<RpcException>(() => SetPaths.Find(sets.Tree(), "Z", false));
                Throws<RpcException>(() => SetPaths.Find(sets.Tree(), "F", false));

                var noDelete = new McpSettings(true, false, false, false, null, "p");
                var args = A("set", "F", "dry_run", false);
                Throws<RpcException>(() => RunSetOp(sets, new DeleteSetOp<Node>(), args, null, noDelete));
                Throws<RpcException>(() => RunSetOp(sets, new DeleteSetOp<Node>(), args)); // not empty
                args["include_contents"] = true;
                var no = new Answer { Yes = false };
                Throws<RpcException>(() => RunSetOp(sets, new DeleteSetOp<Node>(), args, null, null, no));
                Equal("1 0", no.Asked + " " + sets.Calls.Count, "a delete is asked about, No deletes nothing");
                RunSetOp(sets, new DeleteSetOp<Node>(), args);
                Equal("delete F", sets.Calls.Single(), "deleted");
            });

            Add("clash test: create converts the tolerance, links sets or items, overwrites only when asked", () =>
            {
                FakeModel m = SampleModel();
                var sets = new FakeSets();
                sets.SaveSelectionSet(new string[0], "Walls", new Node[] { new Node() });
                var store = new FakeTestStore();
                Func<CreateClashTestOp<Node>> op = () => new CreateClashTestOp<Node>(sets, m, new PathCache(), ScanBudget.Default());
                var args = A("name", "T", "selection_a", "Walls", "selection_b", L("path:1"), "type", "clearance", "tolerance_mm", 10L, "self_intersect_a", true);
                var preview = RunTestOp(store, op(), args);
                Equal(0, store.Saved.Count, "preview only");
                Equal("clearance, tolerance 10 mm, A = set Walls, B = 1 item(s)", Dicts(preview, "items")[0]["after"], "after");

                args["dry_run"] = false;
                var done = RunTestOp(store, op(), args);
                ClashTestSpec<Node> spec = store.Saved.Single();
                Equal("Clearance", spec.Type, "host type name");
                Equal(0.01, spec.Tolerance.Value, "metres");
                Equal("Walls", spec.A.Set.Name, "set");
                Equal(1, spec.B.Items.Count, "items");
                Equal(true, spec.A.SelfIntersect.Value, "self");
                Equal("t1", done["testId"], "hoisted");
                Equal(0, store.Inner.Calls.Count, "not run");

                Throws<RpcException>(() => RunTestOp(store, op(), args));
                args["overwrite"] = true;
                args["run"] = true;
                var no = new Answer { Yes = false };
                var ran = RunTestOp(store, op(), args, no);
                Equal(0, no.Asked, "create with run does not ask");
                Equal("t1", store.Saved.Last().ExistingId, "changed, not duplicated");
                Equal(3, ran["resultCount"], "counts");
                True(!((string)ran["note"]).Contains("Ctrl+Z"), "no clean-undo promise");

                Throws<RpcException>(() => RunTestOp(store, op(), A("name", "U", "selection_a", "Walls")));
                Throws<RpcException>(() => RunTestOp(store, op(), A("name", "U", "selection_a", "Walls", "selection_b", "Nope")));
                Throws<RpcException>(() => RunTestOp(store, op(), A("name", "U", "selection_a", "Walls", "selection_b", "Walls", "type", "soft")));
                Throws<RpcException>(() => RunTestOp(store, op(), A("name", "U", "selection_a", "Walls", "selection_b", "Walls", "tolerance_mm", -1L)));
            });

            Add("clash test: update changes only what is given", () =>
            {
                FakeModel m = SampleModel();
                var sets = new FakeSets();
                var store = new FakeTestStore();
                store.Inner.Test("t1", "T");
                Func<UpdateClashTestOp<Node>> op = () => new UpdateClashTestOp<Node>(sets, m, new PathCache(), ScanBudget.Default());
                var preview = RunTestOp(store, op(), A("test", "T", "tolerance_mm", 25L));
                Equal("Hard, tolerance 1 mm", Dicts(preview, "items")[0]["before"], "before");
                RunTestOp(store, op(), A("test", "T", "tolerance_mm", 25L, "dry_run", false));
                ClashTestSpec<Node> spec = store.Saved.Single();
                True(spec.Type == null && spec.A.Empty && spec.B.Empty, "rest kept");
                Equal(0.025, spec.Tolerance.Value, "metres");
                Throws<RpcException>(() => RunTestOp(store, op(), A("test", "T")));
                Throws<RpcException>(() => RunTestOp(store, op(), A("test", "nope", "type", "hard")));
            });

            Add("clash_between: preview counts both sides; apply makes sets, test, run in one undo step; rerun updates", () =>
            {
                FakeModel m = SampleModel();
                var sets = new FakeSets { Count = s => s.Text.Contains("Ducts") ? 7 : 0 };
                var store = new FakeTestStore { ResultsPerRun = 25 };
                var args = A("name", "DvF", "a", L(Cond("Category", "equals", "Ducts")), "b", L(Cond("Category", "equals", "Framing")),
                    "tolerance_mm", 10L, "results", 5L);
                var preview = RunTestOp(store, Between(sets, m), args);
                True(((string)Dicts(preview, "items")[0]["after"]).Contains("(7 item(s) now)"), "a counted");
                True(((List<object>)preview["warnings"]).Cast<string>().Any(w => w.StartsWith("Side B has no items")), "b empty");
                Equal(0, sets.Calls.Count + store.Saved.Count + store.Inner.Calls.Count, "nothing done");

                args["dry_run"] = false;
                var no = new Answer { Yes = false };
                var undo = new FakeUndo();
                var done = RunTestOp(store, Between(sets, m), args, no, undo);
                Equal(0, no.Asked, "no question");
                Equal(1, undo.Groups, "one group");
                Equal("save BIMRadar \u2013 DvF \u2013 A;save BIMRadar \u2013 DvF \u2013 B", string.Join(";", sets.Calls), "sets");
                Equal("BIMRadar \u2013 DvF \u2013 B", store.Saved.Single().B.Set.Name, "test uses the set");
                Equal(25, done["resultCount"], "total");
                Equal(5, ((List<object>)done["resultIds"]).Count, "first N ids");
                Equal(5, Dicts(done, "results").Count, "first N results");

                RunTestOp(store, Between(sets, m), args);
                Equal(1, store.Inner.TestList.Count, "same test");
                Equal("t1", store.Saved.Last().ExistingId, "updated");
                Equal(2, sets.Root.Kids.Count, "same two sets");

                var byName = A("name", "Other", "a", "BIMRadar \u2013 DvF \u2013 A", "b", L(Cond("Category", "equals", "Ducts")), "b_name", "Ducts again", "dry_run", false);
                RunTestOp(store, Between(sets, m), byName);
                Equal("BIMRadar \u2013 DvF \u2013 A", store.Saved.Last().A.Set.Name, "existing set used");
                Equal("Ducts again", store.Saved.Last().B.Set.Name, "named set");
                Throws<RpcException>(() => RunTestOp(store, Between(sets, m), A("name", "x", "a", "nope", "b", "nope")));
                Throws<RpcException>(() => RunTestOp(store, Between(sets, m), A("name", "x", "a", L(Cond("a", "exists", null)))));
                Throws<RpcException>(() => RunTestOp(store, Between(sets, m), A("name", "x", "a", L(Cond("a", "exists", null)), "b", L(Cond("a", "exists", null)), "a_name", "s", "b_name", "S")));
            });
        }
    }
}
