using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>One model per name, each with a category node and some items below it.</summary>
        private static FakeModel OverviewModel(out List<List<Node>> items, int perModel, params string[] names)
        {
            var model = new FakeModel();
            items = new List<List<Node>>();
            foreach (string name in names)
            {
                var root = new Node { Name = name, Guid = Guid.NewGuid() };
                Node level = root.Add("Level 1");
                var list = new List<Node>();
                for (int i = 0; i < perModel; i++)
                {
                    Node item = level.Add(name + " item " + i);
                    item.Rows.Add(new PropertyRow("Element", "Category", i % 2 == 0 ? "Walls" : "Ducts"));
                    list.Add(item);
                }
                model.RootList.Add(root);
                items.Add(list);
            }
            return model;
        }

        private static void Clash(FakeClashStore store, ClashTestEntry test, Node a, Node b, string status = "New", double distance = -0.05)
        {
            FakeClash c = store.Add(test, "r" + store.Clashes[test.Id].Count, status);
            c.Details.Item1 = a;
            c.Details.Item2 = b;
            c.Details.Distance = distance;
        }

        private static OverviewData ReadOverview(FakeClashStore store, FakeModel model, ClashRuleSet rules = null, ISetContents<Node> sets = null)
        {
            var reader = new OverviewReader<Node>(store, model, sets ?? new FakeContents(), rules);
            while (!reader.Finished) { reader.Read(() => true); }
            return reader.Data;
        }

        private static OverviewView View(OverviewData data, DisciplineMap map = null)
        {
            var view = new OverviewView { Data = data, Disciplines = map ?? new DisciplineMap() };
            view.Update();
            return view;
        }

        private static ClashRuleSet OverviewRules(string json) { return ClashRuleSet.Read(Json.Parse(json)); }

        /// <summary>Models a, s, m: "Hard" has a-s (x2, one closed), a-a, s-m; "Soft" has one m-m, Approved unless said otherwise.</summary>
        private static OverviewData SmallOverview(ClashRuleSet rules = null, string soft1 = "Approved")
        {
            List<List<Node>> items;
            FakeModel model = OverviewModel(out items, 4, "a", "s", "m");
            var store = new FakeClashStore { Units = "Meters" };
            ClashTestEntry hard = store.Test("t1", "Hard"), soft = store.Test("t2", "Soft"), none = store.Test("t3", "Never run");
            none.Status = "New";
            Clash(store, hard, items[0][0], items[1][0]);
            Clash(store, hard, items[1][1], items[0][1], "Resolved");
            Clash(store, hard, items[0][0], items[0][2], "Active");
            Clash(store, hard, items[1][0], items[2][1]);
            Clash(store, soft, items[2][0], items[2][1], soft1);
            return ReadOverview(store, model, rules);
        }

        private static DisciplineMap Disc(params string[] pairs)
        {
            var map = new DisciplineMap();
            for (int i = 0; i < pairs.Length; i += 2) { map.Set(pairs[i], pairs[i + 1]); }
            return map;
        }

        private static int Cell(OverviewView v, string a, string b)
        {
            return v.Matrix[v.Columns.FindIndex(c => c.Label == a), v.Columns.FindIndex(c => c.Label == b)];
        }

        private static void RegisterNavisworksOverview()
        {
            Add("overview: open is New, Active and Reviewed; Approved and Resolved are closed", () =>
            {
                Equal("New,Active,Reviewed", string.Join(",", ClashStatus.All.Where(ClashSplit.IsOpen)), "open");
                True(ClashSplit.IsOpen("reviewed") && !ClashSplit.IsOpen("approved") && ClashSplit.IsOpen(null), "case, unknown");
                OverviewView v = View(SmallOverview());
                Equal(5, v.All.Total, "total");
                Equal(3, v.All.Open, "open");
                Equal(2, v.All.Closed, "closed");
                OverviewView r = View(SmallOverview(null, "Reviewed"));
                Equal(4, r.All.Open, "a reviewed clash is open");
                Equal(1, r.All.Closed, "until it is approved or resolved");
                r.OutstandingOnly = true;
                r.Update();
                Equal(1, Cell(r, "m", "m"), "and outstanding in the matrix");
                True(r.Rows.Any(x => x.Test.Name == "Soft"), "and its test stays listed");
                Equal(0, v.ByPriority.Count, "no priorities, none shown");
                True(v.Rows.All(x => x.Badge == null), "no badges");
            });

            Add("overview: the matrix is symmetric, a clash within one discipline counts once, unassigned models keep their file", () =>
            {
                OverviewView v = View(SmallOverview(), Disc(@"X:\other\A.rvt", "ARC", "s", "STR"));
                Equal("ARC,STR,m", string.Join(",", v.Columns.Select(c => c.Label)), "disciplines first, then the file without one");
                True(v.DisciplinesMissing, "m has none");
                Equal(2, Cell(v, "ARC", "STR"), "both orders");
                Equal(2, Cell(v, "STR", "ARC"), "symmetric");
                Equal(1, Cell(v, "ARC", "ARC"), "within, once");
                Equal(1, Cell(v, "m", "m"), "within an unassigned model");
                Equal(0, Cell(v, "ARC", "m"), "none");
                v.OutstandingOnly = true;
                v.Update();
                Equal(1, Cell(v, "ARC", "STR"), "outstanding only");
                Equal(0, Cell(v, "m", "m"), "approved is not outstanding");
                v.Disciplines.Set("s", "arc");
                v.OutstandingOnly = false;
                v.Update();
                Equal(2, v.Columns.Count, "two models of one discipline share a column, ignoring case");
                Equal(3, v.Matrix[0, 0], "and count once each");
            });

            Add("overview: an item of no loaded model is Unknown; two files that shorten alike stay apart", () =>
            {
                List<List<Node>> items;
                FakeModel model = OverviewModel(out items, 2, "Project-one-AAA-zone99", "Project-two-AAA-zone99");
                var store = new FakeClashStore { Units = "Meters" };
                ClashTestEntry t = store.Test("t1", "Hard");
                Clash(store, t, items[0][0], new Node { Name = "stray" });
                Clash(store, t, items[1][0], null);
                OverviewView v = View(ReadOverview(store, model));
                Equal(3, v.Columns.Count, "two files and Unknown");
                Equal("Unknown", v.Columns[2].Label, "last");
                True(v.Columns[0].Label != v.Columns[1].Label, v.Columns[0].Label + " / " + v.Columns[1].Label);
                Equal(1, v.Matrix[0, 2], "counted");
                Equal(2, v.All.Total, "in the totals");
            });

            Add("overview: unnamed columns show what differs between the files", () =>
            {
                Func<string[], string> labels = names => string.Join(",", DisciplineColumn.Distinct(names));
                Equal("A,E,M", labels(new[] { "Tower-West_A_001", "Tower-West_E_001", "tower-west_M_001" }), "shared start and end");
                Equal("Arch,Art", labels(new[] { "p1 Arch", "p1 Art" }), "whole parts only");
                Equal("Tower,Tower_S", labels(new[] { "Tower", "Tower_S" }), "nothing that would leave a name empty");
                Equal("only-one", labels(new[] { "only-one" }), "single");
                Equal("Abcde\u2026wxyz", DisciplineColumn.Shorten("Abcdefghijklmnopqrstuvwxyz"), "long");
            });

            Add("overview: the model of an item is walked once per item and ancestor", () =>
            {
                List<List<Node>> items;
                FakeModel model = OverviewModel(out items, 3, "a", "b");
                var counting = new CountingModel(model);
                var lookup = new ModelLookup<Node>(counting);
                Equal(0, lookup.ModelOf(items[0][0]), "a");
                Equal(1, lookup.ModelOf(items[1][2]), "b");
                int walked = counting.Parents;
                lookup.ModelOf(items[0][0]);
                Equal(walked, counting.Parents, "known item: no walk");
                lookup.ModelOf(items[0][1]);
                Equal(walked + 1, counting.Parents, "stops at the known level node");
                Equal(-1, lookup.ModelOf(new Node()), "not in a model");
            });

            Add("overview: a published NWD is split into the model files inside it", () =>
            {
                var model = new FakeModel();
                var nwd = new Node { Name = "Federated.nwd" };
                model.RootList.Add(nwd);
                Node arc = nwd.Add("Arc.nwc"), mep = nwd.Add("Mep.nwd");
                Node wall = arc.Add("Level 1").Add("Wall 1.5");
                Node duct = mep.Add("Ducts.nwc").Add("Level 1").Add("Duct"), pipe = mep.Add("Pipes.rvt").Add("Pipe");
                Node loose = nwd.Add("Sheet");
                var lookup = new ModelLookup<Node>(model);
                Equal("Arc.nwc,Ducts.nwc,Pipes.rvt", string.Join(",", lookup.Files), "inner files, not the containers");
                Equal("Arc.nwc", lookup.FileOf(wall), "wall");
                Equal("Ducts.nwc", lookup.FileOf(duct), "file two levels down");
                Equal("Pipes.rvt", lookup.FileOf(pipe), "pipe");
                Equal(-1, lookup.ModelOf(loose), "directly in the container");
            });

            Add("overview: the cards behind a cell hold only its clashes", () =>
            {
                List<List<Node>> items;
                FakeModel model = OverviewModel(out items, 2, "a", "s");
                var clashes = new[]
                {
                    new PanelClash<Node> { Id = "1", FirstItem = items[1][0], SecondItem = items[0][0] },
                    new PanelClash<Node> { Id = "2", FirstItem = items[0][0], SecondItem = items[0][1] },
                    new PanelClash<Node> { Id = "3", FirstItem = items[1][0] }
                };
                DisciplineMap map = Disc("a", "ARC");
                var lookup = new ModelLookup<Node>(model);
                Func<DisciplinePick, string> ids = p => string.Join(",", DisciplineCards.Filter(clashes, lookup, map, p).Select(c => c.Id));
                Equal("1", ids(new DisciplinePick("d:ARC", "f:S")), "cell");
                Equal("2", ids(new DisciplinePick("d:ARC", "d:ARC")), "within");
                Equal("1,3", ids(new DisciplinePick("f:S")), "heading");
                Equal("3", ids(new DisciplinePick("f:S", DisciplineColumn.UnknownKey)), "unknown side");
            });

            Add("overview: the test list sorts by outstanding, says what was not run, and filters", () =>
            {
                OverviewView v = View(SmallOverview(), Disc("a", "ARC", "s", "STR", "m", "MEP"));
                Equal("Hard,Soft,Never run", string.Join(",", v.Rows.Select(r => r.Test.Name)), "nothing outstanding: by total, then name");
                Equal("Hard", v.Rows[0].Test.Name, "most outstanding first");
                Equal(3, v.Rows[0].Outstanding, "outstanding");
                Equal(4, v.Rows[0].Total, "total");
                Equal("Not run", v.Rows.Single(r => r.Test.Name == "Never run").Test.Note, "not run");
                v.OutstandingOnly = true;
                v.Update();
                Equal("Hard,Never run", string.Join(",", v.Rows.Select(r => r.Test.Name)), "nothing outstanding is hidden, not run is not");
                v.OutstandingOnly = false;
                v.Text = "so";
                v.Update();
                Equal("Soft", v.Rows.Single().Test.Name, "text filter");
                v.Clear();

                int arc = v.Columns.FindIndex(c => c.Label == "ARC"), mep = v.Columns.FindIndex(c => c.Label == "MEP"),
                    str = v.Columns.FindIndex(c => c.Label == "STR");
                v.Click(str, arc);
                v.Update();
                Equal("ARC \u00D7 STR", v.PickText, "cell, either order");
                Equal(2, v.Rows.Single().Total, "only that pair's numbers");
                Equal(1, v.Rows.Single().Outstanding, "and outstanding");
                v.Click(arc, str);
                True(v.Pick == null, "the same cell again takes it off");
                v.Click(-1, mep);
                v.Update();
                Equal("MEP", v.PickText, "heading");
                Equal("Hard,Soft", string.Join(",", v.Rows.Select(r => r.Test.Name)), "either side is MEP");
                v.Click(arc, mep);
                Equal("MEP", v.PickText, "an empty cell does nothing");
                v.Click(-1, -1);
                Equal("MEP", v.PickText, "nor the corner");
                True(v.Filtered, "filtered");
                v.Clear();
                v.Update();
                True(!v.Filtered && v.Rows.Count == 3, "clear shows all again");
                True(new DisciplinePick("d:A").Matches("d:B", "d:A") && !new DisciplinePick("d:A", "d:A").Matches("d:A", "d:B"), "pick");
            });

            Add("overview: priorities come from the rules, per clash; a test entry wins; chips filter", () =>
            {
                ClashRuleSet rules = OverviewRules(@"{""priorities"":[{""name"":""P1"",""color"":""#FF0000""},{""name"":""P2""}],
                    ""rules"":[{""side_a"":{""categories"":[""Walls""]},""side_b"":{""categories"":[""Walls""]},""priority"":""P2""},
                               {""side_a"":{""categories"":[""Ducts""]},""side_b"":{""categories"":[""Ducts""]},""min_overlap_mm"":10,""priority"":""P1""}],
                    ""tests"":[{""test"":""Soft"",""priority"":""P1""}]}");
                OverviewView v = View(SmallOverview(rules));
                // Items 0 and 2 are walls, 1 and 3 ducts. Hard: w-w (New), d-d (Resolved), w-w (Active), w-d (New).
                Equal("P1,P2,No priority", string.Join(",", v.ByPriority.Select(p => p.Name)), "lines");
                Equal("2,2,1", string.Join(",", v.ByPriority.Select(p => p.Total)), "total by priority");
                Equal("0,2,1", string.Join(",", v.ByPriority.Select(p => p.Open)), "open by priority");
                Equal("2,0,0", string.Join(",", v.ByPriority.Select(p => p.Closed)), "closed by priority");
                Equal("P2", v.Rows.Single(r => r.Test.Name == "Hard").Badge.Name, "badge: the most important outstanding");
                Equal("P1", v.Rows.Single(r => r.Test.Name == "Soft").Badge.Name, "set on the test");
                v.Chips.Add(0);
                v.Update();
                Equal("Hard,Soft", string.Join(",", v.Rows.Select(r => r.Test.Name)), "tests with P1 clashes");
                v.OutstandingOnly = true;
                v.Update();
                Equal(0, v.Rows.Count(r => r.Test.Name != "Never run"), "none outstanding with P1");
            });

            Add("overview: priorities without rules that use them are not shown", () =>
            {
                OverviewData data = SmallOverview(OverviewRules(@"{""priorities"":[{""name"":""P1""}]}"));
                Equal(0, data.Priorities.Count, "nothing can give one");
            });

            Add("overview: a search set that fails to run hides priorities and keeps the counts", () =>
            {
                ClashRuleSet rules = OverviewRules(@"{""priorities"":[{""name"":""P1""}],""rules"":[{""side_a"":{""set"":""X""},""priority"":""P1""}]}");
                List<List<Node>> items;
                FakeModel model = OverviewModel(out items, 2, "a");
                var store = new FakeClashStore { Units = "Meters" };
                Clash(store, store.Test("t1", "Hard"), items[0][0], items[0][1]);
                OverviewData ok = ReadOverview(store, model, rules, new FakeContents { Items = { { "X", new List<Node> { items[0][0].Parent } } } });
                Equal(1, View(ok).ByPriority[0].Total, "set holds the item through its parent");
                OverviewData data = ReadOverview(store, model, rules, new BrokenContents());
                True(data.Problem.Contains("could not be applied") && data.Priorities.Count == 0, "said");
                Equal(1, View(data).All.Total, "counted");
            });

            Add("overview: reading stops and resumes between any two results; a failing test is named", () =>
            {
                List<List<Node>> items;
                FakeModel model = OverviewModel(out items, 2, "a");
                var store = new FakeClashStore { Units = "Meters" };
                ClashTestEntry one = store.Test("t1", "One");
                store.TestList.Add(new ClashTestEntry { Id = "gone", Name = "Gone", Status = "Complete" });
                ClashTestEntry two = store.Test("t2", "Two");
                for (int i = 0; i < 5; i++) { Clash(store, one, items[0][0], items[0][1]); Clash(store, two, items[0][0], items[0][1]); }
                var reader = new OverviewReader<Node>(store, model, new FakeContents(), null);
                int calls = 0;
                while (!reader.Finished) { reader.Read(() => false); calls++; }
                True(calls >= 10, "one step at a time: " + calls);
                Equal(10, reader.ClashesRead, "read");
                Equal(3, reader.TestsDone, "tests");
                Equal("Could not be read", reader.Data.Tests[1].Note, "failed test");
                Equal(10, View(reader.Data).All.Total, "the others are counted");
                var empty = new OverviewReader<Node>(new FakeClashStore { Units = "Meters" }, model, new FakeContents(), null);
                True(empty.Finished && View(empty.Data).Rows.Count == 0, "no tests");
            });

            Add("overview: compact numbers and percentages", () =>
            {
                Equal("0,999,1k,4.9k,4.9k,12k,99.9k,100k,999k,1M,1.2M",
                    string.Join(",", new[] { 0, 999, 1000, 4900, 4999, 12000, 99999, 100400, 999999, 1000000, 1250000 }.Select(OverviewText.Compact)), "compact");
                Equal("4,999", OverviewText.Exact(4999), "exact");
                Equal("1 clash", OverviewText.Clashes(1), "one");
                Equal(",0%,<1%,33%,67%,>99%,100%", string.Join(",", OverviewText.Percent(0, 0), OverviewText.Percent(0, 5),
                    OverviewText.Percent(1, 1000), OverviewText.Percent(1, 3), OverviewText.Percent(2, 3), OverviewText.Percent(999, 1000),
                    OverviewText.Percent(3, 3)), "percent");
            });

            Add("overview: the matrix fits a 280 px panel by scrolling, never by overlapping", () =>
            {
                var wide = new MatrixLayout(3, 340, 300, 1f);
                Equal(72, wide.CellWidth, "cells grow to a limit");
                Equal(0, wide.MaxScrollX, "no scrolling");
                var narrow = new MatrixLayout(12, 264, 150, 1f);
                Equal(44, narrow.CellWidth, "never narrower than readable");
                Equal(72 + 12 * 44 - 264, narrow.MaxScrollX, "scrolls sideways");
                True(narrow.MaxScrollY > 0, "and down");
                int row, column;
                True(narrow.Hit(72 + 1, 22 + 1, 44, 24, out row, out column) && row == 1 && column == 1, "scrolled hit");
                True(narrow.Hit(10, 30, 44, 0, out row, out column) && row == 0 && column == -1, "row heading stays");
                True(narrow.Hit(80, 5, 44, 0, out row, out column) && row == -1 && column == 1, "column heading");
                True(!narrow.Hit(10, 5, 0, 0, out row, out column), "corner");
                Equal(1.0, MatrixLayout.Shade(10, 10), "darkest");
                True(MatrixLayout.Shade(1, 100) < MatrixLayout.Shade(2, 100) && MatrixLayout.Shade(0, 100) == 0, "more is darker");
                Equal(88, new MatrixLayout(12, 264, 100, 2f).CellWidth, "scaled");
            });

            Add("overview: disciplines are stored in their own file, next to the rules, with backup", () =>
            {
                string root = TempDir();
                string modelDir = Path.Combine(root, "model");
                Directory.CreateDirectory(modelDir);
                var places = new ClashRulesPlaces
                {
                    DocumentFile = Path.Combine(modelDir, "Tower.nwf"), PersonalFolder = Path.Combine(root, "personal"), TempFolder = Path.Combine(root, "temp")
                };
                var rulesStore = new ClashRulesStore(places);
                File.WriteAllText(rulesStore.Load().Path, @"{""version"":1,""priorities"":[{""name"":""P1""}],""rules"":[],""tests"":[]}");

                var store = new DisciplineStore(places);
                DisciplineFile file = store.Load();
                Equal(Path.Combine(modelDir, DisciplineStore.FileName), file.Path, "same place");
                True(!file.Exists && file.Problem == null, "none yet");
                store.Save(file, Disc("Tower-A.nwc", "ARC"));
                store.Save(file, Disc("Tower-A.nwc", "ARC", "Tower-S.rvt", " Structure "));
                True(File.Exists(file.Path + ".bak"), "backup");
                DisciplineMap read = store.Load().Map;
                Equal("ARC", read.Of(@"D:\x\tower-a.rvt"), "by name, not extension or case");
                Equal("Structure", read.Of("Tower-S.nwc"), "trimmed");
                Equal("P1", rulesStore.Load().Rules.Priorities.Single().Name, "the rules file is untouched and still read");

                DisciplineFile stale = store.Load();
                File.WriteAllText(stale.Path, @"{""version"":1,""models"":{}}");
                Throws<ClashRulesException>(() => store.Save(stale, Disc("a", "A")));
                File.WriteAllText(stale.Path, "{ nonsense");
                DisciplineFile damaged = store.Load();
                True(damaged.Problem != null && damaged.Map.Names().Count == 0, "damaged: nothing assigned");
                Throws<ClashRulesException>(() => store.Save(damaged, Disc("a", "A")));
                Equal("{ nonsense", File.ReadAllText(damaged.Path), "never overwritten");
                Directory.Delete(root, true);
            });

            Add("overview: 100,000 synthetic results in 120 tests", () =>
            {
                List<List<Node>> items;
                FakeModel model = OverviewModel(out items, 2000, "a", "s", "m", "p", "e", "f", "g", "h");
                var store = new FakeClashStore { Units = "Meters" };
                for (int t = 0; t < 120; t++)
                {
                    ClashTestEntry test = store.Test("t" + t, "Test " + t);
                    for (int i = 0; i < (t < 40 ? 834 : 833); i++)
                    {
                        Clash(store, test, items[t % 8][i % 2000], items[(t + i) % 8][(i * 7) % 2000], ClashStatus.All[i % 5]);
                    }
                }
                ClashRuleSet rules = OverviewRules(@"{""priorities"":[{""name"":""P1""},{""name"":""P2""}],
                    ""rules"":[{""side_a"":{""categories"":[""Walls""]},""priority"":""P1""},{""side_a"":{""categories"":[""Ducts""]},""priority"":""P2""}]}");
                var watch = Stopwatch.StartNew();
                OverviewData data = ReadOverview(store, model, rules);
                long read = watch.ElapsedMilliseconds;
                watch.Restart();
                OverviewView v = View(data, Disc("a", "ARC", "s", "STR"));
                long shown = watch.ElapsedMilliseconds;
                Console.WriteLine("      100,000 results: counted with priorities in " + read + " ms; totals, matrix and list in " + shown + " ms");
                Equal(100000, v.All.Total, "total");
                Equal(100000, v.ByPriority.Sum(p => p.Total), "by priority");
                int sum = 0;
                for (int a = 0; a < v.Columns.Count; a++) { for (int b = a; b < v.Columns.Count; b++) { sum += v.Matrix[a, b]; } }
                Equal(100000, sum, "each clash in one unordered cell");
                Equal(120, v.Rows.Count, "tests");
                True(read < 20000 && shown < 1000, "fast enough");
            });
        }

        private sealed class BrokenContents : ISetContents<Node>
        {
            public IList<SetNode> Tree() { throw new InvalidOperationException("no sets"); }
            public IEnumerable<Node> ItemsOf(SetNode set) { return new Node[0]; }
        }

        private sealed class CountingModel : INavisModel<Node>
        {
            private readonly FakeModel _inner;
            public int Parents;
            public CountingModel(FakeModel inner) { _inner = inner; }
            public IEnumerable<Node> Roots { get { return _inner.Roots; } }
            public IEnumerable<Node> Children(Node item) { return _inner.Children(item); }
            public Node Parent(Node item) { Parents++; return _inner.Parent(item); }
            public Guid InstanceGuid(Node item) { return _inner.InstanceGuid(item); }
            public bool Same(Node a, Node b) { return _inner.Same(a, b); }
            public IList<ModelEntry<Node>> Models { get { return _inner.Models; } }
            public string DisplayName(Node item) { return _inner.DisplayName(item); }
            public string ClassName(Node item) { return _inner.ClassName(item); }
            public IList<PropertyRow> Properties(Node item) { return _inner.Properties(item); }
            public IEnumerable<Node> FindHavingProperty(string category, string property) { return _inner.FindHavingProperty(category, property); }
            public int SelectionCount { get { return 0; } }
            public IEnumerable<Node> Selection { get { return _inner.Selection; } }
            public void Select(IList<Node> items) { _inner.Select(items); }
        }
    }
}
