using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Shared.Tests
{
    /// <summary>T12b: run_workflow (a workflow for the AI client) without Revit: gates, questions, one undo step, rollback.</summary>
    internal static partial class Program
    {
        /// <summary>
        /// A pretend Revit with a "model": the real WorkflowExecution runs on it, the steps gate themselves as
        /// RunCode.RunInGroup does (with the source of the AI client), and the group is kept or thrown away.
        /// </summary>
        private sealed class FakeMcpRevit : IMcpWorkflowEnvironment, IWorkflowHost
        {
            public McpSettings Now = McpSettings.AllOn("s.json");
            public RecipeDefinition Recipe;
            public RoutineEntry[] Routines = new RoutineEntry[0];
            public readonly List<string> Model = new List<string>();
            public readonly List<string> UndoList = new List<string>();
            public readonly List<string> Refusals = new List<string>();
            public readonly List<int> Ran = new List<int>();
            public Func<WorkflowStepPlan, string> Break = s => null;
            private List<string> _group;
            private string _undoName;
            private bool _dryRun;

            public McpSettings Settings() { return Now; }
            public RecipeEntry Find(string id, string store)
            {
                return Recipe == null || id != Recipe.Id ? null : new RecipeEntry { Store = "personal", Id = id, Definition = Recipe };
            }
            public WorkflowPlan Prepare(RecipeDefinition recipe) { return WorkflowPlanner.Prepare(recipe, Finder(Routines)); }
            public string Risks(WorkflowStepPlan step) { return DangerScan.Describe(DangerScan.Scan(step.Routine.Definition.Code)); }
            public void Refused(string id, bool dryRun, string status, string summary) { Refusals.Add(status + ": " + summary); }

            public WorkflowReport Execute(WorkflowPlan plan, Dictionary<string, object> answers, bool testRun, bool acknowledgeRisks)
            {
                _dryRun = testRun;
                return new WorkflowExecution(plan, answers, testRun, this).RunAll();
            }

            public void Begin(string undoName) { _undoName = undoName; _group = new List<string>(); }

            public WorkflowStepOutcome RunStep(WorkflowStepPlan step, Dictionary<string, object> values)
            {
                bool modifies = step.Routine.Definition.ModifiesModel;
                string off = WorkflowGates.MissingSwitch(Now, WorkflowGates.SkipsSettingsGates(WorkflowGates.Mcp), modifies, _dryRun);
                if (off != null) { throw new RpcException(ErrorCodes.Disabled, off + " is off"); }
                Ran.Add(step.Number);
                if (modifies) { _group.Add(step.Routine.Id); }
                string error = Break(step);
                if (error != null) { return new WorkflowStepOutcome { Error = error, Line = 3, LineText = "boom();" }; }
                return new WorkflowStepOutcome { Data = A("ok", true, "value", A("ids", L(7L)), "elapsedMs", 5L, "tool", "run_routine") };
            }

            public bool Commit()
            {
                if (_group.Count > 0) { Model.AddRange(_group); UndoList.Add(_undoName); }
                bool any = _group.Count > 0;
                _group = null;
                return any;
            }

            public void Rollback() { _group = null; }
        }

        private static FakeMcpRevit McpFlow()
        {
            var env = new FakeMcpRevit();
            var find = Wr("find", false);
            var set = Wr("set", true, Req("ids", RoutineParamType.ElementIds), Req("level"));
            var tag = Wr("tag", true, Req("level"));
            env.Routines = new[] { find, set, tag };
            env.Recipe = Recipe(Rs("find"), Rs("set", "ids", "{{steps.1.result.value.ids}}", "level", "{{level}}"), Rs("tag", "level", "{{level}}"));
            env.Recipe.Id = "flow";
            env.Recipe.Name = "Flow";
            env.Recipe.Parameters.Add(Param("level"));
            env.Recipe.Parameters[0].Required = true;
            return env;
        }

        private static McpSettings Gates(bool writes, bool runCode) { return new McpSettings(writes, true, runCode, true, null, "s.json"); }

        private static Dictionary<string, object> McpRun(FakeMcpRevit env, params object[] more)
        {
            var args = A("id", "flow", "parameters", A("level", "L1"));
            foreach (var kv in A(more)) { args[kv.Key] = kv.Value; }
            return McpWorkflow.Run(args, env);
        }

        private static void RegisterMcpWorkflow()
        {
            Add("run_workflow: applied is ONE undo step; the result lists the steps", () =>
            {
                var env = McpFlow();
                var r = McpRun(env, "dry_run", false);
                Equal("BIMRadar: Flow", string.Join("|", env.UndoList.ToArray()), "one undo entry");
                Equal("set|tag", string.Join("|", env.Model.ToArray()), "applied");
                True((bool)r["ok"] && (bool)r["singleUndo"] && (string)r["undoName"] == "BIMRadar: Flow", Json.Serialize(r));
                var rows = (List<object>)r["steps"];
                var first = (Dictionary<string, object>)rows[0];
                Equal("ok", first["status"], "status");
                Equal(5L, first["elapsedMs"], "timing per step");
                True(!((Dictionary<string, object>)first["result"]).ContainsKey("tool"), "plumbing removed");
                Equal(0, env.Refusals.Count, "nothing refused");
            });

            Add("run_workflow: preview is the default, later steps see earlier results, nothing is kept", () =>
            {
                var env = McpFlow();
                env.Now = Gates(false, true);
                var r = McpRun(env);
                True((bool)r["dryRun"] && (bool)r["ok"], Json.Serialize(r));
                Equal("1,2,3", string.Join(",", env.Ran), "every step ran, step 2 with step 1's ids");
                Equal(0, env.Model.Count + env.UndoList.Count, "nothing kept");
                True(((string)r["note"]).Contains("rolled back") && ((string)r["note"]).Contains(Switches.TurnOn("allowWrites")), (string)r["note"]);
            });

            Add("run_workflow: the ribbon's no-switches rule does not reach the AI client", () =>
            {
                True(WorkflowGates.SkipsSettingsGates(WorkflowGates.Ribbon), "ribbon");
                True(!WorkflowGates.SkipsSettingsGates(WorkflowGates.Mcp) && !WorkflowGates.SkipsSettingsGates("api"), "nothing else");

                var env = McpFlow();
                env.Now = Gates(true, false);
                RpcException ex = Throws<RpcException>(() => McpRun(env));
                True(ex.Code == ErrorCodes.Disabled && ex.Message.Contains(Switches.TurnOn("allowRunCode")), "preview needs run code: " + ex.Message);
                env.Now = Gates(false, true);
                ex = Throws<RpcException>(() => McpRun(env, "dry_run", false));
                True(ex.Code == ErrorCodes.Disabled && ex.Message.Contains(Switches.TurnOn("allowWrites")), ex.Message);
                Equal(0, env.Ran.Count, "nothing ran");
                Equal(2, env.Refusals.Count(x => x.StartsWith("denied")), "both audited");

                env.Now = McpSettings.Closed("bad json", "s.json");
                Throws<RpcException>(() => McpRun(env));
                Equal(0, env.Ran.Count, "a broken settings file closes everything");
            });

            Add("run_workflow: a switch turned off between steps rolls the earlier steps back", () =>
            {
                var env = McpFlow();
                env.Break = s => { if (s.Number == 2) { env.Now = Gates(false, true); } return null; };
                var r = McpRun(env, "dry_run", false);
                True(!(bool)r["ok"] && (long)Convert.ToInt64(r["failedStep"]) == 3, Json.Serialize(r));
                Equal(0, env.Model.Count + env.UndoList.Count, "step 2 is not left behind");
            });

            Add("run_workflow: read-only workflow applies without allowWrites and leaves no undo entry", () =>
            {
                var env = McpFlow();
                env.Now = Gates(false, true);
                env.Recipe.Steps.RemoveRange(1, 2);
                var r = McpWorkflow.Run(A("id", "flow", "dry_run", false), env);
                True((bool)r["ok"] && !(bool)r["undoCreated"] && !r.ContainsKey("undoName"), Json.Serialize(r));
            });

            Add("run_workflow: a failing step rolls everything back, naming the step and the line", () =>
            {
                var env = McpFlow();
                env.Break = s => s.Number == 3 ? "Exception: no such level" : null;
                var r = McpRun(env, "dry_run", false);
                True(!(bool)r["ok"], "failed");
                Equal(0, env.Model.Count + env.UndoList.Count, "nothing left");
                string error = (string)r["error"];
                True(error.Contains("Step 3 (Name of tag)") && error.Contains("line 3") && error.Contains("no such level"), error);
                var rows = ((List<object>)r["steps"]).Cast<Dictionary<string, object>>().ToList();
                Equal("rolled_back,rolled_back,failed", string.Join(",", rows.Select(x => (string)x["status"])), "statuses");
                True(Convert.ToInt32(rows[2]["line"]) == 3 && ((string)r["note"]).Contains("rolled back"), Json.Serialize(r));
            });

            Add("run_workflow: every missing ask-at-start value is named before anything runs", () =>
            {
                var env = McpFlow();
                env.Recipe.Parameters.Add(Param("mark"));
                env.Recipe.Parameters[1].Required = true;
                env.Recipe.Parameters[1].Description = "Mark to write";
                env.Recipe.Steps[2].Arguments["level"] = "{{mark}}";
                RpcException ex = Throws<RpcException>(() => McpWorkflow.Run(A("id", "flow", "dry_run", false), env));
                True(ex.Code == ErrorCodes.InvalidParams && ex.Message.Contains("- level (") && ex.Message.Contains("- mark (") && ex.Message.Contains("Mark to write"), ex.Message);
                ex = Throws<RpcException>(() => McpRun(env, "parameters", A("level", "L1", "mark", "m", "typo", 1L)));
                True(ex.Message.Contains("unknown parameter 'typo'"), ex.Message);
                Equal(0, env.Ran.Count, "nothing ran");
            });

            Add("run_workflow: risky code needs the acknowledgement", () =>
            {
                var env = McpFlow();
                env.Routines[2].Definition.Code = "System.Diagnostics.Process.Start(\"cmd\"); return 1;";
                RpcException ex = Throws<RpcException>(() => McpRun(env, "dry_run", false));
                True(ex.Message.Contains("Name of tag") && ex.Message.Contains("acknowledge_risks"), ex.Message);
                Equal(0, env.Ran.Count, "not even the harmless steps");
                Equal(1, env.Refusals.Count, "audited");
                True((bool)McpRun(env, "dry_run", false, "acknowledge_risks", true)["ok"], "acknowledged");
            });

            Add("run_workflow: missing routine, other recipes and bad arguments run nothing", () =>
            {
                var env = McpFlow();
                Throws<RpcException>(() => McpRun(env, "dry_run", "false"));
                Throws<RpcException>(() => McpRun(env, "skip_gates", true));
                Throws<RpcException>(() => McpRun(env, "id", "other"));
                env.Routines = env.Routines.Take(2).ToArray();
                True(Throws<RpcException>(() => McpRun(env)).Message.Contains("is missing"), "routine gone");
                env.Recipe.Steps.Add(new RecipeStep { Tool = "get_thing", App = "revit" });
                True(Throws<RpcException>(() => McpRun(env)).Message.Contains("not a workflow"), "mixed");
                Equal(0, env.Ran.Count, "nothing ran");
            });

            Add("recipes: run_workflow cannot be a step", () =>
            {
                var r = Recipe(new RecipeStep { Tool = McpWorkflow.ToolName, App = "revit" });
                r.Id = "x";
                r.Name = "X";
                True(RecipeValidation.Validate(r).Any(p => p.Contains("cannot be a recipe step")), "forbidden");
            });
        }
    }
}
