using System;
using System.Collections.Generic;
using System.Diagnostics;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Recipes;
using BIMRadar.Mcp.Shared.Routines;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Server
{
    /// <summary>Where the recipe tools keep things. Tests point it at temporary folders.</summary>
    internal sealed class RecipeEnvironment
    {
        internal Func<McpSettings> Settings = () => new SettingsStore(SettingsStore.DefaultPath()).Load();
        /// <summary>Null = the default personal routines folder; recipes sit beside it.</summary>
        internal string PersonalRoutinesRoot;
        internal Func<IAuditSink> Audit = () => new JsonlAuditLog(JsonlAuditLog.DefaultDirectory());
        internal Func<DateTime> UtcNow = () => DateTime.UtcNow;
    }

    /// <summary>
    /// save_recipe, list_recipes, get_recipe, run_recipe, delete_recipe. Steps are ordinary tool calls on the attached
    /// sessions, so every permission switch, confirmation and undo step of the applications applies unchanged.
    /// </summary>
    internal sealed class RecipeService : IRecipeHost
    {
        private readonly HostClient _revit;
        private readonly HostClient _navisworks;
        private readonly RecipeEnvironment _env;
        private readonly Func<string, Dictionary<string, object>, RecipeCallResult> _serverTool;
        private readonly Func<string, Dictionary<string, object>> _serverSchema;

        internal RecipeService(HostClient revit, HostClient navisworks, RecipeEnvironment env,
            Func<string, Dictionary<string, object>, RecipeCallResult> serverTool, Func<string, Dictionary<string, object>> serverSchema)
        {
            _revit = revit;
            _navisworks = navisworks;
            _env = env;
            _serverTool = serverTool;
            _serverSchema = serverSchema;
        }

        private RecipeCatalog Catalog(McpSettings settings)
        {
            return RecipeCatalog.FromSettings(settings, _env.PersonalRoutinesRoot, _env.UtcNow);
        }

        // ------------------------------------------------------------------ tools

        internal Dictionary<string, object> Save(Dictionary<string, object> args)
        {
            Only(args, "name", "id", "description", "group", "author", "parameters", "steps", "store", "overwrite");
            var d = new RecipeDefinition
            {
                Name = Text(args, "name", true),
                Description = Text(args, "description", false) ?? "",
                Group = Text(args, "group", false) ?? "",
                Author = Text(args, "author", false) ?? Environment.UserName
            };
            d.Id = Text(args, "id", false) ?? RoutineValidation.Slugify(d.Name);
            if (d.Id.Length == 0) { throw new ServerToolException("The name has no letters or digits a-z to make an id from. Give an explicit 'id'."); }
            object v;
            args.TryGetValue("parameters", out v);
            d.Parameters = RecipeJson.ParseParameters(v);
            args.TryGetValue("steps", out v);
            d.Steps = RecipeJson.ParseSteps(v);
            string store = Text(args, "store", false) ?? RoutineStore.Personal;
            bool overwrite = Flag(args, "overwrite", false);

            List<string> problems = RecipeValidation.Validate(d);
            var warnings = new List<object>();
            McpSettings settings = _env.Settings();
            if (problems.Count == 0) { Check(d, settings, problems, warnings); }
            if (problems.Count > 0) { throw new ServerToolException("The recipe was not saved: " + string.Join("; ", problems.ToArray()) + "."); }

            RecipeStore target = Catalog(settings).StoreByName(store);
            RecipeEntry saved = target.Save(d, overwrite);
            Audit("save_recipe", args, "saved " + d.Id + " in the " + target.Label + " store");
            Dictionary<string, object> result = Describe(saved);
            result["saved"] = true;
            if (warnings.Count > 0) { result["warnings"] = warnings; }
            return result;
        }

        internal Dictionary<string, object> List(Dictionary<string, object> args)
        {
            Only(args, "store");
            string store = Text(args, "store", false);
            var items = new List<object>();
            foreach (RecipeEntry e in Catalog(_env.Settings()).List())
            {
                if (store != null && e.Store != store) { continue; }
                var d = new Dictionary<string, object> { { "id", e.Id }, { "store", e.Store } };
                if (e.Definition != null)
                {
                    d["name"] = e.Definition.Name;
                    d["description"] = e.Definition.Description;
                    d["stepCount"] = e.Definition.Steps.Count;
                    var names = new List<object>();
                    foreach (RoutineParameter p in e.Definition.Parameters) { names.Add(p.Name); }
                    d["parameters"] = names;
                    d["updated"] = e.Definition.Updated;
                }
                if (e.Error != null) { d["error"] = e.Error; }
                items.Add(d);
            }
            return new Dictionary<string, object> { { "count", items.Count }, { "recipes", items } };
        }

        internal Dictionary<string, object> Get(Dictionary<string, object> args)
        {
            Only(args, "id", "store");
            return Describe(Find(args, _env.Settings()));
        }

        internal Dictionary<string, object> Run(Dictionary<string, object> args, out bool failed)
        {
            Only(args, "id", "store", "parameters", "dry_run", "acknowledge_risks");
            bool dryRun = Flag(args, "dry_run", true);
            bool acknowledge = Flag(args, "acknowledge_risks", false);
            object v;
            Dictionary<string, object> values = null;
            if (args.TryGetValue("parameters", out v) && v != null)
            {
                values = v as Dictionary<string, object>;
                if (values == null) { throw new ServerToolException("'parameters' must be an object (name to value)."); }
            }
            RecipeEntry entry = Find(args, _env.Settings());
            if (entry.Error != null) { throw new ServerToolException("Recipe '" + entry.Id + "' cannot run: " + entry.Error); }

            // A workflow (routine steps only) runs inside Revit as one undo step, when the add-in can.
            bool olderAddin = false;
            if (StepData.IsWorkflow(entry.Definition))
            {
                // No fallback when Revit cannot be reached: a moment later the step-by-step path could get through and
                // apply the steps one by one although the add-in can run them as one.
                try { _revit.EnsureConnected(); }
                catch (ServerToolException ex) { throw new ServerToolException("Nothing was run: " + ex.Message, ex.Kind); }

                if (_revit.HasTool(McpWorkflow.ToolName)) { return RunWorkflow(entry, values, dryRun, acknowledge, out failed); }
                olderAddin = true;
            }
            if (acknowledge && !olderAddin)
            {
                throw new ServerToolException("'acknowledge_risks' applies only to a workflow (routine steps only) . Nothing was run.");
            }

            Stopwatch watch = Stopwatch.StartNew();
            Dictionary<string, object> result = RecipeRunner.Run(entry.Definition, values, dryRun, this, () => watch.ElapsedMilliseconds);
            result["store"] = entry.Store;
            if (olderAddin)
            {
                result["singleUndo"] = false;
                result["note"] = "The attached Revit add-in has no '" + McpWorkflow.ToolName + "' tool (it is older than this server; update it for one undo step), "
                    + "so the workflow ran step by step, as before. " + result["note"]
                    + (acknowledge ? " 'acknowledge_risks' cannot be passed this way." : "");
            }
            failed = !(bool)result["ok"];
            return result;
        }

        /// <summary>One call, never repeated. No answer is reported as unknown, not as failed.</summary>
        private Dictionary<string, object> RunWorkflow(RecipeEntry entry, Dictionary<string, object> values, bool dryRun, bool acknowledge, out bool failed)
        {
            var args = new Dictionary<string, object> { { "id", entry.Id }, { "store", entry.Store }, { "dry_run", dryRun } };
            if (values != null) { args["parameters"] = values; }
            if (acknowledge) { args["acknowledge_risks"] = true; }
            try
            {
                var result = _revit.Call(McpWorkflow.ToolName, args) as Dictionary<string, object>;
                object ok;
                if (result == null || !result.TryGetValue("ok", out ok) || !(ok is bool))
                {
                    throw new ServerToolException("Revit's answer to " + McpWorkflow.ToolName + " was not understood.") { OutcomeUnknown = true };
                }
                failed = !(bool)ok;
                return result;
            }
            catch (ServerToolException ex)
            {
                if (!ex.OutcomeUnknown) { throw; }
                failed = false;
                return UnknownOutcome(entry.Id, entry.Store, "BIMRadar: " + entry.Definition.Name, dryRun, ex.Message);
            }
        }

        /// <summary>The reply when a workflow was sent to Revit and no final answer came back.</summary>
        internal static Dictionary<string, object> UnknownOutcome(string id, string store, string undoName, bool dryRun, string detail)
        {
            var d = new Dictionary<string, object>
            {
                { "recipe", id }, { "dryRun", dryRun }, { "outcome", "unknown" }, { "detail", detail },
                { "note", "No final answer from Revit: the workflow may still be running or may have finished. This is NOT a reported failure. Do NOT run it again. "
                    + (dryRun ? "It was a preview, so nothing is kept."
                        : "When Revit responds, look for the Undo list entry '" + undoName + "' (or the run_workflow line in the audit log).") }
            };
            if (store != null) { d["store"] = store; }
            return d;
        }

        internal Dictionary<string, object> Delete(Dictionary<string, object> args)
        {
            Only(args, "id", "store");
            McpSettings settings = _env.Settings();
            if (!settings.AllowDelete)
            {
                string text = "'delete_recipe' is disabled. Nothing was deleted. To enable it, " + Switches.TurnOn("allowDelete") + ".";
                Audit("delete_recipe", args, text);
                throw new ServerToolException(text);
            }
            RecipeEntry entry = Find(args, settings);
            string moved = Catalog(settings).StoreByName(entry.Store).MoveToTrash(entry.Id);
            Audit("delete_recipe", args, "moved " + entry.Id + " to " + moved);
            return new Dictionary<string, object> { { "deleted", true }, { "id", entry.Id }, { "store", entry.Store }, { "trashPath", moved } };
        }

        // ------------------------------------------------------------------ steps

        private HostClient Client(string app) { return app == RecipeStep.Navisworks ? _navisworks : _revit; }

        private static Dictionary<string, object> Schema(HostClient client, string tool, out bool readOnly)
        {
            readOnly = false;
            foreach (object t in client.Tools)
            {
                var d = t as Dictionary<string, object>;
                if (d == null || HostClient.ToolName(d) != tool) { continue; }
                object v;
                readOnly = d.TryGetValue("readOnly", out v) && v is bool && (bool)v;
                return d.TryGetValue("inputSchema", out v) ? v as Dictionary<string, object> : null;
            }
            return null;
        }

        private static Dictionary<string, object> Properties(Dictionary<string, object> schema)
        {
            object v;
            return schema != null && schema.TryGetValue("properties", out v) ? v as Dictionary<string, object> : null;
        }

        public RecipeStepInfo Inspect(RecipeStep step)
        {
            if (step.App == RecipeStep.Server)
            {
                Dictionary<string, object> p = Properties(_serverSchema(step.Tool));
                return new RecipeStepInfo { SupportsDryRun = p != null && p.ContainsKey("dry_run"), ReadOnly = step.Tool == "list_sessions" };
            }
            HostClient client = Client(step.App);
            try { client.EnsureConnected(); }
            catch (ServerToolException ex) { return new RecipeStepInfo { Problem = ex.Message }; }
            string tool = step.IsRoutine ? "run_routine" : step.Tool;
            if (!client.HasTool(tool)) { return new RecipeStepInfo { Problem = Missing(client, tool) }; }
            bool readOnly;
            Dictionary<string, object> props = Properties(Schema(client, tool, out readOnly));
            return new RecipeStepInfo { SupportsDryRun = step.IsRoutine || (props != null && props.ContainsKey("dry_run")), ReadOnly = readOnly };
        }

        private static string Missing(HostClient client, string tool)
        {
            return "the attached " + client.App.Name + " session has no tool '" + tool + "'."
                + (string.IsNullOrEmpty(client.ToolsNote) ? "" : " " + client.ToolsNote);
        }

        public RecipeCallResult Call(RecipeStep step, Dictionary<string, object> arguments)
        {
            try
            {
                if (step.App == RecipeStep.Server) { return _serverTool(step.Tool, arguments); }
                string tool = step.Tool;
                if (step.IsRoutine)
                {
                    tool = "run_routine";
                    var wrapped = new Dictionary<string, object> { { "id", step.Routine } };
                    if (step.Store != null) { wrapped["store"] = step.Store; }
                    wrapped["dry_run"] = arguments["dry_run"];
                    arguments.Remove("dry_run");
                    wrapped["parameters"] = arguments;
                    arguments = wrapped;
                }
                object data = Client(step.App).Call(tool, arguments);
                // An applied run nests what the routine returned one level down; lift it, so that
                // {{steps.N.result.value...}} means the same in a preview, an applied run and a workflow in Revit.
                if (step.IsRoutine) { data = StepData.Lift(data as Dictionary<string, object>) ?? data; }
                var call = new RecipeCallResult { Data = data };
                // A routine or script that fails reports ok=false instead of an error.
                var d = data as Dictionary<string, object>;
                object ok;
                if (d != null && d.TryGetValue("ok", out ok) && ok is bool && !(bool)ok)
                {
                    object why;
                    call.Error = d.TryGetValue("error", out why) && why is string ? (string)why : "the tool reported ok=false (see result)";
                }
                return call;
            }
            catch (ServerToolException ex) { return new RecipeCallResult { Error = ex.Message }; }
        }

        /// <summary>For save_recipe: what can be checked against the attached sessions and the routine stores.</summary>
        private void Check(RecipeDefinition d, McpSettings settings, List<string> problems, List<object> warnings)
        {
            RoutineCatalog routines = RoutineCatalog.FromSettings(settings, _env.PersonalRoutinesRoot, _env.UtcNow);
            var unattached = new List<string>();
            for (int i = 0; i < d.Steps.Count; i++)
            {
                RecipeStep step = d.Steps[i];
                string who = "step " + (i + 1) + ": ";
                Dictionary<string, object> schema = null;
                if (step.IsRoutine)
                {
                    RoutineEntry routine = null;
                    try { routine = routines.Find(step.Routine, step.Store); }
                    catch (RoutineException ex) { problems.Add(who + ex.Message); continue; }
                    if (routine == null || routine.Definition == null)
                    {
                        warnings.Add(who + "there is no usable routine '" + step.Routine + "' yet.");
                    }
                    else
                    {
                        var names = new HashSet<string>(StringComparer.Ordinal);
                        foreach (RoutineParameter p in routine.Definition.Parameters) { names.Add(p.Name); }
                        foreach (string key in step.Arguments.Keys)
                        {
                            if (!names.Contains(key)) { problems.Add(who + "routine '" + step.Routine + "' has no parameter '" + key + "'"); }
                        }
                    }
                }
                if (step.App == RecipeStep.Server) { schema = _serverSchema(step.Tool); }
                else
                {
                    HostClient client = Client(step.App);
                    try { client.EnsureConnected(); }
                    catch (ServerToolException)
                    {
                        if (!unattached.Contains(client.App.Name)) { unattached.Add(client.App.Name); }
                        continue;
                    }
                    string tool = step.IsRoutine ? "run_routine" : step.Tool;
                    if (!client.HasTool(tool)) { problems.Add(who + Missing(client, tool)); continue; }
                    bool readOnly;
                    if (!step.IsRoutine) { schema = Schema(client, tool, out readOnly); }
                }
                Dictionary<string, object> known = step.IsRoutine ? null : Properties(schema);
                if (known == null) { continue; }
                foreach (string key in step.Arguments.Keys)
                {
                    if (!known.ContainsKey(key)) { warnings.Add(who + "'" + step.Tool + "' does not list an argument '" + key + "'."); }
                }
            }
            foreach (string app in unattached) { warnings.Add("No " + app + " session is attached, so its tools were not checked."); }
        }

        // ------------------------------------------------------------------ helpers

        private RecipeEntry Find(Dictionary<string, object> args, McpSettings settings)
        {
            string id = Text(args, "id", true);
            RecipeEntry e = Catalog(settings).Find(id, Text(args, "store", false));
            if (e == null) { throw new ServerToolException("There is no recipe '" + id + "'. Use list_recipes."); }
            return e;
        }

        private static Dictionary<string, object> Describe(RecipeEntry e)
        {
            Dictionary<string, object> d = e.Definition != null
                ? RecipeJson.ToDictionary(e.Definition)
                : new Dictionary<string, object> { { "id", e.Id }, { "error", e.Error } };
            d["store"] = e.Store;
            return d;
        }

        private void Audit(string tool, Dictionary<string, object> args, string summary)
        {
            object id;
            var brief = new Dictionary<string, object>();
            if (args.TryGetValue("id", out id) || args.TryGetValue("name", out id)) { brief["recipe"] = id; }
            _env.Audit().Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = Environment.UserName, Model = "", Tool = tool,
                Arguments = brief, DryRun = false, Status = "recipe", Summary = summary
            });
        }

        private static void Only(Dictionary<string, object> args, params string[] known)
        {
            foreach (string key in args.Keys)
            {
                if (Array.IndexOf(known, key) < 0) { throw new ServerToolException("Unknown argument '" + key + "'. Expected: " + string.Join(", ", known) + "."); }
            }
        }

        private static string Text(Dictionary<string, object> args, string name, bool required)
        {
            object v;
            if (args.TryGetValue(name, out v) && v != null)
            {
                var s = v as string;
                if (s == null) { throw new ServerToolException("'" + name + "' must be a string."); }
                if (s.Trim().Length > 0) { return s.Trim(); }
            }
            if (required) { throw new ServerToolException("'" + name + "' is required."); }
            return null;
        }

        private static bool Flag(Dictionary<string, object> args, string name, bool fallback)
        {
            object v;
            if (!args.TryGetValue(name, out v) || v == null) { return fallback; }
            if (v is bool) { return (bool)v; }
            throw new ServerToolException("'" + name + "' must be true or false.");
        }
    }
}
