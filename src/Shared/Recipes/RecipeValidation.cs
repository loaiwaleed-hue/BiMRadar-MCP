using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Recipes
{
    /// <summary>Everything that can be checked about a recipe without a running application.</summary>
    public static class RecipeValidation
    {
        public const int MaxSteps = 30;
        public const int MaxJsonChars = 200000;

        /// <summary>Tools of the server that a step may call.</summary>
        public static readonly string[] ServerTools = { "clash_to_revit", "list_sessions" };

        /// <summary>
        /// Never steps: code (it would take placeholder text into a script and skip the compile and permission check of
        /// save_routine - use a routine step), routine and recipe management, and the server's plumbing.
        /// </summary>
        private static readonly string[] Forbidden =
        {
            "run_code", "save_routine", "delete_routine", "run_routine", "run_workflow",
            "save_recipe", "list_recipes", "get_recipe", "run_recipe", "delete_recipe",
            "attach_session", "call_revit_tool", "call_navisworks_tool", "list_revit_tools", "list_navisworks_tools"
        };

        private static readonly Regex ToolName = new Regex("^[a-z][a-z0-9_]{0,63}$", RegexOptions.CultureInvariant);

        /// <summary>All problems (empty list = fine).</summary>
        public static List<string> Validate(RecipeDefinition d)
        {
            var p = new List<string>();
            if (d == null) { p.Add("no recipe"); return p; }

            // Id, name, text limits and parameter definitions follow the routine rules exactly.
            p.AddRange(RoutineValidation.Validate(new RoutineDefinition
            {
                Id = d.Id, Name = d.Name, Description = d.Description, Group = d.Group, Author = d.Author, Created = d.Created, Updated = d.Updated,
                Parameters = d.Parameters, Code = "-"
            }));

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (RoutineParameter param in d.Parameters)
            {
                if (param == null || param.Name == null) { continue; }
                if (param.Name == "steps") { p.Add("a parameter cannot be called 'steps'"); }
                names.Add(param.Name);
            }

            if (d.Steps == null || d.Steps.Count == 0) { p.Add("a recipe needs at least one step"); return p; }
            if (d.Steps.Count > MaxSteps) { p.Add("a recipe can have at most " + MaxSteps + " steps"); return p; }
            for (int i = 0; i < d.Steps.Count; i++) { Step(d.Steps[i], i + 1, names, p); }
            if (p.Count == 0 && RecipeJson.ToJson(d).Length > MaxJsonChars) { p.Add("the recipe is larger than " + MaxJsonChars + " characters"); }
            return p;
        }

        private static void Step(RecipeStep s, int number, HashSet<string> parameters, List<string> p)
        {
            string who = "step " + number + ": ";
            if (s == null) { p.Add(who + "empty"); return; }
            if ((s.Tool == null) == (s.Routine == null)) { p.Add(who + "needs either 'tool' or 'routine'"); return; }
            if (s.IsRoutine)
            {
                string slug = RoutineValidation.SlugProblem(s.Routine);
                if (slug != null) { p.Add(who + "routine: " + slug); }
                if (s.App != RecipeStep.Revit) { p.Add(who + "a routine runs in revit"); }
                if (s.Store != null && s.Store != RoutineStore.Personal && s.Store != RoutineStore.Team) { p.Add(who + "store must be personal or team"); }
            }
            else
            {
                if (s.Store != null) { p.Add(who + "'store' only applies to a routine step"); }
                if (!ToolName.IsMatch(s.Tool)) { p.Add(who + "not a tool name (placeholders are not allowed here)"); }
                else if (Array.IndexOf(Forbidden, s.Tool) >= 0)
                {
                    p.Add(who + "'" + s.Tool + "' cannot be a recipe step" + (s.Tool.Contains("code") || s.Tool == "run_routine" ? "; use a routine step" : ""));
                }
                if (s.App != RecipeStep.Revit && s.App != RecipeStep.Navisworks && s.App != RecipeStep.Server)
                {
                    p.Add(who + "app must be revit, navisworks or server");
                }
                else if (s.App == RecipeStep.Server && Array.IndexOf(ServerTools, s.Tool) < 0)
                {
                    p.Add(who + "the server tools a step can call are " + string.Join(", ", ServerTools));
                }
            }

            try
            {
                foreach (RecipeReference r in Placeholders.All(s.Arguments))
                {
                    if (r.Step == 0 && !parameters.Contains(r.Parameter)) { p.Add(who + "{{" + r.Parameter + "}} is not a parameter of this recipe"); }
                    if (r.Step >= number) { p.Add(who + "{{" + r.Text + "}} refers to a step that has not run yet"); }
                }
            }
            catch (RecipeException ex) { p.Add(who + ex.Message); }
        }
    }
}
