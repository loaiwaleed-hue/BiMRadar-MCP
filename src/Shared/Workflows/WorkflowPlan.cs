using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>One step as it will run: the routine exactly as it was read when the plan was made.</summary>
    public sealed class WorkflowStepPlan
    {
        /// <summary>1-based, as the person sees it.</summary>
        public int Number;
        public RecipeStep Step;
        /// <summary>Null when the step is switched off or its routine cannot be used.</summary>
        public RoutineEntry Routine;

        public bool Enabled { get { return !Step.Disabled; } }
        public string Name { get { return Routine != null ? Routine.DisplayName : Step.Routine ?? Step.Tool; } }
        public string Title { get { return "Step " + Number + " (" + Name + ")"; } }
    }

    /// <summary>Everything that is known about a workflow before anything runs. Run it only when <see cref="Problems"/> is empty.</summary>
    public sealed class WorkflowPlan
    {
        public RecipeDefinition Recipe;
        public readonly List<WorkflowStepPlan> Steps = new List<WorkflowStepPlan>();
        public readonly List<string> Problems = new List<string>();
        /// <summary>The "ask me at start" values that switched-on steps use.</summary>
        public readonly List<RoutineParameter> Questions = new List<RoutineParameter>();
        public bool ModifiesModel;

        public bool Ok { get { return Problems.Count == 0; } }
        public string UndoName { get { return WriteRunner<object>.UndoPrefix + Recipe.Name; } }
    }

    /// <summary>Checks a workflow against the routines as they are now: missing or changed routines are found here.</summary>
    public static class WorkflowPlanner
    {
        /// <param name="find">Returns the routine for (id, store), null when there is none; may throw <see cref="RoutineException"/>.</param>
        public static WorkflowPlan Prepare(RecipeDefinition recipe, Func<string, string, RoutineEntry> find)
        {
            var plan = new WorkflowPlan { Recipe = recipe };
            List<string> invalid = RecipeValidation.Validate(recipe);
            if (invalid.Count > 0)
            {
                plan.Problems.AddRange(invalid);
                return plan;
            }

            var asked = new HashSet<string>(StringComparer.Ordinal);
            int enabled = 0;
            for (int i = 0; i < recipe.Steps.Count; i++)
            {
                var sp = new WorkflowStepPlan { Number = i + 1, Step = recipe.Steps[i] };
                plan.Steps.Add(sp);
                if (sp.Step.Disabled) { continue; }
                enabled++;
                if (!sp.Step.IsRoutine)
                {
                    plan.Problems.Add(sp.Title + ": is not a routine, so only Claude can run this recipe.");
                    continue;
                }
                RoutineEntry entry;
                try { entry = find(sp.Step.Routine, sp.Step.Store); }
                catch (RoutineException ex) { plan.Problems.Add(sp.Title + ": " + ex.Message); continue; }
                if (entry == null) { plan.Problems.Add(sp.Title + ": the routine is missing (it was deleted or renamed)."); continue; }
                if (!entry.IsValid) { plan.Problems.Add(sp.Title + ": the routine is damaged: " + entry.Error); continue; }
                sp.Routine = entry;
                if (entry.Definition.ModifiesModel) { plan.ModifiesModel = true; }
                CheckStep(plan, sp);
                foreach (RecipeReference r in Placeholders.All(sp.Step.Arguments))
                {
                    if (r.Step == 0) { asked.Add(r.Parameter); }
                }
            }
            if (enabled == 0) { plan.Problems.Add("Every step is switched off."); }
            foreach (RoutineParameter p in recipe.Parameters) { if (asked.Contains(p.Name)) { plan.Questions.Add(p); } }
            return plan;
        }

        private static void CheckStep(WorkflowPlan plan, WorkflowStepPlan sp)
        {
            var defined = new Dictionary<string, RoutineParameter>(StringComparer.Ordinal);
            foreach (RoutineParameter p in sp.Routine.Definition.Parameters) { defined[p.Name] = p; }

            foreach (KeyValuePair<string, object> arg in sp.Step.Arguments)
            {
                RoutineParameter p;
                if (!defined.TryGetValue(arg.Key, out p))
                {
                    plan.Problems.Add(sp.Title + ": the routine no longer has a parameter '" + arg.Key + "'. Edit the workflow.");
                    continue;
                }
                List<RecipeReference> refs = Placeholders.All(arg.Value);
                foreach (RecipeReference r in refs)
                {
                    if (r.Step > 0 && plan.Recipe.Steps[r.Step - 1].Disabled)
                    {
                        plan.Problems.Add(sp.Title + ": '" + p.Name + "' uses the result of step " + r.Step + ", which is switched off.");
                    }
                }
                if (refs.Count == 0)
                {
                    object converted; string error;
                    if (!ParameterBinder.TryConvert(p, arg.Value, out converted, out error))
                    {
                        plan.Problems.Add(sp.Title + ": the value of '" + p.Name + "' no longer fits: " + error + ".");
                    }
                }
                else if (refs.Count == 1 && refs[0].Step == 0 && IsWhole(arg.Value, refs[0]))
                {
                    RoutineParameter question = plan.Recipe.Parameters.Find(q => q.Name == refs[0].Parameter);
                    if (question == null) { continue; }
                    string problem = Incompatible(question, p);
                    if (problem != null) { plan.Problems.Add(sp.Title + ": the question '" + question.Name + "' does not fit '" + p.Name + "': " + problem + "."); }
                    else if (p.Required && p.Default == null && !question.Required && question.Default == null)
                    {
                        plan.Problems.Add(sp.Title + ": '" + p.Name + "' is required, but the question '" + question.Name + "' may be left empty.");
                    }
                }
            }
            foreach (RoutineParameter p in sp.Routine.Definition.Parameters)
            {
                if (p.Required && p.Default == null && !sp.Step.Arguments.ContainsKey(p.Name))
                {
                    plan.Problems.Add(sp.Title + ": '" + p.Name + "' needs a value.");
                }
            }
        }

        private static bool IsWhole(object value, RecipeReference r)
        {
            var s = value as string;
            if (s == null) { return false; }
            List<object> parts = Placeholders.Split(s);
            return parts.Count == 1 && parts[0] is RecipeReference;
        }

        /// <summary>Why the answer to a question cannot be passed to this parameter; null when it can.</summary>
        public static string Incompatible(RoutineParameter question, RoutineParameter target)
        {
            RoutineParamType from = question.Type, to = target.Type;
            if (to == RoutineParamType.Choice)
            {
                if (from != RoutineParamType.Choice) { return from == RoutineParamType.String ? null : "it is not one of the choices"; }
                foreach (string o in question.Options)
                {
                    if (!target.Options.Exists(x => string.Equals(x, o, StringComparison.OrdinalIgnoreCase))) { return "'" + o + "' is no longer one of the choices"; }
                }
                return null;
            }
            if (from == to || to == RoutineParamType.String) { return null; }
            if (to == RoutineParamType.Number && (from == RoutineParamType.Integer || from == RoutineParamType.LengthMm)) { return null; }
            if (to == RoutineParamType.ElementIds && from == RoutineParamType.ElementId) { return null; }
            return "the types differ (" + ParameterTable.FriendlyName(from) + " and " + ParameterTable.FriendlyName(to) + ")";
        }
    }
}
