using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class FakeHost : IRecipeHost
        {
            public readonly List<Dictionary<string, object>> Calls = new List<Dictionary<string, object>>();
            public Func<RecipeStep, Dictionary<string, object>, object> Handler = (s, a) => A("done", true);
            public RecipeStepInfo Inspect(RecipeStep step) { return new RecipeStepInfo { SupportsDryRun = true }; }
            public RecipeCallResult Call(RecipeStep step, Dictionary<string, object> arguments)
            {
                Calls.Add(arguments);
                return new RecipeCallResult { Data = Handler(step, arguments) };
            }
        }

        private static RecipeStep ToolStep(params object[] arguments)
        {
            return new RecipeStep { Tool = "t", App = "revit", Arguments = A(arguments) };
        }

        private static RecipeDefinition Recipe(params RecipeStep[] steps)
        {
            return new RecipeDefinition { Id = "r", Name = "R", Steps = steps.ToList() };
        }

        private static RoutineParameter Param(string name, RoutineParamType type = RoutineParamType.String, object fallback = null)
        {
            return new RoutineParameter { Name = name, Type = type, Default = fallback };
        }

        private static Dictionary<string, object> RunRecipe(RecipeDefinition r, FakeHost host, Dictionary<string, object> values = null, bool dryRun = false)
        {
            return RecipeRunner.Run(r, values, dryRun, host, () => 0);
        }

        private static void RegisterRecipes()
        {
            Add("recipe: placeholders keep types, format inside text and never re-expand", () =>
            {
                var r = Recipe(ToolStep(), ToolStep(
                    "n", "{{n}}", "text", "Level {{ level }} at {{n}} mm", "value", "{{level}}", "len", "{{len}}",
                    "deep", L(A("k", "{{steps.1.result.tests[0].name}}")), "all", "{{steps.1.result.tests}}", "gone", "{{opt}}", "list", L("{{opt}}", "x")));
                r.Parameters.Add(Param("n", RoutineParamType.Integer));
                r.Parameters.Add(Param("level"));
                r.Parameters.Add(Param("len", RoutineParamType.LengthMm, 304.8));
                r.Parameters.Add(Param("opt"));
                var host = new FakeHost { Handler = (s, a) => A("tests", L(A("name", "first"))) };
                RunRecipe(r, host, A("n", "5", "level", "{{steps.1.result.tests[0].name}}"));
                var args = host.Calls[1];
                Equal(5L, args["n"], "number stays a number");
                Equal("Level {{steps.1.result.tests[0].name}} at 5 mm", args["text"], "a value is not expanded again");
                Equal("{{steps.1.result.tests[0].name}}", args["value"], "nor as a whole value");
                Equal(304.8, args["len"], "millimetres, not feet");
                True(Json.Serialize(args["deep"]) == "[{\"k\":\"first\"}]", "path");
                True(args["all"] is List<object>, "list kept");
                True(!args.ContainsKey("gone"), "no value, no argument");
                Equal(1, ((List<object>)args["list"]).Count, "no value, no item");
            });

            Add("recipe: validation refuses bad steps and placeholders", () =>
            {
                Func<RecipeDefinition, string> problems = d => string.Join("; ", RecipeValidation.Validate(d).ToArray());
                Equal("", problems(Recipe(ToolStep(), ToolStep("a", "{{steps.1.result}}"))), "fine");
                foreach (string bad in new[]
                {
                    "{{missing}}", "{{steps.1.result}}", "{{steps.2.result}}", "{{steps.0.result}}", "{{steps.1.error}}", "{{steps.1.result.a b}}",
                    "{{steps.1.result[-1]}}", "{{ 1+1 }}", "{{System.IO}}", "{{x", "{{}}", "{{a.b}}", "{{{{n}}}}"
                })
                {
                    True(problems(Recipe(ToolStep("a", bad))) != "", "refused: " + bad);
                }
                True(problems(Recipe(ToolStep("{{n}}", 1L))) != "", "placeholder key");
                foreach (var step in new[]
                {
                    new RecipeStep(), new RecipeStep { Tool = "t", Routine = "x", App = "revit" }, new RecipeStep { Tool = "t", App = "excel" },
                    new RecipeStep { Tool = "{{t}}", App = "revit" }, new RecipeStep { Tool = "run_code", App = "revit" },
                    new RecipeStep { Tool = "run_recipe", App = "server" }, new RecipeStep { Tool = "attach_session", App = "server" },
                    new RecipeStep { Tool = "delete_routine", App = "revit" }, new RecipeStep { Tool = "t", App = "server" },
                    new RecipeStep { Routine = "../x", App = "revit" }, new RecipeStep { Routine = "{{n}}", App = "revit" },
                    new RecipeStep { Routine = "ok", App = "navisworks" }
                })
                {
                    True(problems(Recipe(step)) != "", "refused step " + step.Tool + step.Routine);
                }
                True(problems(Recipe()) != "", "no steps");
                True(problems(Recipe(Enumerable.Range(0, 31).Select(i => ToolStep()).ToArray())) != "", "too many");
                var named = Recipe(ToolStep());
                named.Parameters.Add(Param("steps"));
                True(problems(named) != "", "reserved parameter name");
            });

            Add("recipe: a missing result fails an applied run, is skipped in a preview, and arguments stay a copy", () =>
            {
                var r = Recipe(ToolStep("list", L(1L)), ToolStep("a", "{{steps.1.result.nothing}}"), ToolStep("b", 1L));
                var host = new FakeHost();
                var applied = RunRecipe(r, host);
                Equal(false, applied["ok"], "failed");
                Equal(1, host.Calls.Count, "stopped");
                var preview = RunRecipe(r, new FakeHost(), null, true);
                Equal(true, preview["ok"], "preview goes on");
                Equal("skipped", ((Dictionary<string, object>)((List<object>)preview["steps"])[1])["status"], "skipped");
                True(!r.Steps[0].Arguments.ContainsKey("dry_run"), "the recipe itself is not changed");

                var chain = Recipe(ToolStep(), ToolStep("a", "{{steps.1.result.ids}}"), ToolStep("b", "{{steps.2.result.x}}"));
                chain.Steps[1].SkipIfEmpty = true;
                var empty = RunRecipe(chain, new FakeHost { Handler = (s, a) => A("ids", L()) });
                Equal(true, empty["ok"], "skipping is not failing");
                Equal("ok,skipped,skipped", string.Join(",", ((List<object>)empty["steps"]).Cast<Dictionary<string, object>>().Select(x => (string)x["status"])), "follows");
            });

            Add("recipe: a step's own dry_run holds on apply and is overridden on preview", () =>
            {
                var r = Recipe(ToolStep("dry_run", true), ToolStep("dry_run", false));
                var apply = new FakeHost();
                RunRecipe(r, apply);
                Equal(true, apply.Calls[0]["dry_run"], "kept");
                var preview = new FakeHost();
                RunRecipe(r, preview, null, true);
                Equal(true, preview.Calls[1]["dry_run"], "forced");
            });

            Add("recipe: bad parameter values run nothing", () =>
            {
                var r = Recipe(ToolStep());
                r.Parameters.Add(Param("n", RoutineParamType.Integer));
                r.Parameters[0].Required = true;
                var host = new FakeHost();
                Throws<RecipeException>(() => RunRecipe(r, host));
                Throws<RecipeException>(() => RunRecipe(r, host, A("n", "x")));
                Throws<RecipeException>(() => RunRecipe(r, host, A("n", 1L, "m", 1L)));
                Equal(0, host.Calls.Count, "nothing ran");
            });

            Add("recipe: json round trip and strict steps", () =>
            {
                var r = Recipe(ToolStep("a", "{{n}}"), new RecipeStep { Routine = "x", App = "revit", Store = "team", SkipIfEmpty = true });
                r.Parameters.Add(Param("n"));
                RecipeDefinition back = RecipeJson.FromJson(RecipeJson.ToJson(r));
                Equal(RecipeJson.ToJson(r), RecipeJson.ToJson(back), "same");
                Throws<RecipeException>(() => RecipeJson.ParseSteps(L(A("tool", "t", "app", "revit", "argument", A()))));
                Throws<RecipeException>(() => RecipeJson.FromJson("{\"format_version\":2}"));
                Throws<RecipeException>(() => RecipeJson.FromJson("[]"));
            });

            Add("recipe store: ids cannot leave the folder, saves keep the old version, damaged files are listed", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = new RecipeStore(Path.Combine(dir, "recipes"), "personal", null, () => new DateTime(2026, 1, 2, 3, 4, 5));
                    foreach (string bad in new[] { "..", "../x", "a/b", "a\\b", "C:", ".trash", "con", "" })
                    {
                        Throws<RecipeException>(() => store.FolderFor(bad));
                        Throws<RecipeException>(() => store.Read(bad));
                        Throws<RecipeException>(() => store.MoveToTrash(bad));
                    }
                    store.Save(Recipe(ToolStep()), false);
                    Throws<RecipeException>(() => store.Save(Recipe(ToolStep()), false));
                    store.Save(Recipe(ToolStep()), true);
                    Equal(1, Directory.GetDirectories(Path.Combine(store.Root, ".trash")).Length, "old version kept");
                    Directory.CreateDirectory(Path.Combine(store.Root, "broken"));
                    Equal("broken,r", string.Join(",", store.List().Select(e => e.Id)), "listed, no temp folders");
                    True(store.Read("broken").Error != null, "error");
                    store.MoveToTrash("r");
                    True(store.Read("r") == null, "gone");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("recipe store: the team folder holds recipes without the routine store seeing them", () =>
            {
                string dir = TempDir();
                try
                {
                    var settings = new McpSettings(true, true, true, true, null, "p", Path.Combine(dir, "team"), null);
                    RecipeCatalog catalog = RecipeCatalog.FromSettings(settings, Path.Combine(dir, "me", "routines"), null);
                    Equal(Path.Combine(dir, "me", "recipes"), catalog.Personal.Root, "beside the personal routines");
                    Throws<RecipeException>(() => catalog.Team.Save(Recipe(ToolStep()), false)); // no team folder yet
                    Directory.CreateDirectory(Path.Combine(dir, "team"));
                    catalog.Team.Save(Recipe(ToolStep()), false);

                    var routines = new RoutineStore(Path.Combine(dir, "team"), "team", false, null);
                    Equal(0, routines.List().Count, "not listed as a routine");
                    True(routines.Read("recipes") == null, "not readable");
                    Throws<RoutineException>(() => routines.MoveToTrash("recipes"));
                    Throws<RoutineException>(() => routines.Save(new RoutineDefinition { Id = "recipes", Name = "x", Code = "return 1;" }, true));
                    True(File.Exists(Path.Combine(dir, "team", "recipes", "r", "recipe.json")), "untouched");
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
