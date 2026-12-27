using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>Walls (A), Walls (S), Ducts/Fittings (M), Chambers (X); four tests.</summary>
        private static ClashMatrix SmallMatrix()
        {
            var m = new ClashMatrix { Sheet = "M", IsGrid = true };
            foreach (string s in new[] { "Architecture|Walls", "Structure|Walls", "MEP|Ducts/Fittings", "Site|Manholes" })
            {
                m.Elements.Add(new MatrixElement { Discipline = s.Split('|')[0], Name = s.Split('|')[1], Label = s.Replace('|', '-') });
            }
            Action<int, int, MatrixTestType, double?, string> test = (a, b, type, mm, p) =>
                m.Tests.Add(new MatrixTest { A = a, B = b, Type = type, Mm = mm, Priority = p, Name = m.Elements[a].Label + " VS " + m.Elements[b].Label });
            test(1, 0, MatrixTestType.Hard, 25, "A");
            test(2, 0, MatrixTestType.Clearance, null, "B");
            test(2, 1, MatrixTestType.Unknown, null, null);
            test(3, 1, MatrixTestType.Hard, null, "B");
            m.Priorities.Add(new KeyValuePair<string, string>("A", "#CC3322"));
            m.Priorities.Add(new KeyValuePair<string, string>("B", null));
            return m;
        }

        /// <summary>Walls (ARC), Walls (STR), Doors; both walls against the doors, under the same test name.</summary>
        private static ClashMatrix SameLabels()
        {
            var m = new ClashMatrix { Sheet = "M", IsGrid = true };
            foreach (string s in new[] { "ARC|Walls", "STR|Walls", "ARC|Doors" })
            {
                m.Elements.Add(new MatrixElement { Discipline = s.Split('|')[0], Label = s.Split('|')[1], Name = s.Split('|')[1] });
            }
            foreach (int a in new[] { 0, 1 }) { m.Tests.Add(new MatrixTest { A = a, B = 2, Type = MatrixTestType.Hard, Name = "Walls VS Doors" }); }
            return m;
        }

        private static string Both(Dictionary<string, object> made) { return made["testsCreated"] + " " + made["testsChanged"]; }

        private static void RegisterNavisworksMatrix()
        {
            Add("matrix sets: suggestions by the matrix's own rule, then a parameter, then the category per discipline and file", () =>
            {
                ClashMatrix m = SmallMatrix();
                m.Elements[3].Rule = new MatrixSetRule { Category = "Item", Property = "Name", Contains = true, Value = "X06" };
                var files = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>(@"C:\j\T-ARC-01.nwc", "ARC"), new KeyValuePair<string, string>(@"C:\j\T-STR-01.nwc", "Structural"),
                    new KeyValuePair<string, string>(@"C:\j\Other.nwc", null)
                };
                List<MatrixFind> finds = MatrixSuggestions.For(m, null, null, files);
                Equal("Element / Category = Walls, only in files with T-ARC-01", finds[0].Text, "architecture");
                Equal("Element / Category = Walls, only in files with T-STR-01", finds[1].Text, "structure");
                Equal("Element / Category = Duct Accessories or Duct Fittings or Duct Insulations or Duct Linings or Ducts or Flex Ducts", finds[2].Text, "several categories, no file known");
                Equal("Item / Name contains X06", finds[3].Text, "the matrix's own rule");
                Equal("", MatrixSuggestions.For(SmallMatrix(), null, null, files)[3].Text, "nothing to suggest");
                Equal("Data / X_CODE = Structure-Walls", MatrixSuggestions.For(m, "Data", "X_CODE", files)[1].Text, "parameter");
                Equal("(Element/Category equals 'Ducts' AND Item/Source File contains 'a') OR (Element/Category equals 'Ducts' AND Item/Source File contains 'b')",
                    new MatrixFind { Tab = "Element", Property = "Category", Values = { "Ducts" }, Files = { "a", "b" } }.Search().Text, "search");
                Equal(finds[0].Text, MatrixFind.Read(Json.Parse(Json.Serialize(finds[0].ToDictionary()))).Text, "kept as written");
            });

            Add("matrix sets: the matrix's own rule gets no categories added; an incomplete one is replaced", () =>
            {
                ClashMatrix m = SmallMatrix();
                m.Elements[0].Rule = new MatrixSetRule { Category = "Element", Property = "Category", Value = "Basic Walls" };
                m.Elements[1].Rule = new MatrixSetRule { Category = "", Property = "Name", Value = "X06" };
                List<MatrixFind> finds = MatrixSuggestions.For(m, null, null, new List<KeyValuePair<string, string>>());
                Equal("Element / Category = Basic Walls", finds[0].Text, "as written");
                Equal("Element / Category = Walls", finds[1].Text, "no half rule");
            });

            Add("matrix tests: sets, tests and priorities; missing values are asked for; tests that exist stay unless wanted", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    var sets = new FakeSets();
                    var store = new FakeTestStore();
                    var request = new MatrixRequest
                    {
                        Matrix = SmallMatrix(), Folder = "Clash matrix", Counts = new int?[] { 5, 3, 2, 0 },
                        Finds = MatrixSuggestions.For(SmallMatrix(), null, null, new List<KeyValuePair<string, string>>())
                    };
                    request.Finds[3] = new MatrixFind { Tab = "Item", Property = "Name", Values = { "none" } };
                    Equal(3, MatrixTestsOp<Node>.Wanted(request).Count, "a side without items makes no test");
                    True(MatrixTestsOp<Node>.Missing(request).Contains("tolerance"), "asked");
                    request.HardMm = 10;
                    True(MatrixTestsOp<Node>.Missing(request).Contains("clearance"), "asked");
                    request.ClearanceMm = 50;
                    Func<Dictionary<string, object>> run = () => RunTestOp(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));

                    Dictionary<string, object> result = run();
                    Equal("3 3 0", result["sets"] + " " + result["testsCreated"] + " " + result["testsChanged"], "made");
                    Equal("Architecture-Walls,Structure-Walls,MEP-Ducts-Fittings", string.Join(",", sets.Tree()[0].Children.Select(n => n.Name)), "no slash in a set name");
                    Equal("Structure-Walls VS Architecture-Walls Hard 0.025 1 0; MEP-Ducts/Fittings VS Architecture-Walls Clearance 0.05 2 0; MEP-Ducts/Fittings VS Structure-Walls Hard 0.01 2 1",
                        string.Join("; ", store.Saved.Select(t => t.Name + " " + t.Type + " " + t.Tolerance.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + t.A.Set.IndexPath.Last() + " " + t.B.Set.IndexPath.Last())), "tests, metres, linked to their sets");
                    ClashRuleSet saved = rules.Load().Rules;
                    Equal("A #CC3322,B ", string.Join(",", saved.Priorities.Select(p => p.Name + " " + p.Color)), "priorities in order");
                    Equal("A,B", string.Join(",", saved.Tests.Select(t => t.Priority)), "one entry per test with a priority");

                    store.Saved.Clear();
                    request.PriorityInName = true;
                    Equal(2, run()["testsCreated"], "other names: new tests, the one without a priority exists");
                    Equal("A_Structure-Walls_VS_Architecture-Walls", store.Saved[0].Name, "priority in the name");
                    store.Saved.Clear();
                    Equal(0, store.Saved.Count, "clean");
                    Dictionary<string, object> again = run();
                    Equal(false, again["applied"], "nothing left to do");
                    request.UpdateExisting = true;
                    request.HardMm = 5;
                    Equal("0 3", run()["testsCreated"] + " " + store.Saved.Count, "changed instead");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix sets: an element keeps its set name when another of the same label is not used", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    ClashMatrix m = SameLabels();
                    var sets = new FakeSets();
                    var request = new MatrixRequest
                    {
                        Matrix = m, Folder = "M", HardMm = 10, Counts = new int?[] { 0, 5, 5 },
                        Finds = m.Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Discipline } }).ToList()
                    };
                    RunTestOp(new FakeTestStore(), new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));
                    Equal("Walls (2),Doors", string.Join(",", sets.Tree()[0].Children.Select(n => n.Name)), "the first Walls keeps the plain name");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix tests: two tests of one name get their own names and priorities, and can be changed later", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    ClashMatrix m = SameLabels();
                    m.Tests[0].Priority = "A";
                    m.Tests[1].Priority = "B";
                    var store = new FakeTestStore();
                    var request = new MatrixRequest
                    {
                        Matrix = m, Folder = "M", HardMm = 10, Counts = new int?[] { 5, 5, 5 },
                        Finds = m.Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Discipline } }).ToList()
                    };
                    var sets = new FakeSets();
                    RunTestOp(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));
                    Equal("Walls VS Doors,Walls VS Doors (2)", string.Join(",", store.Saved.Select(t => t.Name)), "names");
                    Equal("A,B", string.Join(",", rules.Load().Rules.Tests.Select(t => t.Priority)), "priorities");
                    request.UpdateExisting = true;
                    Equal("0 2", Both(RunTestOp(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false))), "created, changed");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix tests: priorities the rules file cannot hold are not saved", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    ClashMatrix m = SmallMatrix();
                    for (int i = 0; i <= ClashRuleSet.MaxPriorities; i++) { m.Priorities.Add(new KeyValuePair<string, string>("P" + i, null)); }
                    var request = new MatrixRequest
                    {
                        Matrix = m, Folder = "M", HardMm = 10, ClearanceMm = 10, OnlyFilled = false, Counts = new int?[4],
                        Finds = m.Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Label } }).ToList()
                    };
                    Dictionary<string, object> result = RunTestOp(new FakeTestStore(), new MatrixTestsOp<Node>(request, new FakeSets(), rules), A("dry_run", false));
                    True(((string)result["prioritiesProblem"]).Contains("priorities"), "told");
                    True(!rules.Load().Exists, "nothing written");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix tests: the confirmation says which sets are replaced and which tests stay", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    var sets = new FakeSets();
                    var store = new FakeTestStore();
                    var request = new MatrixRequest
                    {
                        Matrix = SmallMatrix(), Folder = "M", HardMm = 10, ClearanceMm = 10, OnlyFilled = false, Counts = new int?[4],
                        Finds = SmallMatrix().Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Label } }).ToList()
                    };
                    Func<string> effect = () => MatrixTestsOp<Node>.Effect(new MatrixTestsOp<Node>(request, sets, rules).BuildPlan(store, A()));
                    True(effect().Contains("4 clash test(s) are created") && !effect().Contains("replaced"), effect());
                    RunTestOp(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));
                    True(effect() == null, "nothing left to do");
                    request.UpdateExisting = true;
                    True(effect().Contains("4 set(s) of these names exist already and are replaced"), effect());
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix window: elements with the same label are remembered apart", () =>
            {
                var m = new ClashMatrix();
                foreach (string s in new[] { "ARC|Walls", "STR|Walls", "STR|Walls", "ARC|Doors" })
                {
                    m.Elements.Add(new MatrixElement { Discipline = s.Split('|')[0], Label = s.Split('|')[1], Name = s.Split('|')[1] });
                }
                Equal("ARC|Walls,STR|Walls,STR|Walls#2,Doors", string.Join(",", Enumerable.Range(0, 4).Select(i => MatrixMemory.Key(m, i))), "keys");
            });

            Add("matrix window: what was chosen is remembered per project", () =>
            {
                string root = TempDir();
                try
                {
                    Directory.CreateDirectory(Path.Combine(root, "model"));
                    var places = new ClashRulesPlaces { DocumentFile = Path.Combine(root, "model", "T.nwf"), DocumentTitle = "T", PersonalFolder = Path.Combine(root, "p"), TempFolder = Path.Combine(root, "t") };
                    MatrixMemory m = MatrixMemory.Load(places);
                    Equal("Clash matrix", m.Folder, "first time");
                    m.File = @"C:\x\m.xlsx"; m.Sheet = "Grid"; m.IsGrid = true; m.HardMm = 12.5; m.PriorityInName = true;
                    m.Finds["SX-11 / a"] = new MatrixFind { Tab = "Element", Property = "Category", Values = { "Walls" } };
                    Equal(null, m.Save(places), "saved");
                    m = MatrixMemory.Load(places);
                    Equal(@"C:\x\m.xlsx Grid True 12.5  True", m.File + " " + m.Sheet + " " + m.IsGrid + " " + m.HardMm.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + m.ClearanceMm + " " + m.PriorityInName, "read");
                    Equal("Element / Category = Walls", m.Finds["sx-11 / a"].Text, "finds");
                    Equal(null, m.Save(places), "saved over");
                }
                finally { Directory.Delete(root, true); }
            });
        }
    }
}
