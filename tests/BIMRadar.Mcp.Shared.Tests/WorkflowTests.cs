using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Shared.Tests
{
    /// <summary>T12: workflows (routine-only recipes) without Revit: planning, one-group running, the builder, the dropdown.</summary>
    internal static partial class Program
    {
        private sealed class FakeWorkflowHost : IWorkflowHost
        {
            public readonly List<string> Log = new List<string>();
            public readonly List<Dictionary<string, object>> Values = new List<Dictionary<string, object>>();
            public Func<WorkflowStepPlan, WorkflowStepOutcome> Handler =
                s => new WorkflowStepOutcome { Data = A("ok", true, "result", A("value", A("ids", L(1L, 2L), "level", "L1"))) };

            public void Begin(string undoName) { Log.Add("begin " + undoName); }
            public WorkflowStepOutcome RunStep(WorkflowStepPlan step, Dictionary<string, object> values)
            {
                Log.Add("step " + step.Number);
                Values.Add(values);
                return Handler(step);
            }
            public bool Commit() { Log.Add("commit"); return true; }
            public void Rollback() { Log.Add("rollback"); }
        }

        private static RoutineEntry Wr(string id, bool modifies, params RoutineParameter[] parameters)
        {
            var d = new RoutineDefinition { Id = id, Name = "Name of " + id, ModifiesModel = modifies, Code = "return 1;", Parameters = parameters.ToList() };
            return new RoutineEntry { Store = RoutineStore.Personal, Id = id, Definition = d, StoreWritable = true };
        }

        private static RoutineParameter Req(string name, RoutineParamType type = RoutineParamType.String)
        {
            return new RoutineParameter { Name = name, Type = type, Required = true };
        }

        private static Func<string, string, RoutineEntry> Finder(params RoutineEntry[] entries)
        {
            return (id, store) => entries.FirstOrDefault(e => e.Id == id && (store == null || e.Store == store));
        }

        private static RecipeStep Rs(string routine, params object[] arguments)
        {
            return new RecipeStep { Routine = routine, App = "revit", Arguments = A(arguments) };
        }

        private static WorkflowReport RunWorkflow(RecipeDefinition r, FakeWorkflowHost host, Dictionary<string, object> answers,
            bool testRun, params RoutineEntry[] routines)
        {
            return new WorkflowExecution(WorkflowPlanner.Prepare(r, Finder(routines)), answers, testRun, host).RunAll();
        }

        private static void RegisterWorkflows()
        {
            var find = Wr("find", false, Param("category"));
            var set = Wr("set", true, Req("ids", RoutineParamType.ElementIds), Req("level"), Param("gap", RoutineParamType.LengthMm, 304.8));
            var tag = Wr("tag", true, Req("level"));

            Func<RecipeDefinition> flow = () =>
            {
                var r = Recipe(Rs("find"), Rs("set", "ids", "{{steps.1.result.value.ids}}", "level", "{{level}}"), Rs("tag", "level", "{{level}}"));
                r.Name = "Flow";
                r.Parameters.Add(Param("level"));
                r.Parameters[0].Required = true;
                return r;
            };

            Add("workflow: steps run in order inside one group; asked once; from-step values and defaults are mapped", () =>
            {
                var host = new FakeWorkflowHost();
                WorkflowPlan plan = WorkflowPlanner.Prepare(flow(), Finder(find, set, tag));
                True(plan.Ok, string.Join(";", plan.Problems.ToArray()));
                Equal(1, plan.Questions.Count, "one question for two steps");
                True(plan.ModifiesModel, "modifies");
                WorkflowReport r = new WorkflowExecution(plan, A("level", "Ground"), false, host).RunAll();
                Equal("begin BIMRadar: Flow|step 1|step 2|step 3|commit", string.Join("|", host.Log.ToArray()), "order");
                Equal(2, ((List<object>)host.Values[1]["ids"]).Count, "from step 1");
                Equal("Ground", host.Values[1]["level"], "answer");
                Equal("Ground", host.Values[2]["level"], "shared answer");
                Equal(1.0, host.Values[1]["gap"], "routine default, in feet like a single run");
                True(r.Status == WorkflowReport.Ok && r.UndoCreated, r.Error);
            });

            Add("workflow: a test run does every step and rolls back", () =>
            {
                var host = new FakeWorkflowHost();
                WorkflowReport r = RunWorkflow(flow(), host, A("level", "x"), true, find, set, tag);
                Equal("rollback", host.Log.Last(), "rolled back");
                True(!host.Log.Contains("commit"), "never committed");
                True(WorkflowResultText.Summarize(r).Body.Contains("rolled back"), "said so");
            });

            Add("workflow: a failing step 2 rolls back step 1, names the step and the line, and stops", () =>
            {
                var host = new FakeWorkflowHost();
                host.Handler = s => s.Number == 2
                    ? new WorkflowStepOutcome { Error = "NullReferenceException: boom", Line = 7, LineText = "var x = y.Z;" }
                    : new WorkflowStepOutcome { Data = A("ok", true, "value", A("ids", L(1L))) };
                WorkflowReport r = RunWorkflow(flow(), host, A("level", "x"), false, find, set, tag);
                Equal("begin BIMRadar: Flow|step 1|step 2|rollback", string.Join("|", host.Log.ToArray()), "order");
                Equal(2, r.FailedStep, "step");
                True(r.Error.Contains("Step 2 (Name of set)") && r.Error.Contains("line 7") && r.Error.Contains("boom"), r.Error);
                Equal(WorkflowStepReport.NotRun, r.Steps[2].Status, "third not run");

                var thrown = new FakeWorkflowHost { Handler = s => { throw new InvalidOperationException("no"); } };
                Equal(WorkflowReport.Failed, RunWorkflow(flow(), thrown, A("level", "x"), false, find, set, tag).Status, "exception");
                Equal("rollback", thrown.Log.Last(), "exception rolls back");

                var missing = new FakeWorkflowHost { Handler = s => new WorkflowStepOutcome { Data = A("ok", true, "value", 5L) } };
                r = RunWorkflow(flow(), missing, A("level", "x"), false, find, set, tag);
                True(r.FailedStep == 2 && r.Error.Contains("returned no value 'ids'"), r.Error);
                Equal("rollback", missing.Log.Last(), "rolled back");
            });

            Add("workflow: cancel between steps rolls back", () =>
            {
                var host = new FakeWorkflowHost();
                var run = new WorkflowExecution(WorkflowPlanner.Prepare(flow(), Finder(find, set, tag)), A("level", "x"), false, host);
                run.RunNext();
                run.Cancel();
                run.RunNext();
                Equal(WorkflowReport.Cancelled, run.Report.Status, "cancelled");
                Equal("begin BIMRadar: Flow|step 1|rollback", string.Join("|", host.Log.ToArray()), "order");
                True(run.Done, "done");

                var late = new FakeWorkflowHost();
                run = new WorkflowExecution(WorkflowPlanner.Prepare(flow(), Finder(find, set, tag)), A("level", "x"), false, late);
                run.RunNext();
                run.RunNext();
                run.RunNext();
                run.Cancel();   // pressed while the last step was running
                run.RunNext();
                Equal("rollback", late.Log.Last(), "still in time");
            });

            Add("workflow: missing and changed routines and bad answers stop it before anything runs", () =>
            {
                Func<RecipeDefinition, RoutineEntry[], string> problems = (r, routines) =>
                    string.Join("; ", WorkflowPlanner.Prepare(r, Finder(routines)).Problems.ToArray());
                True(problems(flow(), new[] { find, set }).Contains("Step 3 (tag): the routine is missing"), problems(flow(), new[] { find, set }));
                True(problems(flow(), new[] { find, set, Wr("tag", true, Req("floor")) }).Contains("no longer has a parameter 'level'"), "renamed");
                True(problems(flow(), new[] { find, set, Wr("tag", true, Req("level"), Req("more")) }).Contains("'more' needs a value"), "new required");
                True(problems(flow(), new[] { find, set, Wr("tag", true, Req("level", RoutineParamType.Integer)) }).Contains("types differ"), "type changed");
                var damaged = new RoutineEntry { Store = "personal", Id = "tag", Error = "bad json" };
                True(problems(flow(), new[] { find, set, damaged }).Contains("damaged"), "damaged");
                var literal = Recipe(Rs("tag", "level", "seven"));
                True(problems(literal, new[] { Wr("tag", true, Req("level", RoutineParamType.Integer)) }).Contains("no longer fits"), "literal");

                var host = new FakeWorkflowHost();
                Throws<WorkflowException>(() => RunWorkflow(flow(), host, A(), false, find, set, tag));
                Throws<WorkflowException>(() => RunWorkflow(flow(), host, A("level", "x"), false, find, set));
                var ranged = Wr("tag", true, new RoutineParameter { Name = "level", Type = RoutineParamType.Integer, Max = 3 });
                var asked = Recipe(Rs("find"), Rs("tag", "level", "{{n}}"));
                asked.Parameters.Add(Param("n", RoutineParamType.Integer));
                Throws<WorkflowException>(() => RunWorkflow(asked, host, A("n", 9L), false, find, ranged));
                Equal(0, host.Log.Count, "nothing ran");
            });

            Add("workflow: disabled steps are skipped, may name missing routines, and cannot feed later steps", () =>
            {
                RecipeDefinition r = flow();
                r.Steps.Add(Rs("gone"));
                r.Steps[3].Disabled = true;
                var host = new FakeWorkflowHost();
                WorkflowReport report = RunWorkflow(r, host, A("level", "x"), false, find, set, tag);
                Equal("begin BIMRadar: Flow|step 1|step 2|step 3|commit", string.Join("|", host.Log.ToArray()), "order");
                Equal(WorkflowStepReport.Skipped, report.Steps[3].Status, "skipped");
                r.Steps[0].Disabled = true;
                True(string.Join(";", WorkflowPlanner.Prepare(r, Finder(find, set, tag)).Problems.ToArray()).Contains("which is switched off"), "feeds");
                foreach (RecipeStep s in r.Steps) { s.Disabled = true; }
                True(string.Join(";", WorkflowPlanner.Prepare(r, Finder()).Problems.ToArray()).Contains("Every step is switched off"), "all off");
            });

            Add("workflow: skip_if_empty skips on an empty list", () =>
            {
                RecipeDefinition r = flow();
                r.Steps[1].SkipIfEmpty = true;
                var host = new FakeWorkflowHost { Handler = s => new WorkflowStepOutcome { Data = A("ok", true, "value", A("ids", L())) } };
                WorkflowReport report = RunWorkflow(r, host, A("level", "x"), false, find, set, tag);
                Equal("begin BIMRadar: Flow|step 1|step 3|commit", string.Join("|", host.Log.ToArray()), "order");
                Equal(WorkflowStepReport.Skipped, report.Steps[1].Status, "skipped");
            });

            Add("workflow: old recipe files load unchanged; enabled and group are written only when used", () =>
            {
                const string old = "{\"format_version\":1,\"id\":\"w\",\"name\":\"W\",\"parameters\":[],\"steps\":[{\"routine\":\"tag\",\"arguments\":{\"level\":\"a\"}}]}";
                RecipeDefinition d = RecipeJson.FromJson(old);
                True(!d.Steps[0].Disabled && d.Group == "" && StepData.IsWorkflow(d), "defaults");
                string json = RecipeJson.ToJson(d);
                True(!json.Contains("enabled") && !json.Contains("\"group\""), json);
                d.Group = "Doors";
                d.Steps[0].Disabled = true;
                RecipeDefinition back = RecipeJson.FromJson(RecipeJson.ToJson(d));
                True(back.Group == "Doors" && back.Steps[0].Disabled, "round trip");
                Throws<RecipeException>(() => RecipeJson.FromJson(old.Replace("\"arguments\"", "\"enabled\":1,\"arguments\"")));
            });

            Add("workflow builder: a recipe opens as rows and saves back the same", () =>
            {
                RecipeDefinition r = flow();
                r.Id = "flow";
                r.Parameters[0].Description = "Which level";
                r.Steps[1].Arguments["gap"] = 25L;
                r.Steps[2].Arguments["level"] = "Level {{level}} of {{steps.1.result.value.level}}";
                WorkflowDraft d = WorkflowDraft.FromRecipe(r, Finder(find, set, tag));
                Equal(ValueSource.FromStep, d.Steps[1].Values[0].Source, "from");
                Equal("ids", d.Steps[1].Values[0].Text, "name");
                Equal(ValueSource.Ask, d.Steps[1].Values[1].Source, "ask");
                Equal("25", d.Steps[1].Values[2].Text, "fixed");
                Equal(ValueSource.Custom, d.Steps[2].Values[0].Source, "custom");
                var problems = new List<DraftProblem>();
                RecipeDefinition back = d.ToRecipe(problems);
                Equal("", string.Join(";", problems.Select(p => p.ToString()).ToArray()), "no problems");
                Equal(RecipeJson.ToJson(r), RecipeJson.ToJson(back), "unchanged");
            });

            Add("workflow builder: adding, asking and sharing questions", () =>
            {
                var d = new WorkflowDraft(Finder(find, set, tag)) { Name = "New" };
                d.Add(tag);
                d.Add(set);
                Equal(ValueSource.Ask, d.Steps[0].Values[0].Source, "required without default starts as a question");
                d.Add(find);
                var problems = new List<DraftProblem>();
                d.Steps[2].Values[0].Text = "Walls";
                RecipeDefinition r = d.ToRecipe(problems);
                Equal("level,ids", string.Join(",", r.Parameters.Select(p => p.Name).ToArray()), "level asked once");
                Equal("Walls", r.Steps[2].Arguments["category"], "fixed");
                True(!r.Steps[1].Arguments.ContainsKey("gap"), "empty fixed = routine default");
                True(r.Parameters[0].Required, "required");
                d.Steps[1].Values[0].Text = "level";
                problems.Clear();
                d.ToRecipe(problems);
                True(problems.Any(p => p.Step == 2 && p.Parameter == "ids" && p.Text.Contains("another question name")), "two kinds under one name");
            });

            Add("workflow builder: move and remove keep references on the step they meant", () =>
            {
                WorkflowDraft d = WorkflowDraft.FromRecipe(flow(), Finder(find, set, tag));
                d.Steps[2].Values[0].Source = ValueSource.Custom;
                d.Steps[2].Values[0].Raw = "x {{steps.1.result.value.level}}";
                d.Add(find);
                True(d.Move(3, -1) && d.Move(2, -1), "moves");
                // order is now: find, find(new), set, tag
                Equal(1, d.Steps[2].Values[0].FromStep, "still the first");
                True(d.Move(0, 1), "swap");
                Equal(2, d.Steps[2].Values[0].FromStep, "follows");
                Equal("x {{steps.2.result.value.level}}", d.Steps[3].Values[0].Raw, "custom follows");
                True(d.Move(1, 1), "below its user");
                var problems = new List<DraftProblem>();
                d.ToRecipe(problems);
                True(problems.Any(p => p.Text.Contains("does not run before")), "said: " + string.Join(";", problems.Select(p => p.ToString()).ToArray()));
                d.Move(2, -1);
                d.Remove(1);
                Equal(0, d.Steps[1].Values[0].FromStep, "removed source");
                problems.Clear();
                d.ToRecipe(problems);
                True(problems.Any(p => p.Text.Contains("was removed")), "said");
                True(!d.Move(0, -1), "cannot move past the top");
            });

            Add("workflow builder: plain words for a bad value, a missing name and no steps; missing routine keeps its values", () =>
            {
                var d = new WorkflowDraft(Finder(set)) { Name = " " };
                var problems = new List<DraftProblem>();
                d.ToRecipe(problems);
                True(problems.Count == 2 && problems.All(p => p.Step == 0), "name and steps");
                d.Name = "n";
                d.Add(set);
                d.Steps[0].Values[2].Text = "wide";
                problems.Clear();
                d.ToRecipe(problems);
                True(problems.Any(p => p.Parameter == "gap" && p.Text.Contains("number")), "bad value");
                WorkflowDraft gone = WorkflowDraft.FromRecipe(flow(), Finder(find, set));
                problems.Clear();
                RecipeDefinition r = gone.ToRecipe(problems);
                True(problems.Any(p => p.Step == 3 && p.Text.Contains("missing")), "missing");
                Equal("{{level}}", r.Steps[2].Arguments["level"], "kept");
            });

            Add("workflow builder: free ids, also for names without a-z", () =>
            {
                string root = TempDir();
                var store = new RecipeStore(root, "personal", null, null);
                Equal("workflow", WorkflowDraft.FreeId(store, "جدول"), "arabic");
                Directory.CreateDirectory(Path.Combine(root, "workflow"));
                Equal("workflow-2", WorkflowDraft.FreeId(store, "جدول"), "next");
            });

            Add("workflow menu: a Workflows heading first, shared pool, routine-only recipes only", () =>
            {
                Func<string, string, RecipeStep[], RecipeEntry> entry = (id, name, steps) =>
                {
                    RecipeDefinition d = Recipe(steps);
                    d.Id = id;
                    d.Name = name;
                    return new RecipeEntry { Store = "personal", Id = id, Definition = d };
                };
                var recipes = new[]
                {
                    entry("b", "Beta", new[] { Rs("tag") }), entry("a", "Alpha", new[] { Rs("find") }),
                    entry("n", "Navis", new[] { ToolStep() }), new RecipeEntry { Store = "personal", Id = "broken", Error = "x" }
                };
                RoutineMenu m = RoutineMenuBuilder.Build(new[] { find, tag }, recipes, 50);
                Equal("— Workflows —", m.Slots[0].Text, "heading");
                Equal("Alpha", m.Slots[1].Text, "sorted");
                True(m.Slots[1].IsWorkflow && !m.Slots[1].ModifiesModel && m.Slots[2].ModifiesModel, "kind and changes");
                Equal("— General —", m.Slots[3].Text, "routines get a heading next to workflows");
                Equal(2, m.ShownWorkflows, "two");
                Equal("workflow:personal/a", m.Slots[1].Key, "key apart from a routine of the same id");
                RoutineMenu small = RoutineMenuBuilder.Build(new[] { find, tag }, recipes, 4);
                Equal(2, small.NotShown, "both routines did not fit");
                RoutineMenu none = RoutineMenuBuilder.Build(new[] { find }, new RecipeEntry[0], 5);
                Equal(MenuSlotKind.Routine, none.Slots[0].Kind, "no workflows: as before");
            });

            Add("workflow: returned names are remembered, never values", () =>
            {
                string path = Path.Combine(TempDir(), "out.json");
                var outputs = new StepOutputs(path);
                outputs.Remember("personal/a", A("result", A("value", A("ids", L(1L), "info", A("level", "secret-value")))));
                Equal("ids,info,info.level", string.Join(",", outputs.Load("personal/a").ToArray()), "names");
                True(!File.ReadAllText(path).Contains("secret-value"), "no values");
                outputs.Remember("personal/a", A("value", 3L));
                Equal(3, outputs.Load("personal/a").Count, "a plain value keeps what is known");
                Equal(0, outputs.Load("personal/b").Count, "unknown");
            });
        }
    }
}
