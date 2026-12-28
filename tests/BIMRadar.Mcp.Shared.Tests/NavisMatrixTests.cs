using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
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

        /// <summary>SmallMatrix with the first test's sides the other way round for Ducts.</summary>
        private static ClashMatrix Swapped()
        {
            ClashMatrix m = Coded();
            m.Tests.Clear();
            m.Tests.Add(new MatrixTest { A = 0, B = 2, Type = MatrixTestType.Hard, Name = "t" });
            return m;
        }

        private static string Both(Dictionary<string, object> made) { return made["testsCreated"] + " " + made["testsChanged"]; }

        /// <summary>"file.nwc|discipline|source file|tab of the parameter X_CODE", empty parts for none.</summary>
        private static List<MatrixModel> Loaded(params string[] models)
        {
            return models.Select(s =>
            {
                string[] p = (s + "|||").Split('|');
                var m = new MatrixModel { File = p[0], Discipline = p[1].Length == 0 ? null : p[1], SourceFile = p[2].Length == 0 ? null : p[2] };
                if (p[3].Length > 0) { m.Tabs["X_CODE"] = p[3]; }
                return m;
            }).ToList();
        }

        /// <summary>SmallMatrix with X_CODE as its parameter.</summary>
        private static ClashMatrix Coded()
        {
            ClashMatrix m = SmallMatrix();
            m.Parameters.Add("X_CODE");
            return m;
        }

        /// <summary>Tests with their settings, links and results.</summary>
        private sealed class MatrixStore : IClashTestStore<Node>, IClashTestStates, IClashTestRemover
        {
            public readonly FakeClashStore Inner = new FakeClashStore { Units = "Meters" };
            public readonly List<ClashTestState> Tests = new List<ClashTestState>();
            public readonly List<ClashTestSpec<Node>> Saved = new List<ClashTestSpec<Node>>();
            public bool LinksUnreadable;
            /// <summary>Replacing a set loses the links to it.</summary>
            public ReadableSets UnlinkOnReplace;

            public void Add(string name, string type, double tolerance, string a, string b)
            {
                Tests.Add(new ClashTestState
                {
                    Test = Inner.Test("t" + (Tests.Count + 1), name), Settings = new ClashTestSettings { Type = type, Tolerance = tolerance },
                    A = new List<string> { a }, B = new List<string> { b }
                });
            }

            public IList<ClashTestState> States()
            {
                if (UnlinkOnReplace != null && UnlinkOnReplace.Calls.Count > 0)
                {
                    foreach (string call in UnlinkOnReplace.Calls)
                    {
                        foreach (ClashTestState s in Tests) { s.A.Remove(call.Substring(5)); s.B.Remove(call.Substring(5)); }
                    }
                    UnlinkOnReplace = null;
                }
                return Tests.Select(s => new ClashTestState
                {
                    Test = s.Test, Settings = s.Settings, SidesKnown = !LinksUnreadable,
                    A = LinksUnreadable ? new List<string>() : s.A.ToList(), B = LinksUnreadable ? new List<string>() : s.B.ToList()
                }).ToList();
            }

            public string Units { get { return Inner.Units; } }
            IList<ClashTestEntry> IClashStore<Node>.Tests() { return Inner.Tests(); }
            public IEnumerable<ClashResultEntry> Results(ClashTestEntry t) { return Inner.Results(t); }
            public ClashDetails<Node> Details(ClashResultEntry r) { return Inner.Details(r); }
            public IList<ClashComment> Comments(ClashResultEntry r) { return Inner.Comments(r); }
            public string GridName(ClashResultEntry r) { return null; }
            public void SetStatus(ClashResultEntry r, string s) { }
            public void Assign(ClashResultEntry r, string s) { }
            public void AddComment(ClashResultEntry r, string s) { }
            public void MoveIntoGroup(ClashTestEntry t, string g, IList<ClashResultEntry> r) { }
            public void RunTest(ClashTestEntry test) { }
            public ClashTestSettings Settings(ClashTestEntry t) { return Tests.First(s => s.Test == t).Settings; }
            public readonly List<string> Deleted = new List<string>();

            public void DeleteTest(string id)
            {
                Deleted.Add(id);
                Tests.RemoveAll(s => s.Test.Id == id);
                Inner.TestList.RemoveAll(t => t.Id == id);
            }

            public void SaveTest(ClashTestSpec<Node> spec)
            {
                Saved.Add(spec);
                if (spec.ExistingId == null) { Add(spec.Name, spec.Type, spec.Tolerance.Value, spec.A.Set.Path, spec.B.Set.Path); return; }
                ClashTestState at = Tests.First(s => s.Test.Id == spec.ExistingId);
                at.Test.Name = spec.Name;
                if (spec.Type != null) { at.Settings.Type = spec.Type; }
                if (spec.Tolerance.HasValue) { at.Settings.Tolerance = spec.Tolerance.Value; }
                if (spec.A.Set != null) { at.A = new List<string> { spec.A.Set.Path }; }
                if (spec.B.Set != null) { at.B = new List<string> { spec.B.Set.Path }; }
            }
        }

        private sealed class ReadableSets : ISetStore<Node>, ISetSearches
        {
            private readonly FakeSets _inner = new FakeSets();
            public bool Unreadable;
            public List<string> Calls { get { return _inner.Calls; } }
            public IList<SetNode> Tree() { return _inner.Tree(); }
            public int CountMatches(SearchSpec spec) { return _inner.CountMatches(spec); }
            public int CountSet(SetNode set) { return _inner.CountSet(set); }
            public void SaveSearchSet(IList<string> folder, string name, SearchSpec spec) { _inner.SaveSearchSet(folder, name, spec); }
            public void SaveSelectionSet(IList<string> folder, string name, IList<Node> items) { _inner.SaveSelectionSet(folder, name, items); }
            public void Delete(SetNode node) { _inner.Delete(node); }
            public SearchSpec SearchOf(SetNode set) { return Unreadable ? null : set.IndexPath.Aggregate(_inner.Root, (s, i) => s.Kids[i]).Spec; }
        }

        private static Dictionary<string, object> RunMatrix(MatrixStore store, MatrixTestsOp<Node> op, Dictionary<string, object> args)
        {
            var runner = new WriteRunner<IClashTestStore<Node>>(() => McpSettings.AllOn(null), new NoAudit(), new Answer { Yes = true }, () => "u");
            var steps = new List<WriteStep<IClashTestStore<Node>>>
            {
                new WriteStep<IClashTestStore<Node>> { Op = op, Arguments = WriteRunner<IClashTestStore<Node>>.WithoutDryRun(args) }
            };
            Dictionary<string, object> result = ClashTestOp<Node>.Tidied(runner.Execute(store, new FakeUndo(), "doc", op.Name, args, op.ActionTitle, steps));
            // As the window does after it.
            RequestOf(op).Made = op.Made;
            return result;
        }

        private static MatrixRequest RequestOf(MatrixTestsOp<Node> op)
        {
            return (MatrixRequest)typeof(MatrixTestsOp<Node>).GetField("_request", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(op);
        }

        private sealed class Project
        {
            public string Root;
            public ClashRulesStore Rules;
            public ClashMatrix Matrix;
            public MatrixRequest Request;
            public readonly ReadableSets Sets = new ReadableSets();
            public readonly MatrixStore Store = new MatrixStore();

            public Plan Plan() { return new MatrixTestsOp<Node>(Request, Sets, Rules).BuildPlan(Store, A()); }
            public Dictionary<string, object> Run() { return RunMatrix(Store, new MatrixTestsOp<Node>(Request, Sets, Rules), A("dry_run", false)); }
            public void Forget() { Store.Saved.Clear(); Sets.Calls.Clear(); }

            /// <summary>"new changed renamed unchanged removed".</summary>
            public string Numbers(Plan plan)
            {
                MatrixChanges c = MatrixTestsOp<Node>.Changes(plan);
                return c.NewCount + " " + c.ChangedCount + " " + c.RenamedCount + " " + c.UnchangedCount + " " + c.Removed.Count;
            }
        }

        /// <summary>SmallMatrix with a tolerance for every test and one search per element.</summary>
        private static void Revision(Action<Project> test)
        {
            var x = new Project();
            x.Rules = RulesStore(out x.Root);
            try
            {
                x.Matrix = SmallMatrix();
                x.Request = new MatrixRequest
                {
                    Matrix = x.Matrix, Folder = "M", HardMm = 10, ClearanceMm = 50, UpdateExisting = true, Counts = new int?[] { 1, 1, 1, 1 },
                    Finds = x.Matrix.Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Label } }).ToList()
                };
                test(x);
            }
            finally { Directory.Delete(x.Root, true); }
        }

        /// <summary>One OR group per text, one condition per word.</summary>
        private static SearchSpec Search(params string[] groups)
        {
            var spec = new SearchSpec();
            foreach (string g in groups) { spec.Groups.Add(g.Split(' ').Select(v => new ConditionSpec { Category = "c", Property = "p", Op = ConditionOp.EqualTo, Value = v }).ToList()); }
            return spec;
        }

        private static List<MatrixOldTest> OldTests(Project x)
        {
            var op = new MatrixTestsOp<Node>(x.Request, x.Sets, x.Rules);
            return op.Old(op.Compare(x.Store));
        }

        private sealed class Asked : IConfirm
        {
            public bool Yes = true;
            public readonly List<string> Questions = new List<string>();
            public bool Confirm(string title, string message) { Questions.Add(message); return Yes; }
        }

        private static Dictionary<string, object> DeleteOld(Project x, IList<MatrixOldTest> picked, IConfirm confirm, McpSettings settings = null, DeleteOldTestsOp<Node> op = null)
        {
            op = op ?? new DeleteOldTestsOp<Node>(x.Request, picked, x.Sets, x.Rules);
            var arguments = A("dry_run", false);
            return new WriteRunner<IClashTestStore<Node>>(() => settings ?? McpSettings.AllOn(null), new NoAudit(), confirm, () => "u").Execute(x.Store, new FakeUndo(), "doc", op.Name, arguments,
                op.ActionTitle, new List<WriteStep<IClashTestStore<Node>>> { new WriteStep<IClashTestStore<Node>> { Op = op, Arguments = WriteRunner<IClashTestStore<Node>>.WithoutDryRun(arguments) } });
        }

        private static string Names(IEnumerable<MatrixOldTest> tests) { return string.Join(",", tests.Select(t => t.Name)); }

        private static void RegisterNavisworksMatrix()
        {
            Add("matrix find: all models have the parameter: the code alone, by tab, without a file limit", () =>
            {
                MatrixFind walls = MatrixSuggestions.For(Coded(), Loaded("T-ARC.nwc|ARC|T-ARC.rvt|Revit Type", "T-STR.nwc|STR|T-STR.rvt|Element", "T-MEP.nwc|MEP||Element"))[0];
                Equal("(Revit Type/X_CODE equals 'Architecture-Walls') OR (Element/X_CODE equals 'Architecture-Walls')", walls.Search().Text, "types in one, elements in another");
                Equal("code in 3 models", walls.How(new[] { 0, 1, 2 }), "shown");
                Equal("nothing found by code or category", walls.How(new int[0]), "none");
            });

            Add("matrix find: some models have the parameter: code there, category only in the others of the discipline", () =>
            {
                List<MatrixModel> models = Loaded("T-ARC-1.nwc|ARC||Element", "T-ARC-2.nwc|ARC||", "T-STR.nwc|STR||");
                List<MatrixFind> finds = MatrixSuggestions.For(Coded(), models);
                Equal("(Element/X_CODE equals 'Architecture-Walls') OR (Element/Category equals 'Walls' AND Item/Source File contains 'T-ARC-2')", finds[0].Search().Text, "walls");
                Equal("code in 1 model, category in 1", finds[0].How(new[] { 0, 1 }), "shown");
                Equal("category in 1 model", finds[0].How(new[] { 1 }), "a model with the parameter but without this code is fine");
                Equal("(Element/X_CODE equals 'Structure-Walls') OR (Element/Category equals 'Walls' AND Item/Source File contains 'T-STR')", finds[1].Search().Text, "structure");
                Equal("Element/X_CODE equals 'Site-Manholes'", finds[3].Search().Text, "no category for it: the code alone");
                models[1].Tabs["X_CODE"] = "Element";
                Equal("Element/X_CODE equals 'Architecture-Walls'", finds[0].Search().Text, "no model of the discipline without it: no category");
            });

            Add("matrix find: no model has the parameter: category and discipline files as before", () =>
            {
                List<MatrixFind> finds = MatrixSuggestions.For(Coded(), Loaded("T-ARC.nwc|ARC||", "T-STR.nwc|STR||"));
                Equal("Element/Category equals 'Walls' AND Item/Source File contains 'T-ARC'", finds[0].Search().Text, "walls");
                True(!finds[3].Usable && finds[3].Search().Groups.Count == 0, "nothing to search for is never a search for everything");
                Equal("choose a category - double-click", finds[3].How(null), "shown");
                var coded = new MatrixFind { Parameter = "X_CODE", Code = "c", Models = Loaded("a.nwc") };
                True(!coded.Usable, "a parameter no model has");
                Equal("choose a category - double-click", coded.How(null), "told");
            });

            Add("matrix find: the file limit matches the Source File of the elements when it is another name", () =>
            {
                List<MatrixFind> finds = MatrixSuggestions.For(Coded(), Loaded("Tower.nwc|ARC|Design.rvt|", "Tower-2.nwc|ARC|Tower-2.rvt|Element"));
                Equal("(Element/X_CODE equals 'Architecture-Walls') OR (Element/Category equals 'Walls' AND Item/Source File equals 'Design.rvt')", finds[0].Search().Text,
                    "'Tower' also fits the model with the parameter, so the whole name");
                finds = MatrixSuggestions.For(Coded(), Loaded("A.nwc|ARC|Design.rvt|", "B.nwc|STR||"));
                Equal("(Element/Category equals 'Walls' AND Item/Source File contains 'A') OR (Element/Category equals 'Walls' AND Item/Source File equals 'Design.rvt')",
                    finds[0].Search().Text, "both names");
                finds = MatrixSuggestions.For(Coded(), Loaded("T.nwc|||", "T-2.nwc|||Element"));
                True(finds[0].Search().Text.EndsWith("(Element/Category equals 'Walls' AND Item/Source File equals 'T.nwc') OR (Element/Category equals 'Walls' AND Item/Source File equals 'T.rvt')"), finds[0].Search().Text);
            });

            Add("matrix find: usable exactly when the search has a condition", () =>
            {
                string[] models = { "a.nwc|ARC||Element", "a-2.nwc|ARC||", "s.nwc|STR||", "s2.nwc|STR|a.rvt|Element" };
                for (int mask = 0; mask < 16; mask++)
                {
                    List<MatrixModel> loaded = Loaded(models.Where((s, i) => (mask & 1 << i) != 0).ToArray());
                    foreach (MatrixFind f in MatrixSuggestions.For(Coded(), loaded))
                    {
                        foreach (string limit in new[] { null, "a", "s", "none" })
                        {
                            MatrixFind copy = f.Copy();
                            if (limit != null) { copy.CodeFiles = new List<string> { limit }; }
                            Equal(copy.Search().Groups.Count > 0, copy.Usable, mask + " " + limit + " " + copy.Text);
                        }
                    }
                }
            });

            Add("matrix find: a discipline without a model is named", () =>
            {
                Equal("MEP,Site", string.Join(",", MatrixSuggestions.WithoutModel(Coded(), Loaded("a.nwc|ARC", "s.nwc|STR"))), "unset");
                Equal(0, MatrixSuggestions.WithoutModel(Coded(), Loaded("a.nwc")).Count, "one model: no limit anyway");
            });

            Add("matrix window: choices of the first version still load, and get the code or the category added", () =>
            {
                ClashMatrix m = Coded();
                List<MatrixFind> fresh = MatrixSuggestions.For(m, Loaded("T-ARC.nwc|ARC||Element", "T-ARC-2.nwc|ARC||"));
                Func<string, MatrixFind> old = json => MatrixSuggestions.Remembered(MatrixFind.Read(Json.Parse(json)), fresh[0], m.Elements[0]);
                Equal("(Element/X_CODE equals 'Architecture-Walls') OR (Element/Category equals 'Basic Walls' AND Item/Source File contains 'T-ARC-2')",
                    old("{\"tab\":\"Element\",\"property\":\"Category\",\"contains\":false,\"values\":[\"Basic Walls\"],\"files\":[]}").Search().Text, "category");
                Equal("(Element/X_CODE equals 'Architecture-Walls') OR (Element/Category equals 'Walls' AND Item/Source File contains 'T-ARC-2')",
                    old("{\"tab\":\"Element\",\"property\":\"X_CODE\",\"contains\":false,\"values\":[\"Architecture-Walls\"],\"files\":[]}").Search().Text, "parameter");
                Equal("Item / Name contains X", old("{\"tab\":\"Item\",\"property\":\"Name\",\"contains\":true,\"values\":[\"X\"],\"files\":[]}").Text, "another rule stays");
                Equal(fresh[0].Text, old("{}").Text, "nothing saved");
                MatrixFind only = fresh[0].Copy();
                only.Parameter = null;
                only.RuleOnly = true;
                Equal("Element / Category = Walls, only in files with T-ARC or T-ARC-2", old(Json.Serialize(only.ToDictionary())).Text, "'the rule only' is kept");
                MatrixFind code = fresh[0].Copy();
                code.CodeFiles.Add("T-ARC");
                MatrixFind back = old(Json.Serialize(code.ToDictionary()));
                Equal(code.Text + " " + code.Search().Text, back.Text + " " + back.Search().Text, "kept as written");
            });

            Add("matrix probe: one search per step, source file and tab per model", () =>
            {
                var models = Loaded("a.nwc", "b.nwc", "c.nwc");
                var tabs = new[] { "Revit Type", "Element", null };
                var searches = new List<string>();
                var probe = new MatrixProbe<int>(models, new[] { "X_CODE" }, new[] { "Element", "Revit Type" }, (model, tab, property) =>
                {
                    searches.Add(model + " " + tab + "/" + property);
                    return property == "Category" || tab == tabs[model] ? new[] { model } : new int[0];
                }, i => new List<PropertyRow> { new PropertyRow("Item", "Source File", i + ".rvt", false) });
                int before = 0;
                while (true)
                {
                    bool more = probe.Step();
                    Equal(++before, searches.Count, "one search");
                    if (!more) { break; }
                }
                Equal("0 Element/Category,0 Element/X_CODE,0 Revit Type/X_CODE,1 Element/Category,1 Element/X_CODE,2 Element/Category,2 Element/X_CODE,2 Revit Type/X_CODE", string.Join(",", searches), "stops at the tab found");
                Equal("Revit Type,Element,", string.Join(",", models.Select(x => x.Tabs.ContainsKey("x_code") ? x.Tabs["x_code"] : "")), "tabs");
                Equal("0.rvt,1.rvt,2.rvt", string.Join(",", models.Select(x => x.SourceFile)), "source files");
                True(!probe.Step() && probe.Done == 3, "done");
                var seen = Loaded("d.nwc");
                var other = new MatrixProbe<int>(seen, new[] { "X_CODE" }, new[] { "Element" }, (model, tab, property) => new[] { 1 },
                    i => new List<PropertyRow> { new PropertyRow("Own Tab", "X_CODE", "c", false) });
                True(!other.Step() && seen[0].Tabs["X_CODE"] == "Own Tab", "a tab seen on an element needs no more searches");
            });

            Add("matrix sets: suggestions by the matrix's own rule, then a parameter, then the category per discipline and file", () =>
            {
                ClashMatrix m = SmallMatrix();
                m.Elements[3].Rule = new MatrixSetRule { Category = "Item", Property = "Name", Contains = true, Value = "X06" };
                List<MatrixModel> files = Loaded(@"C:\j\T-ARC-01.nwc|ARC", @"C:\j\T-STR-01.nwc|Structural", @"C:\j\Other.nwc");
                List<MatrixFind> finds = MatrixSuggestions.For(m, files);
                Equal("Element / Category = Walls, only in files with T-ARC-01", finds[0].Text, "architecture");
                Equal("Element / Category = Walls, only in files with T-STR-01", finds[1].Text, "structure");
                Equal("Element / Category = Duct Accessories or Duct Fittings or Duct Insulations or Duct Linings or Ducts or Flex Ducts", finds[2].Text, "several categories, no file known");
                Equal("Item / Name contains X06", finds[3].Text, "the matrix's own rule");
                Equal("", MatrixSuggestions.For(SmallMatrix(), files)[3].Text, "nothing to suggest");
                m.Parameters.Add("X_CODE");
                Equal("X_CODE = Structure-Walls; in models without X_CODE: Element / Category = Walls, only in files with T-STR-01",
                    MatrixSuggestions.For(m, Loaded(@"C:\j\T-STR-01.nwc|Structural||Data", @"C:\j\Other.nwc"))[1].Text, "parameter");
                Equal("(Element/Category equals 'Ducts' AND Item/Source File contains 'a') OR (Element/Category equals 'Ducts' AND Item/Source File contains 'b')",
                    new MatrixFind { Tab = "Element", Property = "Category", Values = { "Ducts" }, Files = { "a", "b" } }.Search().Text, "search");
                Equal(finds[0].Text, MatrixFind.Read(Json.Parse(Json.Serialize(finds[0].ToDictionary()))).Text, "kept as written");
            });

            Add("matrix sets: the matrix's own rule gets no categories added; an incomplete one is replaced", () =>
            {
                ClashMatrix m = SmallMatrix();
                m.Elements[0].Rule = new MatrixSetRule { Category = "Element", Property = "Category", Value = "Basic Walls" };
                m.Elements[1].Rule = new MatrixSetRule { Category = "", Property = "Name", Value = "X06" };
                List<MatrixFind> finds = MatrixSuggestions.For(m, Loaded());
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
                    var store = new MatrixStore();
                    var request = new MatrixRequest
                    {
                        Matrix = SmallMatrix(), Folder = "Clash matrix", OnlyFilled = true, Counts = new int?[] { 5, 3, 2, 0 },
                        Finds = MatrixSuggestions.For(SmallMatrix(), Loaded())
                    };
                    request.Finds[3] = new MatrixFind { Tab = "Item", Property = "Name", Values = { "none" } };
                    Equal(3, MatrixTestsOp<Node>.Wanted(request).Count, "a side without items makes no test");
                    True(MatrixTestsOp<Node>.Missing(request).Contains("tolerance"), "asked");
                    request.HardMm = 10;
                    True(MatrixTestsOp<Node>.Missing(request).Contains("clearance"), "asked");
                    request.ClearanceMm = 50;
                    Func<Dictionary<string, object>> run = () => RunMatrix(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));

                    // Left by an earlier project in the same folder: it goes.
                    ClashRulesFile file = rules.Load();
                    file.Rules.Priorities.Add(new ClashPriority { Name = "First order" });
                    file.Rules.Tests.Add(new ClashTestOverride { Test = "Other project", Priority = "First order" });
                    rules.Save(rules.Load(), file.Rules);

                    Dictionary<string, object> result = run();
                    Equal("3 3 0", result["sets"] + " " + result["testsCreated"] + " " + result["testsChanged"], "made");
                    Equal("Architecture-Walls,Structure-Walls,MEP-Ducts-Fittings", string.Join(",", sets.Tree()[0].Children.Select(n => n.Name)), "no slash in a set name");
                    Equal("Structure-Walls VS Architecture-Walls Hard 0.025 1 0; MEP-Ducts/Fittings VS Architecture-Walls Clearance 0.05 2 0; MEP-Ducts/Fittings VS Structure-Walls Hard 0.01 2 1",
                        string.Join("; ", store.Saved.Select(t => t.Name + " " + t.Type + " " + t.Tolerance.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + t.A.Set.IndexPath.Last() + " " + t.B.Set.IndexPath.Last())), "tests, metres, linked to their sets");
                    ClashRuleSet saved = rules.Load().Rules;
                    Equal("A #CC3322,B ", string.Join(",", saved.Priorities.Select(p => p.Name + " " + p.Color)), "priorities in order");
                    Equal("A,B", string.Join(",", saved.Tests.Select(t => t.Priority)), "one entry per test with a priority");

                    store.Saved.Clear();
                    Equal(false, run()["applied"], "nothing left to do");
                    request.UpdateExisting = false;
                    request.HardMm = 5;
                    Equal(false, run()["applied"], "existing tests stay");
                    request.UpdateExisting = true;
                    Equal("0 0", Both(run()), "a test without a distance in the matrix keeps its tolerance");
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
                        Matrix = m, Folder = "M", OnlyFilled = true, HardMm = 10, Counts = new int?[] { 0, 5, 5 },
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
                    var store = new MatrixStore();
                    var request = new MatrixRequest
                    {
                        Matrix = m, Folder = "M", HardMm = 10, Counts = new int?[] { 5, 5, 5 },
                        Finds = m.Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Discipline } }).ToList()
                    };
                    var sets = new FakeSets();
                    RunMatrix(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));
                    Equal("Walls VS Doors,Walls VS Doors (2)", string.Join(",", store.Saved.Select(t => t.Name)), "names");
                    Equal("A,B", string.Join(",", rules.Load().Rules.Tests.Select(t => t.Priority)), "priorities");
                    request.UpdateExisting = true;
                    request.HardMm = 20;
                    Equal("0 0", Both(RunMatrix(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false))), "no distance in the matrix: kept");
                    m.Tests[0].Mm = 20;
                    m.Tests[1].Mm = 20;
                    Equal("0 2", Both(RunMatrix(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false))), "created, changed");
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
                    var sets = new ReadableSets();
                    var store = new MatrixStore();
                    var request = new MatrixRequest
                    {
                        Matrix = SmallMatrix(), Folder = "M", HardMm = 10, ClearanceMm = 10, OnlyFilled = false, Counts = new int?[4],
                        Finds = SmallMatrix().Elements.Select(e => new MatrixFind { Tab = "Item", Property = "Name", Values = { e.Label } }).ToList()
                    };
                    Func<string> effect = () => MatrixTestsOp<Node>.Effect(new MatrixTestsOp<Node>(request, sets, rules).BuildPlan(store, A()));
                    True(effect().Contains("4 clash test(s) are created") && !effect().Contains("replaced"), effect());
                    RunMatrix(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));
                    True(effect() == null, "nothing left to do");
                    request.UpdateExisting = true;
                    True(effect() == null, "the same matrix: no set is replaced");
                    foreach (MatrixFind f in request.Finds) { f.Values[0] += " 2"; }
                    True(effect().Contains("4 set(s) of these names exist already and are replaced"), effect());
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix revision: first load, then the same matrix again writes nothing", () => Revision(x =>
            {
                Dictionary<string, object> first = x.Run();
                Equal("4 4 0", first["sets"] + " " + first["testsCreated"] + " " + first["testsChanged"], "first");
                Equal("t1:Structure-Walls:Architecture-Walls:A", x.Request.Made[0].Id + ":" + x.Request.Made[0].A.Replace('/', '.') + ":" + x.Request.Made[0].B + ":" + x.Request.Made[0].Priority, "remembered");
                x.Forget();
                string rulesBefore = File.ReadAllText(x.Rules.Load().Path);
                int changes = ClashRulesStore.Changes;
                Plan plan = x.Plan();
                Equal("0 0 0 4 0", x.Numbers(plan), "new changed renamed unchanged removed");
                True(MatrixTestsOp<Node>.Effect(plan) == null && plan.ChangeCount == 0, "nothing to do");
                Equal(false, x.Run()["applied"], "not applied");
                Equal("0 0", x.Store.Saved.Count + " " + x.Sets.Calls.Count, "no test and no set written");
                True(ClashRulesStore.Changes == changes && File.ReadAllText(x.Rules.Load().Path) == rulesBefore, "rules file untouched");
            }));

            Add("matrix revision: changed tolerance and type change only those, and only what differs", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                x.Matrix.Tests[0].Mm = 25.004;
                Equal("0 0 0 4 0", x.Numbers(x.Plan()), "rounding is no change");
                x.Matrix.Tests[0].Mm = 30;
                x.Matrix.Tests[1].Type = MatrixTestType.HardConservative;
                Plan plan = x.Plan();
                Equal("0 2 0 2 0", x.Numbers(plan), "numbers");
                True(MatrixTestsOp<Node>.Changes(plan).Summary.Contains("type 1, tolerance 2"), MatrixTestsOp<Node>.Changes(plan).Summary);
                True(!MatrixTestsOp<Node>.Effect(plan).Contains("review work"), "no results: nothing to say");
                Equal("0 2", Both(x.Run()), "written");
                Equal("t1 null 0.03 keep; t2 HardConservative 0.01 keep", string.Join("; ", x.Store.Saved.Select(t => t.ExistingId + " " + (t.Type ?? "null") + " "
                    + t.Tolerance.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + (t.A.Set == null && t.B.Set == null ? "keep" : "sides"))), "only what differs");
                Equal(0, x.Sets.Calls.Count, "unchanged sets are not replaced");
            }));

            Add("matrix revision: a renamed test is found by its two elements, either way round, and keeps its priority", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                MatrixTest t = x.Matrix.Tests[0];
                t.Name = "Walls new name";
                int a = t.A; t.A = t.B; t.B = a;
                ClashRulesFile file = x.Rules.Load();
                ClashRuleSet rules = file.Rules.Copy();
                rules.Override("Structure-Walls VS Architecture-Walls").Responsible = "STR";
                x.Rules.Save(file, rules);
                Plan plan = x.Plan();
                Equal("0 0 1 3 0", x.Numbers(plan), "renamed");
                Equal("0 1", Both(x.Run()), "written");
                Equal("t1 Walls new name keep", x.Store.Saved[0].ExistingId + " " + x.Store.Saved[0].Name + " " + (x.Store.Saved[0].A.Set == null ? "keep" : "sides"), "same test");
                rules = x.Rules.Load().Rules;
                True(rules.Override("Structure-Walls VS Architecture-Walls") == null, "old entry gone");
                Equal("A STR", rules.Override("Walls new name").Priority + " " + rules.Override("Walls new name").Responsible, "moved");
                Equal("Walls new name", x.Request.Made.Single(m => m.Id == "t1").Name, "remembered under the new name");
            }));

            Add("matrix revision: two tests with one pair of elements are not guessed", () => Revision(x =>
            {
                x.Matrix.Tests.Add(new MatrixTest { A = 0, B = 1, Type = MatrixTestType.Hard, Mm = 5, Name = "second" });
                x.Run();
                x.Forget();
                x.Matrix.Tests[0].Name = "renamed one";
                x.Matrix.Tests[4].Name = "renamed two";
                Plan plan = x.Plan();
                Equal("2 0 0 3 2", x.Numbers(plan), "new and no longer in the matrix");
                True(MatrixTestsOp<Node>.Effect(plan).Contains("a rename is not guessed"), MatrixTestsOp<Node>.Effect(plan));
                Equal("2 0", Both(x.Run()), "made new");
                Equal(7, x.Store.Inner.TestList.Count, "the old two stay");
            }));

            Add("matrix revision: a test that left the matrix is only counted", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                x.Matrix.Tests.RemoveAt(3);
                Plan plan = x.Plan();
                Equal("0 0 0 3 1", x.Numbers(plan), "counted");
                Equal(false, x.Run()["applied"], "nothing");
                Equal(4, x.Store.Inner.TestList.Count, "still there");
                True(x.Request.Made.Count == 4 && x.Rules.Load().Rules.Override("Site-Manholes VS Structure-Walls") != null, "still remembered, priority kept");
            }));

            Add("matrix revision: a test made by hand with the same name is never changed, nor is its set replaced", () => Revision(x =>
            {
                x.Store.Add("Structure-Walls VS Architecture-Walls", "Hard", 0.5, "Own/a", "Own/b");
                Dictionary<string, object> made = x.Run();
                Equal("3 0", Both(made), "the other three");
                Equal(3, x.Store.Saved.Count, "not the hand-made one");
                x.Forget();
                Plan plan = x.Plan();
                True(MatrixTestsOp<Node>.Changes(plan).Taken.Count == 1, "told");
                True(MatrixTestsOp<Node>.Notes(MatrixTestsOp<Node>.Changes(plan)).Contains("made by hand"), "in words");
                x.Store.Add("by hand", "Hard", 0.5, "M/Architecture-Walls", "Own/b");
                x.Request.Finds[0].Values[0] = "other";
                plan = x.Plan();
                Equal(MatrixSetAction.Held, MatrixTestsOp<Node>.Changes(plan).Sets[0].Action, "the set under the hand-made test");
                Equal(false, x.Run()["applied"], "nothing is written");
                True(MatrixTestsOp<Node>.Notes(MatrixTestsOp<Node>.Changes(plan)).Contains("keep their old search"), "told");
            }));

            Add("matrix revision: tests of an earlier version are recognised only by name and their sets", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                x.Request.Made = null;
                Equal("0 0 0 4 0", x.Numbers(x.Plan()), "recognised");
                x.Store.Tests[0].A = new List<string> { "Other/set" };
                Plan plan = x.Plan();
                Equal("0 0 0 3 0", x.Numbers(plan), "not ours");
                Equal(1, MatrixTestsOp<Node>.Changes(plan).Taken.Count, "and not made twice");
                x.Store.Tests[0].A = new List<string> { "M/Structure-Walls" };
                x.Store.LinksUnreadable = true;
                Equal(4, MatrixTestsOp<Node>.Changes(x.Plan()).Taken.Count, "links unreadable: not ours");
            }));

            Add("matrix revision: an unchanged set is not replaced; a changed one is, and a lost link is put back", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                x.Request.Finds[3].Values[0] = "other";
                Plan plan = x.Plan();
                Equal("0 1 0 3 0", x.Numbers(plan), "the one test on that set");
                x.Store.UnlinkOnReplace = x.Sets;
                Equal("0 1", Both(x.Run()), "written again");
                Equal("save M/Site-Manholes", string.Join(",", x.Sets.Calls), "one set only");
                Equal("M/Site-Manholes", x.Store.Tests[3].A[0], "linked again");

                x.Forget();
                x.Sets.Unreadable = true;
                Equal("0 4 0 0 0", x.Numbers(x.Plan()), "a search that cannot be read counts as changed");
                True(SearchSpecs.Same(Search("y z", "x"), Search("x", "z y")) && !SearchSpecs.Same(Search("y z"), Search("y", "z")) && !SearchSpecs.Same(null, Search("x")), "order does not matter, grouping does");
            }));

            Add("matrix revision: an element renamed in the matrix moves its test to the new set; a name reused for other elements does not", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                x.Matrix.Elements[3].Label = "Site-Chambers";
                Plan plan = x.Plan();
                Equal("0 1 0 3 0", x.Numbers(plan), "same name, other key: the same test");
                Equal("0 1", Both(x.Run()), "written");
                Equal("M/Site-Chambers", x.Store.Tests[3].A[0], "new set");

                x.Forget();
                string name = x.Matrix.Tests[3].Name;
                x.Matrix.Tests.RemoveAt(3);
                x.Matrix.Tests.Add(new MatrixTest { A = 0, B = 1, Type = MatrixTestType.Hard, Name = name });
                plan = x.Plan();
                Equal("0 0 0 3 1", x.Numbers(plan), "the old one is only counted, the new one not made under its name");
                Equal(1, MatrixTestsOp<Node>.Changes(plan).Taken.Count, "told");
            }));

            Add("matrix revision: with changing off nothing that is there is touched", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                x.Request.UpdateExisting = false;
                x.Matrix.Tests[0].Mm = 30;
                x.Matrix.Tests[0].Priority = "B";
                x.Request.Finds[0].Values[0] = "other";
                Plan plan = x.Plan();
                True(plan.ChangeCount == 0 && MatrixTestsOp<Node>.Notes(MatrixTestsOp<Node>.Changes(plan)).Contains("stay as they are"), "shown, not done");
                Equal(false, x.Run()["applied"], "no test, set or priority");
                Equal("A", x.Rules.Load().Rules.Override("Structure-Walls VS Architecture-Walls").Priority, "priority kept");
            }));

            Add("matrix revision: review work is counted in the confirmation and holds nothing back", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                List<ClashTestEntry> tests = x.Store.Inner.TestList;
                x.Store.Inner.Add(tests[0], "r1", "Approved");
                x.Store.Inner.Add(tests[0], "r2").Comments.Add(new ClashComment { Body = "c" });
                x.Store.Inner.Add(tests[0], "r3").Details.AssignedTo = "someone";
                x.Store.Inner.Add(tests[1], "r4");
                x.Matrix.Tests[0].Mm = 30;
                x.Matrix.Tests[1].Mm = 30;
                Plan plan = x.Plan();
                string effect = MatrixTestsOp<Node>.Effect(plan);
                True(effect.Contains("Review work on 1 of the tests that change. Clashes with a status other than New: 1, with comments or an assignment: 2, in groups: 0.\nStatus, comments and assignments are kept.")
                    && !effect.Contains("higher"), effect);
                Equal(1L, MatrixTestsOp<Node>.Counts(plan)["changedWithReviewWork"], "audit");
                Equal("0 2", Both(x.Run()), "both written");

                // A set under a reviewed test is replaced like any other, also when the test left the matrix.
                x.Forget();
                x.Matrix.Tests.RemoveAt(0);
                x.Request.Finds[0].Values[0] = "other";
                Equal(MatrixSetAction.Replace, MatrixTestsOp<Node>.Changes(x.Plan()).Sets[0].Action, "not held");
                x.Request.UpdateExisting = false;
                True(!MatrixTestsOp<Node>.Changes(x.Plan()).Sets.ContainsKey(0), "existing tests off: no set of theirs is touched");
            }));

            Add("matrix revision: priorities follow the matrix; typed ones of other tests stay", () => Revision(x =>
            {
                x.Run();
                x.Forget();
                ClashRulesFile file = x.Rules.Load();
                ClashRuleSet rules = file.Rules.Copy();
                rules.Tests.Add(new ClashTestOverride { Test = "by hand", Priority = "A" });
                // Typed for a matrix test the matrix gives no priority.
                rules.Tests.Add(new ClashTestOverride { Test = "MEP-Ducts/Fittings VS Structure-Walls", Priority = "B" });
                x.Rules.Save(file, rules);
                x.Matrix.Tests[0].Priority = "B";
                x.Matrix.Tests[1].Priority = null;
                Plan plan = x.Plan();
                Equal("0 2 0 2 0", x.Numbers(plan), "two priorities");
                Dictionary<string, object> made = x.Run();
                Equal("0 0 0", made["testsCreated"] + " " + made["testsChanged"] + " " + made["sets"], "no test is touched");
                rules = x.Rules.Load().Rules;
                Equal("B", rules.Override("Structure-Walls VS Architecture-Walls").Priority, "updated");
                True(rules.Override("MEP-Ducts/Fittings VS Architecture-Walls") == null, "no longer given: removed");
                Equal("A B", rules.Override("by hand").Priority + " " + rules.Override("MEP-Ducts/Fittings VS Structure-Walls").Priority, "typed ones stay");
            }));

            Add("matrix revision: the list and the choice are remembered, old files load, the audit log has the counts", () => Revision(x =>
            {
                var places = new ClashRulesPlaces { DocumentFile = Path.Combine(x.Root, "model", "T.nwf"), DocumentTitle = "T", PersonalFolder = Path.Combine(x.Root, "p"), TempFolder = Path.Combine(x.Root, "t") };
                File.WriteAllText(Path.Combine(x.Root, "model", MatrixMemory.FileName), "{\"version\":1,\"folder\":\"M\",\"elements\":{}}");
                MatrixMemory m = MatrixMemory.Load(places);
                True(m.Folder == "M" && m.UpdateExisting && m.Made.Count == 0, "old file: updating on, nothing recorded");
                x.Run();
                m.Made = x.Request.Made.ToList();
                m.UpdateExisting = false;
                Equal(null, m.Save(places), "saved");
                m = MatrixMemory.Load(places);
                True(!m.UpdateExisting && m.Made.Count == 4, "read");
                Equal("t1|Structure-Walls VS Architecture-Walls|Structure-Walls|Architecture-Walls|A", string.Join("|", m.Made[0].Id, m.Made[0].Name, m.Made[0].A, m.Made[0].B, m.Made[0].Priority), "one record");

                x.Matrix.Tests[0].Mm = 30;
                var audit = new MemoryAudit();
                var op = new MatrixTestsOp<Node>(x.Request, x.Sets, x.Rules);
                var arguments = A("dry_run", false);
                arguments["counts"] = MatrixTestsOp<Node>.Counts(op.BuildPlan(x.Store, arguments));
                new WriteRunner<IClashTestStore<Node>>(() => McpSettings.AllOn(null), audit, new Answer(), () => "u").Execute(x.Store, new FakeUndo(), "doc", op.Name, arguments, op.ActionTitle,
                    new List<WriteStep<IClashTestStore<Node>>> { new WriteStep<IClashTestStore<Node>> { Op = op, Arguments = WriteRunner<IClashTestStore<Node>>.WithoutDryRun(arguments) } });
                string line = Json.Serialize(audit.Entries.Single().ToDictionary());
                True(line.Contains("\"changed\":1") && line.Contains("\"unchanged\":3"), line);
            }));

            Add("matrix old tests: only recorded tests the matrix no longer has are listed, with their clashes and review work", () => Revision(x =>
            {
                x.Run();
                Equal(0, OldTests(x).Count, "all in the matrix");
                List<ClashTestEntry> tests = x.Store.Inner.TestList;
                x.Store.Inner.Add(tests[0], "r1", "Approved");
                x.Store.Inner.Add(tests[0], "r2").Comments.Add(new ClashComment { Body = "c" });
                x.Store.Inner.Add(tests[0], "r3").Details.AssignedTo = "someone";
                x.Store.Inner.Add(tests[0], "r4");
                // Made by hand under the same name between the same sets, and one of its own.
                x.Store.Add("Structure-Walls VS Architecture-Walls", "Hard", 1, "M/Structure-Walls", "M/Architecture-Walls");
                x.Store.Add("by hand", "Hard", 1, "M/Structure-Walls", "M/Architecture-Walls");
                Equal(0, OldTests(x).Count, "two of one pair are not matched, but the recorded one still has a name of the matrix");
                x.Matrix.Tests.RemoveAt(0);
                List<MatrixOldTest> old = OldTests(x);
                Equal("t1", string.Join(",", old.Select(t => t.Id)), "not the ones made by hand");
                MatrixTestsOp<Node>.ReadReviews(x.Store, old);
                MatrixReview r = old[0].Review;
                Equal("4 1 2", r.Results + " " + r.NotNew + " " + r.Noted, "clashes, not New, noted");

                x.Request.Made = new List<MatrixMade>();
                Equal(0, OldTests(x).Count, "without a record nothing is listed, also not an earlier-version test");
            }));

            Add("matrix old tests: a test of the matrix stays off the list when the name form is changed", () => Revision(x =>
            {
                x.Run();
                x.Store.Add("copy", "Hard", 1, "M/Structure-Walls", "M/Architecture-Walls");
                MatrixMade made = x.Request.Made[0];
                x.Request.Made = x.Request.Made.Concat(new[] { new MatrixMade { Id = "t5", Name = "copy", A = made.A, B = made.B } }).ToList();
                x.Request.PriorityInName = true;
                Equal("copy", Names(OldTests(x)), "only the one whose name the matrix does not have");
                True(x.Request.PriorityInName, "the choice is as it was");
            }));

            Add("matrix old tests: several are deleted in one go after one question; records and given priorities go, sets stay", () => Revision(x =>
            {
                x.Run();
                ClashRulesFile file = x.Rules.Load();
                ClashRuleSet rules = file.Rules.Copy();
                rules.Override("MEP-Ducts/Fittings VS Architecture-Walls").Responsible = "team";
                // Typed: the matrix gives this one none.
                rules.Tests.Add(new ClashTestOverride { Test = "MEP-Ducts/Fittings VS Structure-Walls", Priority = "A" });
                x.Rules.Save(file, rules);
                x.Store.Add("by hand", "Hard", 1, "M/Structure-Walls", "M/Architecture-Walls");
                x.Store.Inner.Add(x.Store.Inner.TestList[0], "r1", "Approved", "g").Comments.Add(new ClashComment { Body = "c" });
                x.Store.Inner.Add(x.Store.Inner.TestList[1], "r2");
                x.Matrix.Tests.RemoveRange(0, 3);
                x.Forget();
                List<MatrixOldTest> old = OldTests(x);
                Equal(3, old.Count, "listed");

                var no = new Asked { Yes = false };
                True(Throws<RpcException>(() => DeleteOld(x, old, no)).Message.Contains("Cancelled"), "No");
                Equal("1 0 5", no.Questions.Count + " " + x.Store.Deleted.Count + " " + x.Store.Tests.Count, "asked once, nothing done");

                var yes = new Asked();
                var op = new DeleteOldTestsOp<Node>(x.Request, old, x.Sets, x.Rules);
                var made = (Dictionary<string, object>)DeleteOld(x, old, yes, null, op)["result"];
                Equal(1, yes.Questions.Count, "one question");
                True(yes.Questions[0].StartsWith("Delete 3 clash test(s) with 2 clash(es)?") && yes.Questions[0].Contains("1 clash(es) with a status other than New, 1 with comments or an assignment, 1 in groups.")
                    && yes.Questions[0].Contains("not been verified that Undo"), yes.Questions[0]);
                Equal("t1,t2,t3", string.Join(",", x.Store.Deleted), "one by one by id");
                Equal("t4,t5", string.Join(",", x.Store.Tests.Select(t => t.Test.Id)), "the others stay");
                Equal("t4", string.Join(",", op.Made.Select(m => m.Id)), "records");
                rules = x.Rules.Load().Rules;
                True(rules.Override("Structure-Walls VS Architecture-Walls") == null, "given priority removed");
                ClashTestOverride kept = rules.Override("MEP-Ducts/Fittings VS Architecture-Walls");
                Equal("team", kept.Responsible, "responsible stays");
                Equal(null, kept.Priority, "given priority removed");
                Equal("A", rules.Override("MEP-Ducts/Fittings VS Structure-Walls").Priority, "typed one stays");
                Equal(0, x.Sets.Calls.Count, "no set is touched");
                Equal("3 2 1", made["testsDeleted"] + " " + made["clashesDeleted"] + " " + made["setsUnused"], "the ducts set is used by nothing");
                True(DeleteOldTestsOp<Node>.Done(made).Contains("search sets stay; 1 of them"), DeleteOldTestsOp<Node>.Done(made));
            }));

            Add("matrix old tests: a priority changed since BIMRadar gave it stays", () => Revision(x =>
            {
                x.Run();
                ClashRulesFile file = x.Rules.Load();
                ClashRuleSet rules = file.Rules.Copy();
                rules.Override("Structure-Walls VS Architecture-Walls").Priority = "B";
                x.Rules.Save(file, rules);
                x.Matrix.Tests.RemoveAt(0);
                DeleteOld(x, OldTests(x), new Asked());
                Equal("B", x.Rules.Load().Rules.Override("Structure-Walls VS Architecture-Walls").Priority, "typed");
            }));

            Add("matrix old tests: nothing ticked, or anything changed since the list, deletes nothing", () => Revision(x =>
            {
                x.Run();
                var original = x.Matrix.Tests.ToList();
                x.Matrix.Tests.RemoveRange(0, 2);
                List<MatrixOldTest> old = OldTests(x);
                var ask = new Asked();
                True(Throws<RpcException>(() => DeleteOld(x, new List<MatrixOldTest>(), ask)).Message.Contains("ticked"), "nothing ticked");

                Action<string> refused = why =>
                {
                    string message = Throws<RpcException>(() => DeleteOld(x, old, ask)).Message;
                    True(message.StartsWith("Nothing was deleted.") && message.Contains("'Structure-Walls VS Architecture-Walls'")
                        && !message.Contains("'MEP-Ducts/Fittings VS Architecture-Walls'"), why + ": " + message);
                };
                ClashTestEntry first = x.Store.Tests[0].Test;
                first.Name = "renamed by someone";
                refused("renamed");
                first.Name = old[0].Name;
                first.Id = "hand";
                refused("made again by hand under the same name");
                first.Id = "t1";
                x.Matrix.Tests.Add(original[0]);
                refused("back in the matrix");
                x.Matrix.Tests.Remove(original[0]);
                IList<MatrixMade> made = x.Request.Made;
                x.Request.Made = made.Where(m => m.Id != "t1").ToList();
                refused("no longer recorded");
                Equal("0 0 4", ask.Questions.Count + " " + x.Store.Deleted.Count + " " + x.Store.Tests.Count, "not asked, nothing deleted");
            }));

            Add("matrix old tests: with 'Allow delete' off nothing is deleted", () => Revision(x =>
            {
                x.Run();
                x.Matrix.Tests.RemoveAt(0);
                var ask = new Asked();
                string message = Throws<RpcException>(() => DeleteOld(x, OldTests(x), ask, new McpSettings(true, false, true, true, null, null))).Message;
                Equal("0 0 4", ask.Questions.Count + " " + x.Store.Deleted.Count + " " + x.Store.Tests.Count, message);
            }));

            Add("matrix window: elements with the same label are remembered apart", () =>
            {
                var m = new ClashMatrix();
                foreach (string s in new[] { "ARC|Walls", "STR|Walls", "STR|Walls", "ARC|Doors" })
                {
                    m.Elements.Add(new MatrixElement { Discipline = s.Split('|')[0], Label = s.Split('|')[1], Name = s.Split('|')[1] });
                }
                Equal("ARC|Walls,STR|Walls,STR|Walls#2,Doors", string.Join(",", Enumerable.Range(0, 4).Select(i => MatrixMemory.Key(m, i))), "keys");
            });

            Add("matrix wait: an element without any way is searched by its code on the usual tabs, never without conditions", () =>
            {
                ClashMatrix m = Coded();
                List<MatrixModel> models = Loaded("T-ARC.nwc|ARC||", "T-STR.nwc|STR||");
                List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                True(!finds[3].HasSearch, "nothing to wait for yet");
                MatrixSuggestions.Wait(m, finds, models, null);
                True(finds[3].Waits && finds[3].HasSearch && !finds[3].Usable, "waits, and counts as not found");
                True(!finds[0].Waits, "an element with a category does not wait");
                List<List<ConditionSpec>> groups = finds[3].Search().Groups;
                Equal(MatrixSuggestions.ParameterTabs.Count, groups.Count, "one group per tab");
                True(groups.All(g => g.Count == 1 && g[0].Property == "X_CODE" && g[0].Op == ConditionOp.EqualTo && (string)g[0].Value == "Site-Manholes"), finds[3].Search().Text);
                Equal("choose a category - double-click", finds[3].How(new int[0]), "said plainly");
                Equal("no category chosen", finds[3].Text, "a parameter nobody chose and no model has is not named");
                Equal(finds[3].Search().Text, finds[3].Copy().Search().Text, "copied");
                finds[3].CodeFiles.Add("T-ARC");
                True(finds[3].Search().Groups.All(g => g.Count == 2 && (string)g[1].Value == "T-ARC"), "the user's file limit stays");

                MatrixSuggestions.Wait(m, finds, models, "Y_CODE");
                Equal("Y_CODE", finds[3].WaitName, "the chosen one");
                Equal("Y_CODE = Site-Manholes, only in files with T-ARC", finds[3].Text, "a chosen one is named");
                MatrixSuggestions.Wait(SmallMatrix(), finds, models, null);
                Equal(MatrixParameter.DefaultName, finds[3].WaitName, "a matrix that names none");
                finds[3].Parameter = "Z_CODE";
                Equal("Z_CODE", finds[3].WaitName, "the element's own choice");
                var empty = new MatrixFind { WaitFor = "X_CODE" };
                True(!empty.HasSearch && empty.Search().Groups.Count == 0, "no code: no search");
            });

            Add("matrix tests: all tests are made by default, also with empty sides, and the confirmation counts them", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    ClashMatrix m = Coded();
                    List<MatrixModel> models = Loaded("T-ARC.nwc|ARC||", "T-STR.nwc|STR||");
                    List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                    MatrixSuggestions.Wait(m, finds, models, null);
                    var sets = new FakeSets();
                    var store = new FakeTestStore();
                    var request = new MatrixRequest { Matrix = m, Finds = finds, Counts = new int?[] { 5, 3, 0, 0 }, Folder = "M" };
                    Equal(4, MatrixTestsOp<Node>.Wanted(request).Count, "all of them");
                    True(MatrixTestsOp<Node>.Missing(request).Contains("tolerance"), "a tolerance is still asked for");
                    request.HardMm = 10;
                    request.ClearanceMm = 10;
                    string effect = MatrixTestsOp<Node>.Effect(new MatrixTestsOp<Node>(request, sets, rules).BuildPlan(store, A()));
                    True(effect.Contains("4 clash test(s) are created") && effect.Contains("3 of these tests have an empty side"), effect);
                    Dictionary<string, object> made = RunTestOp(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));
                    Equal("4 4", made["sets"] + " " + made["testsCreated"], "a set for the waiting element too");
                    request.OnlyFilled = true;
                    Equal(1, MatrixTestsOp<Node>.Wanted(request).Count, "only when ticked");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("matrix not found: reasons, tests, totals and the empty side", () =>
            {
                ClashMatrix m = Coded();
                List<MatrixModel> models = Loaded("T-ARC.nwc|ARC||Element", "T-STR.nwc|STR||");
                List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                MatrixSuggestions.Wait(m, finds, models, null);
                var request = new MatrixRequest
                {
                    Matrix = m, Finds = finds, Counts = new int?[] { 5, 0, 0, 0 },
                    In = new[] { new List<int> { 0 }, new List<int>(), new List<int>(), new List<int>() }, Errors = new string[4]
                };
                MatrixNotFound found = MatrixNotFound.Of(request);
                Equal("Structure-Walls,MEP-Ducts/Fittings,Site-Manholes", string.Join(",", found.Lines.Select(l => l.Element)), "one line per element");
                Equal("X_CODE is in the models, but no element has the code Structure-Walls. In the other models the category Walls, only in files with T-STR finds nothing.",
                    found.Lines[0].Reason, "no element has the code");
                Equal(0, found.NotFilled.Count, "the model holds another code");
                Equal("4 of 4", found.EmptyTests + " of " + found.AllTests, "totals");
                Equal("Structure-Walls VS Architecture-Walls|A: Structure-Walls,MEP-Ducts/Fittings VS Structure-Walls|both,Site-Manholes VS Structure-Walls|both",
                    string.Join(",", found.Lines[0].Tests.Select(t => t.Name + "|" + t.EmptySide)), "tests of the element");
                Equal("B: MEP-Ducts/Fittings", MatrixNotFound.Of(new MatrixRequest { Matrix = Swapped(), Finds = finds, Counts = request.Counts }).Lines[1].Tests[0].EmptySide, "second side");
                request.PriorityInName = true;
                Equal("A_Structure-Walls_VS_Architecture-Walls", MatrixNotFound.Of(request).Lines[0].Tests[0].Name, "the names that are created");
            });

            Add("matrix not found: no parameter anywhere: waiting, or the category finds nothing", () =>
            {
                ClashMatrix m = Coded();
                List<MatrixModel> models = Loaded("T-ARC.nwc|ARC||", "T-STR.nwc|STR||");
                List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                MatrixSuggestions.Wait(m, finds, models, null);
                MatrixNotFound found = MatrixNotFound.Of(new MatrixRequest { Matrix = m, Finds = finds, Counts = new int?[] { 0, 1, 1, 0 } });
                Equal("The category Walls, only in files with T-ARC finds nothing.", found.Lines[0].Reason, "category");
                Equal("No category chosen.", found.Lines[1].Reason, "no rule at all, and no word of a parameter");
                MatrixSuggestions.Wait(m, finds, models, "Y_CODE");
                found = MatrixNotFound.Of(new MatrixRequest { Matrix = m, Finds = finds, Counts = new int?[] { 0, 1, 1, 0 } });
                Equal("No model has Y_CODE, and the category Walls, only in files with T-ARC finds nothing.", found.Lines[0].Reason, "a chosen parameter");
                Equal("No category chosen. No model has Y_CODE.", found.Lines[1].Reason, "no rule, a chosen parameter");
                finds[0] = new MatrixFind { Tab = "Item", Property = "Name", Contains = true, Values = { "X06" } };
                Equal("The rule Item / Name contains X06 finds nothing.", MatrixNotFound.Of(new MatrixRequest { Matrix = m, Finds = finds, Counts = new int?[] { 0, 1, 1, 1 } }).Lines[0].Reason, "rule");
            });

            Add("matrix not found: a failed search keeps its text and proves nothing about the model", () =>
            {
                ClashMatrix m = Coded();
                List<MatrixModel> models = Loaded("T-ARC.nwc|ARC||Element");
                List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                var request = new MatrixRequest
                {
                    Matrix = m, Finds = finds, Counts = new int?[] { 0, 0, 0, 0 },
                    In = finds.Select(f => new List<int>()).ToList(), Errors = new[] { null, "Bad condition", null, null }
                };
                MatrixNotFound found = MatrixNotFound.Of(request);
                Equal("The search failed: Bad condition", found.Lines[1].Reason, "kept");
                Equal(0, found.NotFilled.Count, "not proven");
            });

            Add("matrix not found: a model with the parameter but no code of the matrix is named as not filled", () =>
            {
                ClashMatrix m = Coded();
                List<MatrixModel> models = Loaded("T-ARC.nwc|ARC||Element", "T-STR.nwc|STR||Element");
                List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                var request = new MatrixRequest
                {
                    Matrix = m, Finds = finds, Counts = new int?[] { 5, 0, 0, 0 },
                    In = new[] { new List<int> { 0 }, new List<int>(), new List<int>(), new List<int>() }
                };
                MatrixNotFound found = MatrixNotFound.Of(request);
                Equal("T-STR", string.Join(",", found.NotFilled), "which model");
                Equal("Not filled yet: none of the codes looked for is in T-STR.", found.Lines[0].Reason, "its own discipline");
                Equal("No category chosen. X_CODE is in the models, but no element has the code Site-Manholes. Not filled yet: T-STR.", found.Lines[2].Reason, "no model of its own");
                True(found.Totals.EndsWith("Not filled yet: T-STR."), found.Totals);
            });

            Add("matrix not found: one Excel sheet holds the elements, their tests and the empty side", () =>
            {
                var found = new MatrixNotFound();
                var line = new MatrixNotFoundLine { Element = "Walls", Code = "W", Reason = "why" };
                line.Tests.Add(new MatrixMissedTest { Name = "Walls VS Doors", EmptySide = "both" });
                line.Tests.Add(new MatrixMissedTest { Name = "Walls VS Ducts", EmptySide = "A: Walls" });
                found.Lines.Add(line);
                found.Lines.Add(new MatrixNotFoundLine { Element = "Roofs", Code = "R", Reason = "no test" });
                IList<IList<string>> rows = found.Rows();
                Equal("Element|Discipline|Code|Why nothing is found|Tests affected|Test|Empty side", string.Join("|", rows[0]), "header");
                Equal("Walls||W|why|2|Walls VS Doors|both;Walls||W|why|2|Walls VS Ducts|A: Walls;Roofs||R|no test|0||",
                    string.Join(";", rows.Skip(1).Select(r => string.Join("|", r))), "rows");
                using (var stream = new MemoryStream())
                {
                    XlsxWriter.Write(stream, "Not found", rows, 1);
                    True(stream.Length > 0, "written");
                }
            });

            Add("matrix category: the categories are read from under the files or their levels, with the value of the property", () =>
            {
                var file = new Node { Name = "T.nwc" };
                var level = file.Add("L1");
                var floors = level.Add("Floors");
                floors.Add("Family").Add("Type").Add("Floor 1").Rows.Add(new PropertyRow("Element", "Category", "Floors", false));
                var foundations = level.Add("Foundations (tree)");
                foundations.Add("F").Rows.Add(new PropertyRow("Element", "Category", "Structural Foundations", false));
                var others = new[] { level.Add("Grids"), level.Add("Levels"), level.Add("Center line"), level.Add("Center Line"), file.Add("L2").Add("Floors") };
                var flat = new Node { Name = "U.nwc" };
                var walls = flat.Add("Walls");
                foreach (Node n in others.Concat(new[] { floors, foundations, walls })) { n.Class = "Category"; }
                var model = new FakeModel();
                MatrixCategories found = MatrixCategories.Read<Node>(model, new[] { file, null, flat });
                Equal("Floors,Structural Foundations,Walls", string.Join(",", found.Names), "each once, by the property; no grids, levels or centre lines");
                True(!found.Known && !found.Partial, "from the models");

                found = MatrixCategories.Read<Node>(model, new[] { file }, 3);
                True(found.Partial && found.Names.Contains("Floors") && found.Names.Contains("Roofs"), "stops at the limit and lists the usual names too");
                found = MatrixCategories.Read<Node>(model, new[] { new Node { Name = "empty" } });
                True(found.Known && found.Names.Contains("Walls"), "nothing in the tree: the usual names");
            });

            Add("matrix category: what was ticked becomes the search; other rules and file limits stay when untouched", () =>
            {
                List<MatrixModel> models = Loaded("T.nwc|||", "T-2.nwc|||", "U.nwc|||");
                var before = new MatrixFind { Code = "c", Models = models };
                MatrixFind find = MatrixFind.Chosen(before, new[] { "Walls", "Floors" }, null, null, false);
                Equal("(Element/Category equals 'Walls') OR (Element/Category equals 'Floors')", find.Search().Text, "several categories, all files");
                Equal(null, MatrixFind.Chosen(before, new string[0], null, null, false), "nothing to search by");

                find = MatrixFind.Chosen(before, new[] { "Walls" }, new[] { "T" }, null, false);
                Equal("T", string.Join(",", find.FilesAmong(models)), "only the ticked file, not one whose name holds it");
                True(!find.Search().Text.Contains("contains 'T'") && !find.Search().Text.Contains("T-2"), find.Search().Text);
                True(find.Search().Groups.All(g => g.Count == 2), "always limited");
                MatrixFind saved = MatrixFind.Read(Json.Parse(Json.Serialize(find.ToDictionary())));
                saved.Models = models;
                Equal(find.Search().Text, saved.Search().Text, "saved");
                find.Models = Loaded("U.nwc|||");
                True(find.Search().Groups.All(g => g.Count == 2), "a file that is gone is still a limit");

                var old = MatrixFind.Read(Json.Parse("{\"tab\":\"Element\",\"property\":\"Category\",\"values\":[\"Walls\"],\"files\":[\"T\"]}"));
                True(!old.WholeNames && old.FilesAmong(models).Count == 2, "an earlier choice still means part of a name");

                var rule = new MatrixFind { Tab = "Item", Property = "Name", Contains = true, Values = { "X" }, Code = "c", Models = models };
                Equal("Item / Name contains X", MatrixFind.Chosen(rule, new string[0], null, null, false).Text, "another rule stays");
                find = MatrixFind.Chosen(rule, new[] { "Doors" }, null, "X_CODE", true);
                True(find.ByCategory && !find.Contains && find.Parameter == "X_CODE" && !find.RuleOnly, "replaced, with the code");
                True(MatrixFind.Chosen(find, new[] { "Doors" }, null, "X_CODE", false).RuleOnly, "unticked: the category alone");
                True(MatrixFind.Chosen(find, new string[0], null, "X_CODE", true).Values.Count == 0, "the code alone");
            });

            Add("matrix without a parameter: category sets on both sides, tolerance, type, priority and test names", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                try
                {
                    var m = new ClashMatrix { Sheet = "M", IsGrid = true };
                    foreach (string s in new[] { "Walls", "Doors", "Roofs", "Floors" }) { m.Elements.Add(new MatrixElement { Name = s, Label = s }); }
                    foreach (string s in new[] { "High", "Medium", "Low" }) { m.Priorities.Add(new KeyValuePair<string, string>(s, null)); }
                    m.Tests.Add(new MatrixTest { A = 0, B = 1, Type = MatrixTestType.Hard, Mm = 25, Priority = "High", Name = "Walls VS Doors" });
                    m.Tests.Add(new MatrixTest { A = 2, B = 0, Type = MatrixTestType.Clearance, Mm = 100, Priority = "Medium", Name = "Roofs VS Walls" });
                    m.Tests.Add(new MatrixTest { A = 3, B = 2, Type = MatrixTestType.HardConservative, Mm = 10, Priority = "Low", Name = "Floors VS Roofs" });
                    List<MatrixModel> models = Loaded("T.nwc|||");
                    List<MatrixFind> finds = MatrixSuggestions.For(m, models);
                    MatrixSuggestions.Wait(m, finds, models, null);
                    True(finds.All(f => f.Usable && !f.Waits && f.Parameter == null), "nothing to fill in");
                    var sets = new ReadableSets();
                    var store = new MatrixStore();
                    var request = new MatrixRequest { Matrix = m, Finds = finds, Counts = new int?[] { 1, 1, 1, 1 }, Folder = "M" };
                    Equal(null, MatrixTestsOp<Node>.Missing(request), "the matrix has all tolerances");
                    RunMatrix(store, new MatrixTestsOp<Node>(request, sets, rules), A("dry_run", false));

                    Func<SetNode, string> search = n => sets.SearchOf(n).Text;
                    Equal("Walls VS Doors,Roofs VS Walls,Floors VS Roofs", string.Join(",", store.Saved.Select(t => t.Name)), "names");
                    for (int i = 0; i < 3; i++)
                    {
                        ClashTestSpec<Node> saved = store.Saved[i];
                        MatrixTest test = m.Tests[i];
                        Equal("Element/Category equals '" + m.Elements[test.A].Label + "'", search(saved.A.Set), "side A");
                        Equal("Element/Category equals '" + m.Elements[test.B].Label + "'", search(saved.B.Set), "side B");
                        Equal(test.Mm.Value / 1000, saved.Tolerance.Value, "tolerance in metres");
                        Equal(test.Priority, rules.Load().Rules.Override(test.Name).Priority, "priority");
                    }
                    Equal("Hard,Clearance,HardConservative", string.Join(",", store.Saved.Select(t => t.Type)), "types");
                }
                finally { Directory.Delete(root, true); }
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
                    True(!m.OnlyFilled && m.Parameter == null && !new MatrixRequest().OnlyFilled, "all tests unless the user ticks it");
                    m.OnlyFilled = true; m.Parameter = "X_CODE";
                    m.File = @"C:\x\m.xlsx"; m.Sheet = "Grid"; m.IsGrid = true; m.HardMm = 12.5; m.PriorityInName = true;
                    m.Finds["SX-11 / a"] = new MatrixFind { Tab = "Element", Property = "Category", Values = { "Walls" } };
                    Equal(null, m.Save(places), "saved");
                    m = MatrixMemory.Load(places);
                    Equal(@"C:\x\m.xlsx Grid True 12.5  True", m.File + " " + m.Sheet + " " + m.IsGrid + " " + m.HardMm.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + m.ClearanceMm + " " + m.PriorityInName, "read");
                    Equal("Element / Category = Walls", m.Finds["sx-11 / a"].Text, "finds");
                    True(m.OnlyFilled && m.Parameter == "X_CODE", "the box and the parameter are remembered");
                    Equal(null, m.Save(places), "saved over");
                }
                finally { Directory.Delete(root, true); }
            });
        }
    }
}
