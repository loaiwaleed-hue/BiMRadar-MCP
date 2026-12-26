using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Recipes
{
    /// <summary>What the runner needs to know about a step before running anything.</summary>
    public sealed class RecipeStepInfo
    {
        public bool SupportsDryRun;
        public bool ReadOnly;
        /// <summary>Non-null: the step cannot run (tool missing, application not attached).</summary>
        public string Problem;
    }

    public sealed class RecipeCallResult
    {
        public object Data;
        /// <summary>Non-null: the step failed.</summary>
        public string Error;
    }

    /// <summary>How steps are carried out. The server implements it over the attached sessions; tests fake it.</summary>
    public interface IRecipeHost
    {
        RecipeStepInfo Inspect(RecipeStep step);
        RecipeCallResult Call(RecipeStep step, Dictionary<string, object> arguments);
    }

    /// <summary>Runs the steps in order, without any AI, and stops at the first one that fails.</summary>
    public static class RecipeRunner
    {
        public const string Ok = "ok";
        public const string Failed = "failed";
        public const string Skipped = "skipped";
        public const string NotRun = "not_run";

        private const int MaxEchoChars = 30000;

        /// <summary>Parameter values checked against the recipe's definitions; unlike routines, lengths stay in mm.</summary>
        public static BindResult Bind(RecipeDefinition recipe, IDictionary<string, object> given)
        {
            var definitions = new List<RoutineParameter>();
            foreach (RoutineParameter p in recipe.Parameters)
            {
                if (p.Type != RoutineParamType.LengthMm) { definitions.Add(p); continue; }
                definitions.Add(new RoutineParameter
                {
                    Name = p.Name, Type = RoutineParamType.Number, Default = p.Default, Required = p.Required, Min = p.Min, Max = p.Max
                });
            }
            return ParameterBinder.Bind(definitions, given);
        }

        /// <param name="clockMs">Milliseconds from any fixed point.</param>
        public static Dictionary<string, object> Run(RecipeDefinition recipe, IDictionary<string, object> given, bool dryRun,
            IRecipeHost host, Func<long> clockMs)
        {
            List<string> problems = RecipeValidation.Validate(recipe);
            if (problems.Count > 0) { throw new RecipeException("The recipe is not valid: " + string.Join("; ", problems.ToArray())); }
            BindResult bound = Bind(recipe, given);
            if (!bound.Ok) { throw new RecipeException("Nothing was run: " + string.Join("; ", bound.Errors.ToArray())); }

            // A step that needs the result of a switched-off step would be silently left out, so it is refused up front.
            for (int i = 0; i < recipe.Steps.Count; i++)
            {
                if (recipe.Steps[i].Disabled) { continue; }
                foreach (RecipeReference r in Placeholders.All(recipe.Steps[i].Arguments))
                {
                    if (r.Step > 0 && recipe.Steps[r.Step - 1].Disabled)
                    {
                        problems.Add("step " + (i + 1) + ": uses the result of step " + r.Step + ", which is switched off");
                        break;
                    }
                }
            }

            // Every step is looked up before the first one runs, so a missing tool does not leave the work half done.
            var infos = new List<RecipeStepInfo>();
            for (int i = 0; i < recipe.Steps.Count; i++)
            {
                RecipeStepInfo info = recipe.Steps[i].Disabled ? new RecipeStepInfo() : host.Inspect(recipe.Steps[i]);
                if (info.Problem != null) { problems.Add("step " + (i + 1) + ": " + info.Problem); }
                infos.Add(info);
            }
            if (problems.Count > 0) { throw new RecipeException("Nothing was run: " + string.Join("; ", problems.ToArray())); }

            long started = clockMs();
            var results = new object[recipe.Steps.Count];
            var skipped = new bool[recipe.Steps.Count];
            var rows = new List<object>();
            bool failed = false;
            for (int i = 0; i < recipe.Steps.Count; i++)
            {
                RecipeStep step = recipe.Steps[i];
                var row = new Dictionary<string, object> { { "step", i + 1 } };
                if (step.IsRoutine) { row["routine"] = step.Routine; } else { row["tool"] = step.Tool; }
                row["app"] = step.App;
                rows.Add(row);
                if (failed) { row["status"] = NotRun; continue; }
                if (step.Disabled)
                {
                    skipped[i] = true;
                    row["status"] = Skipped;
                    row["reason"] = "the step is switched off";
                    continue;
                }

                string skip = null;
                Dictionary<string, object> arguments = null;
                try
                {
                    bool empty = false;
                    arguments = Placeholders.Resolve(step.Arguments, (RecipeReference r, out object value) =>
                    {
                        if (r.Step == 0) { return bound.Values.TryGetValue(r.Parameter, out value); }
                        if (skipped[r.Step - 1]) { throw new UnresolvedException(r, "step " + r.Step + " was skipped"); }
                        if (!Placeholders.TryFollow(results[r.Step - 1], r.Path, out value))
                        {
                            throw new UnresolvedException(r, "the result of step " + r.Step + " has no value '" + r.Text + "'");
                        }
                        var list = value as List<object>;
                        if (list != null && list.Count == 0) { empty = true; }
                        return true;
                    });
                    if (empty && step.SkipIfEmpty) { skip = "a list from an earlier step is empty"; }
                }
                catch (UnresolvedException ex)
                {
                    int from = ex.Reference.Step;
                    // A preview produces no results to pass on, and what was skipped produces none either.
                    if (from > 0 && (skipped[from - 1] || dryRun))
                    {
                        skip = ex.Message + (skipped[from - 1] ? "" : " (a preview does not produce it)");
                    }
                    else { failed = Fail(row, ex.Message); continue; }
                }

                RecipeStepInfo info = infos[i];
                if (skip == null && dryRun && !info.SupportsDryRun && !info.ReadOnly) { skip = "this tool cannot be previewed"; }
                if (skip != null)
                {
                    skipped[i] = true;
                    row["status"] = Skipped;
                    row["reason"] = skip;
                    continue;
                }

                if (info.SupportsDryRun)
                {
                    if (dryRun) { arguments["dry_run"] = true; }
                    else if (!arguments.ContainsKey("dry_run")) { arguments["dry_run"] = false; }
                }
                row["arguments"] = Echo(arguments);

                long before = clockMs();
                RecipeCallResult call;
                try { call = host.Call(step, arguments); }
                catch (Exception ex) { call = new RecipeCallResult { Error = ex.Message }; }
                row["elapsedMs"] = clockMs() - before;

                // As parsed JSON, so that paths into the result behave the same whoever produced it.
                results[i] = call.Data == null ? null : Json.Parse(Json.Serialize(call.Data));
                if (results[i] != null) { row["result"] = Echo(results[i]); }
                if (call.Error != null) { failed = Fail(row, call.Error); continue; }
                row["status"] = Ok;
            }

            var values = new Dictionary<string, object>();
            foreach (var kv in bound.Values) { values[kv.Key] = kv.Value; }
            return new Dictionary<string, object>
            {
                { "recipe", recipe.Id }, { "dryRun", dryRun }, { "ok", !failed }, { "parameters", values }, { "steps", rows },
                { "elapsedMs", clockMs() - started },
                { "note", dryRun
                    ? "Preview: every step that supports dry_run was called with dry_run=true; steps that need an applied result were skipped."
                        + " When applied, each Revit step is its own undo step."
                    : "Each step is its own undo step in its application (each Revit step is a separate Ctrl+Z); one Ctrl+Z does not revert the whole recipe."
                        + (failed ? " Steps before the failed one stay applied." : "") }
            };
        }

        private static bool Fail(Dictionary<string, object> row, string error)
        {
            row["status"] = Failed;
            row["error"] = error;
            return true;
        }

        /// <summary>Large values are named, not repeated, so the reply stays readable.</summary>
        internal static object Echo(object value)
        {
            int length = Json.Serialize(value).Length;
            if (length <= MaxEchoChars) { return value; }
            var d = new Dictionary<string, object> { { "truncated", true }, { "characters", length } };
            var map = value as Dictionary<string, object>;
            if (map != null) { d["keys"] = new List<object>(new List<string>(map.Keys).ToArray()); }
            return d;
        }
    }
}
