using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Server
{
    /// <summary>tools/list entries of the recipe tools.</summary>
    internal static class RecipeSchemas
    {
        internal static readonly string[] Names = { "save_recipe", "list_recipes", "get_recipe", "run_recipe", "delete_recipe" };

        internal static IEnumerable<Dictionary<string, object>> All()
        {
            var save = new Dictionary<string, object>
            {
                { "name", Str("Display name.") },
                { "id", Str("Slug (lower-case letters, digits, hyphens). Default: made from the name.") },
                { "description", Str("What the recipe does.") },
                { "group", Str("Optional heading used to order workflows in Revit.") },
                { "author", Str("Default: the Windows user name.") },
                { "parameters", new Dictionary<string, object>
                    {
                        { "type", "array" },
                        { "items", new Dictionary<string, object> { { "type", "object" } } },
                        { "description", "Like routine parameters: {name, type, default, description, required, options, min, max}; types "
                            + string.Join(", ", RoutineParameter.TypeNames) + ". length_mm stays in millimetres in a recipe." }
                    }
                },
                { "steps", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "minItems", 1 },
                        { "items", new Dictionary<string, object> { { "type", "object" } } },
                        { "description", "Each step is {tool, app: revit|navisworks|server, arguments, skip_if_empty?} or {routine: id, arguments, store?}. enabled: false keeps a step but does not run it." }
                    }
                },
                { "store", Store() },
                { "overwrite", Bool("Replace a recipe with this id (the old one is kept in .trash).") }
            };
            yield return Tool("save_recipe", "Saves a recipe: a named list of tool calls and saved routines that run_recipe repeats without any AI. "
                + "In argument values, {{name}} takes a recipe parameter and {{steps.N.result.path}} (for example {{steps.1.result.resultIds}} or "
                + "{{steps.1.result.tests[0].name}}) takes a value from the result of an earlier step; nothing is evaluated. A value that is only one "
                + "placeholder keeps its type. skip_if_empty skips a step when such a list is empty. run_code and recipe tools cannot be steps. "
                + "Tools are checked against the attached sessions. Saving runs nothing. A recipe made only of routine steps is a workflow: the user can run it from the Routines dropdown in Revit without AI, as one undo step.", save, false, "name", "steps");

            yield return Tool("list_recipes", "Lists the saved recipes of the personal store and the team store. Read-only.",
                new Dictionary<string, object> { { "store", Store() } }, true);

            yield return Tool("get_recipe", "Returns one saved recipe with its parameters and steps. Read-only.",
                new Dictionary<string, object> { { "id", Str("Recipe id.") }, { "store", Store() } }, true, "id");

            yield return Tool("run_recipe", "Runs a saved recipe: the steps in order, stopping at the first failure, with a result and timing per step. "
                + "dry_run defaults to true and calls every step that supports it with dry_run=true (steps that need an applied result are skipped). "
                + "dry_run=false applies. Each application's permission switches and confirmations apply to every step. "
                + "A recipe made only of routine steps (a workflow) runs inside Revit as ONE undo step: a failing step rolls everything back, and its preview "
                + "runs every step and rolls back. Any other recipe: each change is its own undo step and one Ctrl+Z does not revert the whole recipe. "
                + "If the result says outcome 'unknown', do not run it again: ask the user to check Revit.",
                new Dictionary<string, object>
                {
                    { "id", Str("Recipe id.") }, { "store", Store() },
                    { "parameters", new Dictionary<string, object> { { "type", "object" }, { "description", "Parameter values by name." } } },
                    { "dry_run", new Dictionary<string, object> { { "type", "boolean" }, { "default", true } } },
                    { "acknowledge_risks", Bool("Workflows only. true only after the user has seen the refusal listing risky calls and agreed.") }
                }, false, "id");

            yield return Tool("delete_recipe", "Moves a saved recipe to the store's .trash folder. Needs the delete switch.",
                new Dictionary<string, object> { { "id", Str("Recipe id.") }, { "store", Store() } }, false, "id");
        }

        private static Dictionary<string, object> Tool(string name, string description, Dictionary<string, object> props, bool readOnly, params string[] required)
        {
            var schema = new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "additionalProperties", false } };
            if (required.Length > 0) { schema["required"] = new List<object>(required); }
            var d = new Dictionary<string, object> { { "name", name }, { "description", description }, { "inputSchema", schema } };
            if (readOnly) { d["annotations"] = new Dictionary<string, object> { { "readOnlyHint", true } }; }
            return d;
        }

        private static Dictionary<string, object> Str(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        private static Dictionary<string, object> Bool(string description)
        {
            return new Dictionary<string, object> { { "type", "boolean" }, { "description", description } };
        }

        private static Dictionary<string, object> Store()
        {
            return new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "personal", "team" } } };
        }
    }
}
