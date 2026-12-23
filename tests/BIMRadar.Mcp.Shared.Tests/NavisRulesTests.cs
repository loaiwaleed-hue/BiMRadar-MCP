using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private const string SampleRules = @"{
  ""version"": 1,
  ""priorities"": [ { ""name"": ""Critical"", ""color"": ""#E05000"", ""needs_attention"": true }, { ""name"": ""Major"" }, { ""name"": ""Minor"" } ],
  ""rules"": [
    { ""side_a"": { ""categories"": [""Structural Framing""] }, ""side_b"": { ""categories"": [""Ducts""] }, ""min_overlap_mm"": 50, ""priority"": ""Critical"", ""source"": ""BEP 7.3"" },
    { ""side_a"": { ""categories"": [""Ducts""] }, ""side_b"": { ""categories"": [""Structural Framing""] }, ""priority"": ""Major"", ""tolerance_mm"": 25, ""responsible"": ""MEP"" },
    { ""test"": ""ARC*"", ""priority"": ""Minor"", ""tolerance_mm"": 5 },
    { ""side_a"": { ""set"": ""Fire*"" }, ""level"": ""Level 2"", ""priority"": ""Critical"" }
  ]
}";

        private static ClashRuleSet Rules(string json = SampleRules) { return ClashRuleSet.Read(Json.Parse(json)); }

        private static ClashFacts Facts(string test, string a, string b, double? overlap = null, string level = null)
        {
            return new ClashFacts
            {
                Test = test, OverlapMm = overlap, Level = level,
                A = new SideFacts { Categories = a == null ? new string[0] : new[] { a } },
                B = new SideFacts { Categories = b == null ? new string[0] : new[] { b } }
            };
        }

        /// <summary>A store whose document is in a fresh folder.</summary>
        private static ClashRulesStore RulesStore(out string root, string team = null, string document = "Tower.nwf")
        {
            root = TempDir();
            Directory.CreateDirectory(Path.Combine(root, "model"));
            return new ClashRulesStore(new ClashRulesPlaces
            {
                DocumentFile = Path.Combine(root, "model", document),
                DocumentTitle = document,
                TeamFolder = team,
                PersonalFolder = Path.Combine(root, "personal"),
                TempFolder = Path.Combine(root, "temp")
            });
        }

        private static void Put(ClashRulesStore store, string json) { File.WriteAllText(store.Load().Path, json); }

        private sealed class FakeContents : ISetContents<Node>
        {
            public readonly Dictionary<string, List<Node>> Items = new Dictionary<string, List<Node>>();
            public int Runs;
            public IList<SetNode> Tree()
            {
                return Items.Keys.Select(k => new SetNode { Name = k, Kind = SetKind.Search }).ToList();
            }
            public IEnumerable<Node> ItemsOf(SetNode set) { Runs++; return Items[set.Name]; }
        }

        private static void RegisterNavisworksRules()
        {
            Add("clash rules: first match wins, sides in either order, overlap and level", () =>
            {
                ClashRuleSet rules = Rules();
                RuleHit hit = rules.Evaluate(Facts("T", "Ducts", "Structural Framing", 60));
                Equal("Critical", hit.Priority.Name, "first rule, sides swapped");
                Equal(1, hit.Number, "number");
                True(hit.Reason.Contains("rule 1") && hit.Reason.Contains("BEP 7.3"), hit.Reason);
                Equal("Critical", rules.Evaluate(Facts("T", "structural framing", "DUCTS", 50)).Priority.Name, "minimum is included, case ignored");
                hit = rules.Evaluate(Facts("T", "Structural Framing", "Ducts", 49));
                True(hit.Priority.Name == "Major" && hit.Responsible == "MEP", "too shallow for rule 1");
                Equal("Major", rules.Evaluate(Facts("T", "Ducts", "Structural Framing")).Priority.Name, "unknown depth meets no minimum");
                True(rules.Evaluate(Facts("T", "Ducts", "Walls", 500)) == null, "no rule, no priority, however deep");
                True(rules.Evaluate(Facts("T", "Ducts", "Ducts", 500)) == null, "both sides must fit");

                ClashFacts level = Facts("T", "Pipes", "Walls", 1, "Level 2");
                level.B.InSet = name => name == "Fire*";
                Equal(4, rules.Evaluate(level).Number, "set on the other side, level");
                level.Level = "Level 3";
                True(rules.Evaluate(level) == null, "other level");
            });

            Add("clash rules: test names with wildcards", () =>
            {
                True(ClashRuleSet.Wildcard("ARC*", "arc vs mep"), "prefix");
                True(ClashRuleSet.Wildcard("*mep*", "ARC vs MEP 2"), "inside");
                True(ClashRuleSet.Wildcard("A*C*E", "abcde"), "several");
                True(ClashRuleSet.Wildcard("Exact", "exact"), "exact");
                True(!ClashRuleSet.Wildcard("Exact", "exact 2"), "whole text");
                True(!ClashRuleSet.Wildcard("A?", "AB"), "only the star is special");
                True(!ClashRuleSet.Wildcard("*", null), "nothing");
                Equal(3, Rules().Evaluate(Facts("ARC-MEP", "Walls", "Doors")).Number, "by name");
                True(Rules().Evaluate(Facts("MEP ARC", "Walls", "Doors")) == null, "no");
            });

            Add("clash rules: what was set on a test wins over the matrix", () =>
            {
                ClashRuleSet rules = Rules();
                rules.Tests.Add(new ClashTestOverride { Test = "t1", Priority = "Minor" });
                rules.Tests.Add(new ClashTestOverride { Test = "t2", Responsible = "Steel" });
                RuleHit hit = rules.Evaluate(Facts("T1", "Ducts", "Structural Framing", 10));
                True(hit.Priority.Name == "Minor" && hit.Rule == null && hit.Responsible == "MEP", "priority replaced, rest kept");
                True(hit.Reason.Contains("set for this clash test"), hit.Reason);
                hit = rules.Evaluate(Facts("t2", "Ducts", "Structural Framing", 10));
                True(hit.Priority.Name == "Major" && hit.Responsible == "Steel", "only the party replaced");
                Equal("Minor", rules.Evaluate(Facts("t1", "Walls", "Doors")).Priority.Name, "also where no rule matches");

                var empty = new ClashRuleSet();
                True(empty.Evaluate(Facts("t1", "Ducts", "Walls", 900)) == null && !empty.AppliesTo("t1"), "empty rules say nothing");
                empty.Priorities.Add(new ClashPriority { Name = "1" });
                empty.Tests.Add(new ClashTestOverride { Test = "t1", Priority = "1" });
                True(empty.AppliesTo("t1") && !empty.AppliesTo("t2"), "only that test");
            });

            Add("clash rules: a file with a mistake is refused with the reason", () =>
            {
                Func<string, string> why = json => Throws<ClashRulesException>(() => Rules(json)).Message;
                True(why(@"{""version"": 2}").Contains("version"), "newer");
                True(why(@"{""rules"": [{""test"": ""a"", ""priority"": ""High""}]}").Contains("not in 'priorities'"), "unknown priority");
                string p = @"""priorities"": [{""name"": ""H""}]";
                True(why("{" + p + @", ""rules"": [{""priority"": ""H""}]}").Contains("needs a test name"), "matches nothing named");
                True(why("{" + p + @", ""rules"": [{""test"": ""a"", ""side_a"": {""set"": ""x""}, ""priority"": ""H""}]}").Contains("both"), "both");
                True(why("{" + p + @", ""rules"": [{""test"": ""a"", ""min_overlap"": 5, ""priority"": ""H""}]}").Contains("unknown key 'min_overlap'"), "typo");
                True(why("{" + p + @", ""rules"": [{""test"": ""a"", ""tolerance_mm"": -1, ""priority"": ""H""}]}").Contains("tolerance_mm"), "negative");
                True(why(@"{""priorities"": [{""name"": ""H"", ""color"": ""red""}]}").Contains("#E05000"), "colour");
                True(why("[]").Contains("object"), "not an object");
                Equal(4, Rules().Copy().Rules.Count, "writing and reading again keeps everything");
                Equal(Json.Serialize(Rules().ToDictionary()), Json.Serialize(Rules().Copy().ToDictionary()), "same");
            });

            Add("clash rules file: lookup order, atomic save with backup", () =>
            {
                string root, team = TempDir();
                ClashRulesStore store = RulesStore(out root, team);
                string near = Path.Combine(root, "model", ClashRulesStore.FileName);
                string shared = Path.Combine(team, "clash-rules", "Tower", ClashRulesStore.FileName);
                string own = Path.Combine(root, "personal", "Tower", ClashRulesStore.FileName);
                ClashRulesFile file = store.Load();
                True(!file.Exists && file.Problem == null && file.Path == near && file.Rules.Rules.Count == 0, "nothing yet: next to the model");

                Directory.CreateDirectory(Path.GetDirectoryName(own));
                File.WriteAllText(own, @"{""priorities"": [{""name"": ""own""}]}");
                Equal("own", store.Load().Rules.Priorities[0].Name, "personal");
                Directory.CreateDirectory(Path.GetDirectoryName(shared));
                File.WriteAllText(shared, @"{""priorities"": [{""name"": ""team""}]}");
                Equal("team", store.Load().Rules.Priorities[0].Name, "team before personal");
                File.WriteAllText(near, SampleRules);
                file = store.Load();
                True(file.Path == near && file.Place == "next to the model" && file.Rules.Rules.Count == 4, "next to the model first");

                int changes = ClashRulesStore.Changes;
                ClashRuleSet next = file.Rules.Copy();
                next.Rules.RemoveAt(0);
                store.Save(file, next);
                Equal(3, store.Load().Rules.Rules.Count, "saved");
                Equal(SampleRules, File.ReadAllText(near + ".bak"), "backup");
                Equal(2, Directory.GetFiles(Path.GetDirectoryName(near)).Length, "no temporary file left");
                Equal(changes + 1, ClashRulesStore.Changes, "noticed");

                ClashRulesFile stale = store.Load();
                File.WriteAllText(near, "{}");
                True(Throws<ClashRulesException>(() => store.Save(stale, next)).Message.Contains("changed by someone else"), "not overwritten");
                Equal("{}", File.ReadAllText(near), "kept");
                Directory.Delete(root, true);
                Directory.Delete(team, true);
            });

            Add("clash rules file: temporary export, unwritable folder, unsaved document", () =>
            {
                string root = TempDir(), team = Path.Combine(root, "team");
                Func<string, string, ClashRulesFile> load = (document, title) => new ClashRulesStore(new ClashRulesPlaces
                {
                    DocumentFile = document, DocumentTitle = title, TeamFolder = team,
                    PersonalFolder = Path.Combine(root, "personal"), TempFolder = Path.Combine(root, "temp") + Path.DirectorySeparatorChar,
                    ExportsFolder = Path.Combine(root, "Exports")
                }).Load();
                Directory.CreateDirectory(Path.Combine(root, "temp", "x"));
                string nwc = Path.Combine(root, "temp", "x", "Tower.nwc");
                Equal(Path.Combine(root, "personal", "Tower", ClashRulesStore.FileName), load(nwc, "").Path, "no team folder on disk");
                Directory.CreateDirectory(team);
                Equal(Path.Combine(team, "clash-rules", "Tower", ClashRulesStore.FileName), load(nwc, "").Path, "team folder");
                Equal("team folder", load(Path.Combine(root, "missing", "Tower.nwd"), "").Place, "model folder cannot be written");
                foreach (string stamp in new[] { "20261223-093707", "20261224-101500" })
                {
                    Directory.CreateDirectory(Path.Combine(root, "Exports", stamp));
                    Equal(Path.Combine(team, "clash-rules", "Tower", ClashRulesStore.FileName),
                        load(Path.Combine(root, "Exports", stamp, "Tower.nwc"), "").Path, "every export of a model shares its rules");
                }
                Directory.CreateDirectory(Path.Combine(root, "Exports2"));
                Equal("next to the model", load(Path.Combine(root, "Exports2", "Tower.nwd"), "").Place, "a similar folder name is not the export folder");
                Equal("team folder", load("", "Tower.nwf").Place, "never saved: by the title");
                True(load("", "").Path == null && load("", "").Problem.Contains("save the Navisworks file"), "nothing to go by");
                Equal("A_B", ClashRulesStore.Project(@"C:\p\A?B.nwf", null), "file name characters");
                Directory.Delete(root, true);
            });

            Add("clash rules file: a damaged file says so, counts as no rules and is not replaced", () =>
            {
                string root;
                ClashRulesStore store = RulesStore(out root);
                Put(store, "{ \"rules\": [ ");
                ClashRulesFile file = store.Load();
                True(file.Exists && file.Problem.Contains("no rules are applied") && file.Problem.Contains(file.Path), file.Problem);
                True(file.Rules.Rules.Count == 0 && !file.Rules.AppliesTo("T"), "no rules");
                Throws<ClashRulesException>(() => store.Save(file, Rules()));
                Equal("{ \"rules\": [ ", File.ReadAllText(file.Path), "untouched");
                Equal(true, ClashRulesTools.Get(store).ContainsKey("problem"), "the tool says it");
                Throws<RpcException>(() => new SaveClashRulesOp().BuildPlan(store, A("rules", L())));
                var plan = new Plan();
                True(TestRuleChange.Plan(store, A("priority", "H"), "T", plan) == null && plan.ErrorCount == 1, "a test entry is blocked");
                Directory.Delete(root, true);
            });

            Add("save_clash_rules: preview shows old and new, apply writes, unknown names are refused", () =>
            {
                string root;
                ClashRulesStore store = RulesStore(out root);
                Put(store, SampleRules);
                var runner = new WriteRunner<ClashRulesStore>(() => McpSettings.AllOn(null), new NoAudit(), new Answer(), () => "u", "Navisworks");
                Func<Dictionary<string, object>, Dictionary<string, object>> save = args => SaveClashRulesOp.Tidied(runner.Execute(store, new NoUndoScope(), "doc",
                    "save_clash_rules", args, "Save clash rules", new List<WriteStep<ClashRulesStore>>
                    {
                        new WriteStep<ClashRulesStore> { Op = new SaveClashRulesOp(), Arguments = WriteRunner<ClashRulesStore>.WithoutDryRun(args) }
                    }));
                var rule = new Dictionary<string, object> { { "test", "ARC*" }, { "priority", "Minor" } };
                var preview = save(A("rules", L(rule)));
                List<Dictionary<string, object>> items = Dicts(preview, "items");
                Equal(4, items.Count, "one line per position");
                True(((string)items[0]["before"]).Contains("Structural Framing") && ((string)items[0]["after"]).Contains("ARC*"), "old and new");
                Equal("(removed)", items[3]["after"], "removed");
                Equal(4, store.Load().Rules.Rules.Count, "preview writes nothing");
                True(!((string)preview["note"]).Contains("undo step"), "no undo promise");

                var done = save(A("rules", L(rule), "dry_run", false));
                True(!((string)done["note"]).Contains("Ctrl+Z"), (string)done["note"]);
                ClashRulesFile file = store.Load();
                True(file.Rules.Rules.Count == 1 && file.Rules.Priorities.Count == 3, "only the given list is replaced");

                Throws<RpcException>(() => save(A("rules", L(new Dictionary<string, object> { { "test", "a" }, { "priority", "High" } }))));
                Throws<RpcException>(() => save(A()));
                Throws<RpcException>(() => ArgumentCheck.Check(ClashRulesTools.SaveSchema(),
                    A("rules", L(new Dictionary<string, object> { { "test", "a" }, { "priority", "Minor" }, { "overlap", 1L } }))));
                ArgumentCheck.Check(ClashRulesTools.SaveSchema(), Json.Parse(SampleRules.Replace("\"version\": 1,", "")) as Dictionary<string, object>);

                var off = new WriteRunner<ClashRulesStore>(() => new McpSettings(false, false, false, false, null, "s.json"), new NoAudit(), new Answer(), () => "u", "Navisworks");
                RpcException ex = Throws<RpcException>(() => off.Execute(store, new NoUndoScope(), "doc", "save_clash_rules", A("dry_run", false), "Save",
                    new List<WriteStep<ClashRulesStore>> { new WriteStep<ClashRulesStore> { Op = new SaveClashRulesOp(), Arguments = A() } }));
                Equal(ErrorCodes.Disabled, ex.Code, "switch");
                Directory.Delete(root, true);
            });

            Add("clash test tools: priority and responsible are kept per test, rule tolerance is used and said", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                Put(rules, SampleRules);
                FakeModel m = SampleModel();
                var sets = new FakeSets();
                var store = new FakeTestStore();
                store.Inner.Test("t1", "ARC check");
                Func<UpdateClashTestOp<Node>> update = () => new UpdateClashTestOp<Node>(sets, m, new PathCache(), ScanBudget.Default()) { Rules = rules };

                var preview = RunTestOp(store, update(), A("test", "ARC check", "priority", "critical", "responsible", "ARC"));
                True(((string)Dicts(preview, "items")[0]["after"]).Contains("priority Critical, responsible ARC"), "the file's spelling");
                Equal(0, rules.Load().Rules.Tests.Count, "preview only");
                var done = RunTestOp(store, update(), A("test", "ARC check", "priority", "critical", "responsible", "ARC", "dry_run", false));
                Equal(0, store.Saved.Count, "the test itself is not touched");
                Equal("Critical", rules.Load().Rules.Override("arc check").Priority, "kept");
                True(!((string)done["note"]).Contains("Ctrl+Z") && done.ContainsKey("rulesFile"), (string)done["note"]);
                RunTestOp(store, update(), A("test", "ARC check", "priority", "", "responsible", "", "dry_run", false));
                Equal(0, rules.Load().Rules.Tests.Count, "cleared");

                preview = RunTestOp(store, update(), A("test", "ARC check", "type", "hard"));
                True(((string)Dicts(preview, "items")[0]["after"]).Contains("tolerance 5 mm"), "name rule");
                True(((List<object>)preview["warnings"]).Cast<string>().Any(w => w.Contains("taken from rule 3")), "said");
                RunTestOp(store, update(), A("test", "ARC check", "type", "hard", "tolerance_mm", 7L, "dry_run", false));
                Equal(0.007, store.Saved.Last().Tolerance.Value, "a given tolerance wins");

                preview = RunTestOp(store, new ClashBetweenOp<Node>(sets, m, new PathCache(), ScanBudget.Default()) { Rules = rules },
                    A("name", "Steel", "a", L(Cond("Category", "equals", "Ducts")),
                        "b", L(Cond("Category", "equals", "Structural Framing")), "priority", "Urgent"));
                True(Dicts(preview, "items").Any(i => ((string)i["after"]).Contains("tolerance 25 mm")), "by the categories, either order");
                True(((List<object>)preview["warnings"]).Cast<string>().Any(w => w.Contains("new priority")), "a new label is pointed out");

                var run = new RunClashTestOp<Node> { Rules = rules };
                Throws<RpcException>(() => run.BuildPlan(store, A("all", true, "priority", "Major")));
                Directory.Delete(root, true);
            });

            Add("run_clash_test: keeps the priority of the test and still runs it", () =>
            {
                string root;
                ClashRulesStore rules = RulesStore(out root);
                var store = new FakeClashStore { Units = "Meters" };
                store.Test("t1", "Ducts vs steel");
                var runner = new WriteRunner<IClashStore<Node>>(() => McpSettings.AllOn(null), new NoAudit(), new Answer { Yes = true }, () => "u", "Navisworks");
                var args = A("test", "Ducts vs steel", "priority", "1", "responsible", "MEP", "dry_run", false);
                runner.Execute(store, new FakeUndo(), "doc", "run_clash_test", args, "Run", new List<WriteStep<IClashStore<Node>>>
                {
                    new WriteStep<IClashStore<Node>> { Op = new RunClashTestOp<Node> { Rules = rules }, Arguments = WriteRunner<IClashStore<Node>>.WithoutDryRun(args) }
                });
                ClashRuleSet saved = rules.Load().Rules;
                True(saved.Priorities.Single().Name == "1" && saved.Override("Ducts vs steel").Responsible == "MEP", "no list before: the label starts it");
                Equal(1, store.Calls.Count, "ran");
                Directory.Delete(root, true);
            });

            Add("panel: rules order the cards, search sets are matched through the items above", () =>
            {
                FakeModel m = SampleModel();
                Node root = m.Roots.First(), child = m.Children(root).First();
                var sets = new FakeContents();
                sets.Items["Fire stopping"] = new List<Node> { root };
                PanelSide<Node> duct = PSide("d", "Duct", "Ducts", "SA 1", "Level 2"), beam = PSide("b", "IPE", "Structural Framing", null, "Level 2");
                PanelSide<Node> wall = PSide("w", "Wall", "Walls", null, "Level 2"), door = PSide("o", "Door", "Doors", null, "Level 2");
                PanelClash<Node> inSet = PClash("r4", PSide("p", "Pipe", "Pipes", "W 1", "Level 2"), door, 1);
                inSet.FirstItem = child;
                var clashes = new[]
                {
                    PClash("r1", duct, wall, 500), PClash("r1b", duct, wall, 500), PClash("r2", duct, beam, 10), PClash("r3", duct, beam, 80), inSet
                };
                var rules = new PanelRules<Node>(Rules(), "T", sets, m);
                var groups = rules.Build(clashes);
                Equal("SA 1 against structural framing|W 1 against doors|SA 1 through walls", string.Join("|", groups.Select(g => g.Title)),
                    "priority, then count; no rule last although it has as many clashes");
                True(groups[0].Priority.Name == "Critical" && groups[0].Responsible == null, "the best of its clashes");
                True(groups[0].Reason.Contains("rule 1") && groups[0].Reason.Contains("BEP 7.3"), groups[0].Reason);
                True(groups[2].Priority == null && groups[2].Reason.StartsWith("No rule"), "no rule");
                Equal(1, sets.Runs, "the set is read once");
                True(rules.MissingSets.Count == 0 && rules.MarksAttention, "found");

                var none = new PanelRules<Node>(new ClashRuleSet(), "T", sets, m);
                True(!none.Ruled && none.Build(clashes).All(g => g.Priority == null && g.Reason == null), "no rules: nothing shown");
                var party = new ClashRuleSet();
                party.Tests.Add(new ClashTestOverride { Test = "T", Responsible = "MEP" });
                var named = new PanelRules<Node>(party, "T", sets, m);
                True(!named.Ruled && named.Build(clashes).All(g => g.Responsible == "MEP" && g.Priority == null && g.Reason == null), "only who is responsible");
                var missing = new PanelRules<Node>(Rules(), "T", new FakeContents(), m);
                missing.Build(clashes);
                Equal("Fire*", missing.MissingSets.Single(), "a set nobody has is reported");
            });

            Add("rules window: edits are checked and keep the rules usable", () =>
            {
                var draft = new RulesDraft(new ClashRuleSet());
                True(draft.SaveRule(-1, new ClashRule { Priority = "A" }) != null, "nothing to match");
                Equal(0, draft.Rules.Priorities.Count, "a refused rule adds no priority");
                True(draft.SaveRule(-1, new ClashRule { Test = "x*", Priority = "A" }) == null, "added");
                True(draft.SaveRule(-1, new ClashRule { Test = "y", Priority = "B" }) == null, "added");
                Equal(1, draft.Move(false, 0, 1), "down");
                Equal("y", draft.Rules.Rules[0].Test, "moved");
                Equal(0, draft.Move(false, 0, -1), "top stays");
                True(draft.SavePriority(0, "B", null, false) != null, "name taken");
                True(draft.SavePriority(0, "Top", "#112233", true) == null, "renamed");
                Equal("Top", draft.Rules.Rules[1].Priority, "carried into the rules");
                True(draft.RemovePriority(0) != null, "still used");
                draft.RemoveRule(1);
                True(draft.RemovePriority(0) == null && draft.Rules.Priorities.Count == 1, "removed");
                double? mm;
                True(RulesDraft.TryMm("2,5 mm", out mm) && mm == 2.5, "comma");
                True(RulesDraft.TryMm(" ", out mm) && mm == null, "empty");
                True(!RulesDraft.TryMm("lots", out mm), "not a number");
                Equal("Ducts|Pipes", string.Join("|", RulesDraft.Names(" Ducts, ,Pipes ")), "names");
            });
        }
    }
}
