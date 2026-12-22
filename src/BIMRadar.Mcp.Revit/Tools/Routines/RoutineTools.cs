using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Routines;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.Tools.RoutineTools
{
    /// <summary>Tools whose permission sentence is not the generic one for their level (save and delete do not touch the model).</summary>
    internal interface ICustomPermission
    {
        string PermissionText { get; }
        bool IsEnabled(McpSettings settings);
    }

    internal static class RoutineToolSupport
    {
        internal static readonly RoutineService Service = new RoutineService();

        internal static string ModelTitle(UIApplication app)
        {
            try { return app.ActiveUIDocument != null ? app.ActiveUIDocument.Document.Title : "(no document)"; }
            catch (Exception) { return "(no document)"; }
        }

        internal static string Id(Dictionary<string, object> args)
        {
            return Arg.Text(args, "id", true);
        }

        internal static string StoreName(Dictionary<string, object> args, bool required)
        {
            string s = Arg.Text(args, "store", false);
            if (s == null) { return required ? RoutineStore.Personal : null; }
            if (s != RoutineStore.Personal && s != RoutineStore.Team)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'store' must be 'personal' or 'team'.");
            }
            return s;
        }

        internal static Dictionary<string, object> StoreInfo(RoutineStore s)
        {
            var d = new Dictionary<string, object>();
            d["path"] = s.Root;
            d["exists"] = s.RootExists;
            string reason;
            bool w = s.IsWritable(out reason);
            d["writable"] = w;
            if (!w && reason != null) { d["readOnlyReason"] = reason; }
            return d;
        }

        internal static Dictionary<string, object> StoreProperty(string description)
        {
            var d = Schema.Str(description);
            d["enum"] = new List<object> { "personal", "team" };
            return d;
        }

        /// <summary>Failure to find or to address one routine becomes an invalid-params error with the store's own message.</summary>
        internal static RoutineEntry Find(RoutineService svc, string id, string store)
        {
            try { return svc.Get(id, store); }
            catch (RoutineException ex) { throw new RpcException(ErrorCodes.InvalidParams, ex.Message); }
        }

        internal static string ParametersHelp
        {
            get
            {
                return "Each parameter: {name, type, default, description, required, options (choice only), min, max (number, integer, length_mm)}. "
                     + "Types: string, number, integer, bool, length_mm (the person types millimetres; the script receives Revit's internal unit, feet), "
                     + "element_id (one whole number), element_ids (a list of whole numbers), choice (one of options). Names are plain identifiers (letters, digits, underscore). "
                     + "The script reads them with Param<T>(\"name\", fallback) or parameters[\"name\"]; a value that was not given takes the default, and a required parameter without a default must be given.";
            }
        }
    }

    // ====================================================================== list_routines

    internal sealed class ListRoutines : ITool
    {
        public string Name { get { return "list_routines"; } }
        public bool ReadOnly { get { return true; } }
        public PermissionLevel Level { get { return PermissionLevel.Read; } }
        public bool Irreversible { get { return false; } }

        public string Description
        {
            get
            {
                return "Lists the saved routines (reusable, parameterised automations) from the personal store and, when configured, the team store: id, name, group, description, "
                     + "modifiesModel, store ('personal' or 'team'), whether that store is writable, author, updated, parameter count and, for a damaged routine, the error. "
                     + "The same id may appear in both stores (labelled by store; neither hides the other). Routines run without any AI once saved: use run_routine, or the ribbon.";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["store"] = RoutineToolSupport.StoreProperty("Only this store. Default: both.");
                props["group"] = Schema.Str("Only routines of this group (case-insensitive).");
                return new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "additionalProperties", false } };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Arg.Only(arguments, new[] { "store", "group" });
            string store = RoutineToolSupport.StoreName(arguments, false);
            string group = Arg.Text(arguments, "group", false);
            RoutineService svc = RoutineToolSupport.Service;

            var items = new List<object>();
            int errors = 0;
            foreach (RoutineEntry e in svc.List())
            {
                if (store != null && e.Store != store) { continue; }
                if (group != null && (e.Definition == null || !string.Equals(e.Definition.GroupOrDefault, group, StringComparison.OrdinalIgnoreCase))) { continue; }
                var d = new Dictionary<string, object>();
                d["id"] = e.Id;
                d["store"] = e.Store;
                d["writable"] = e.StoreWritable;
                if (e.Definition != null)
                {
                    d["name"] = e.Definition.Name;
                    d["group"] = e.Definition.GroupOrDefault;
                    d["description"] = e.Definition.Description;
                    d["modifiesModel"] = e.Definition.ModifiesModel;
                    d["author"] = e.Definition.Author;
                    d["updated"] = e.Definition.Updated;
                    d["parameterCount"] = e.Definition.Parameters.Count;
                }
                else { d["name"] = e.Id; }
                if (e.Error != null) { d["error"] = e.Error; errors++; }
                items.Add(d);
            }

            RoutineCatalog cat = svc.Catalog;
            var stores = new Dictionary<string, object>();
            stores["personal"] = RoutineToolSupport.StoreInfo(cat.Personal);
            if (cat.HasTeam) { stores["team"] = RoutineToolSupport.StoreInfo(cat.TeamStore); }

            var result = new Dictionary<string, object>();
            result["tool"] = Name;
            result["count"] = items.Count;
            result["routines"] = items;
            result["stores"] = stores;
            IList<string> notes = svc.Notes();
            if (notes.Count > 0) { var nl = new List<object>(); foreach (string n in notes) { nl.Add(n); } result["notes"] = nl; }
            if (errors > 0) { result["damaged"] = errors; }
            result["note"] = items.Count == 0
                ? "No routines saved yet. Ask for one to be created with save_routine."
                : "Use get_routine for the code and parameters, run_routine to run one (dry_run defaults to true).";
            return result;
        }
    }

    // ====================================================================== get_routine

    internal sealed class GetRoutine : ITool
    {
        public string Name { get { return "get_routine"; } }
        public bool ReadOnly { get { return true; } }
        public PermissionLevel Level { get { return PermissionLevel.Read; } }
        public bool Irreversible { get { return false; } }

        public string Description
        {
            get { return "Returns one saved routine: its metadata, its parameter definitions and its C# code (the body of a script, same shape as run_code). Use it before editing a routine with save_routine."; }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["id"] = Schema.Str("The routine id (from list_routines).");
                props["store"] = RoutineToolSupport.StoreProperty("Needed only when the same id exists in both stores.");
                return new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "required", new List<object> { "id" } }, { "additionalProperties", false } };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Arg.Only(arguments, new[] { "id", "store" });
            string id = RoutineToolSupport.Id(arguments);
            RoutineEntry e = RoutineToolSupport.Find(RoutineToolSupport.Service, id, RoutineToolSupport.StoreName(arguments, false));
            if (e == null) { throw new RpcException(ErrorCodes.InvalidParams, "There is no routine '" + id + "'. Use list_routines to see the saved ones."); }
            Dictionary<string, object> d = RoutineService.Describe(e, true);
            d["tool"] = Name;
            return d;
        }
    }

    // ====================================================================== save_routine

    internal sealed class SaveRoutine : ITool, ICustomPermission
    {
        private static readonly string[] Allowed = { "id", "name", "description", "group", "author", "code", "modifies_model", "parameters", "store", "overwrite" };

        public string Name { get { return "save_routine"; } }
        public bool ReadOnly { get { return false; } }
        public PermissionLevel Level { get { return PermissionLevel.RunCode; } }
        public bool Irreversible { get { return false; } }

        public string PermissionText
        {
            get
            {
                return "Permission: run_code (needs the switch '" + Switches.RunCode + "' in " + Switches.Where + ", because a saved routine is code that will run later; saving itself runs nothing and never touches the model; "
                     + "a refused call saves nothing). Replacing an existing routine also needs overwrite=true; the replaced version is kept in the store's .trash folder.";
            }
        }

        public bool IsEnabled(McpSettings s) { return s.AllowRunCode; }

        public string Description
        {
            get
            {
                return "Saves a reusable routine: C# code plus parameter definitions plus metadata, so the user can run it again from the BIMRadar ribbon without Claude. "
                     + "The code is compiled first (the same engine as run_code); if it does not compile nothing is saved and the errors come back with line numbers. "
                     + "CODE SHAPE is exactly run_code's: 'code' is the BODY of a method returning object; available names doc, uidoc, uiapp, app, parameters, Param<T>(\"name\", fallback), Id(long), Output.WriteLine(...); "
                     + "no own Transaction or TransactionGroup (the engine opens one named 'BIMRadar: <routine name>'). Revit lengths are in feet. "
                     + "Set modifies_model=true only when the routine is meant to change the model; otherwise it always runs rolled back. "
                     + "PARAMETERS: " + RoutineToolSupport.ParametersHelp + " "
                     + "The routine id is a slug (lower-case letters, digits, hyphens); when omitted it is made from the name (a name without Latin letters needs an explicit id). "
                     + "Saves to the personal store by default; store='team' works only when the user configured teamRoutinesFolder and can write there. "
                     + "An existing id is replaced only with overwrite=true. The result lists the routine's parameters so you can tell the user what the ribbon will ask for.";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["name"] = Schema.Str("Display name (one line, at most 80 characters). It also names the undo step.");
                props["id"] = Schema.Str("Slug: lower-case letters, digits and single hyphens, at most 64 characters. Optional: made from the name.");
                props["description"] = Schema.Str("What the routine does, for the person who sees it in the ribbon list.");
                props["group"] = Schema.Str("Heading in the ribbon dropdown, for example 'Doors' (at most 40 characters). Default 'General'.");
                props["author"] = Schema.Str("Who wrote it. Default: the Windows user name.");
                props["code"] = Schema.Str("The C# script body (see the tool description). Line numbers in compile errors refer to this text.");
                props["modifies_model"] = Schema.Bool("true only when the routine changes the model. false (default): it always runs rolled back.", false);
                props["parameters"] = new Dictionary<string, object>
                {
                    { "type", "array" },
                    { "description", "Parameter definitions. " + RoutineToolSupport.ParametersHelp },
                    { "items", new Dictionary<string, object>
                        {
                            { "type", "object" },
                            { "properties", new Dictionary<string, object>
                                {
                                    { "name", Schema.Str("Identifier.") },
                                    { "type", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object>(RoutineParameter.TypeNames) } } },
                                    { "description", Schema.Str("Shown next to the field.") },
                                    { "required", new Dictionary<string, object> { { "type", "boolean" } } },
                                    { "default", new Dictionary<string, object> { { "description", "Default value (for length_mm in millimetres)." } } },
                                    { "options", new Dictionary<string, object> { { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } } } },
                                    { "min", new Dictionary<string, object> { { "type", "number" } } },
                                    { "max", new Dictionary<string, object> { { "type", "number" } } }
                                }
                            },
                            { "required", new List<object> { "name" } }
                        }
                    }
                };
                props["store"] = RoutineToolSupport.StoreProperty("Where to save. Default 'personal'.");
                props["overwrite"] = Schema.Bool("true to replace a routine that already has this id (the old version is kept in .trash).", false);
                return new Dictionary<string, object>
                {
                    { "type", "object" }, { "properties", props },
                    { "required", new List<object> { "name", "code" } }, { "additionalProperties", false }
                };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Arg.Only(arguments, Allowed);
            string model = RoutineToolSupport.ModelTitle(app);
            var audit = new Dictionary<string, object>();

            // Parse. Nothing is written and no code is compiled until every argument is understood.
            RoutineDefinition def = new RoutineDefinition();
            def.Name = Arg.Text(arguments, "name", true);
            def.Code = Arg.Get(arguments, "code") as string;
            if (def.Code == null || def.Code.Trim().Length == 0) { throw new RpcException(ErrorCodes.InvalidParams, "'code' is required: the C# statements of the routine."); }
            def.Description = Arg.Get(arguments, "description") as string ?? "";
            def.Group = Arg.Get(arguments, "group") as string ?? "";
            def.Author = Arg.Text(arguments, "author", false) ?? SafeUserName();
            def.ModifiesModel = Arg.Flag(arguments, "modifies_model", false);
            bool overwrite = Arg.Flag(arguments, "overwrite", false);
            string store = RoutineToolSupport.StoreName(arguments, true);

            string id = Arg.Text(arguments, "id", false);
            if (id == null)
            {
                id = RoutineValidation.Slugify(def.Name);
                if (id.Length == 0) { throw new RpcException(ErrorCodes.InvalidParams, "The name has no letters or digits a-z to make an id from. Give an explicit 'id' (lower-case letters, digits, hyphens)."); }
            }
            def.Id = id;

            object plist = Arg.Get(arguments, "parameters");
            if (plist != null)
            {
                var items = plist as List<object>;
                if (items == null) { throw new RpcException(ErrorCodes.InvalidParams, "'parameters' must be a list of parameter definitions."); }
                int n = 0;
                foreach (object item in items)
                {
                    n++;
                    var pd = item as Dictionary<string, object>;
                    if (pd == null) { throw new RpcException(ErrorCodes.InvalidParams, "parameter " + n + " must be an object."); }
                    try { def.Parameters.Add(RoutineJson.ParseParameter(pd, n)); }
                    catch (RoutineException ex) { throw new RpcException(ErrorCodes.InvalidParams, ex.Message + "."); }
                }
            }

            audit["routine_id"] = def.Id;
            audit["routine_name"] = def.Name;
            audit["store"] = store;
            audit["overwrite"] = overwrite;
            audit["modifies_model"] = def.ModifiesModel;
            audit["source_sha256"] = CodeCacheKey.SourceHash(def.Code);
            audit["source_chars"] = def.Code.Length;
            audit["source_head"] = def.Code.Length <= 200 ? def.Code : def.Code.Substring(0, 200);
            var names = new List<object>();
            foreach (RoutineParameter p in def.Parameters) { names.Add(p.Name); }
            audit["parameter_names"] = names;

            // 1. gate
            McpSettings settings = SafetyService.Settings();
            if (!settings.AllowRunCode)
            {
                string text = "'save_routine' is disabled. Nothing was saved. A routine is code that will run later, so to save it, " + Switches.TurnOn("allowRunCode")
                    + " (changes apply on the next call, no Revit restart needed)." + (settings.Problem != null ? " Note: " + settings.Problem + "." : "");
                SafetyService.Audit(model, Name, audit, false, "denied", text, null);
                throw new RpcException(ErrorCodes.Disabled, text);
            }

            // 2. definition rules (names, slugs, limits, parameter defaults)
            List<string> problems = RoutineValidation.Validate(def);
            if (problems.Count > 0)
            {
                string text = "The routine is not valid: " + string.Join("; ", problems.ToArray()) + ". Nothing was saved.";
                SafetyService.Audit(model, Name, audit, false, "refused", "invalid: " + problems.Count + " problem(s)", null);
                throw new RpcException(ErrorCodes.InvalidParams, text);
            }

            // 3. the target store must accept it before the compiler is started
            RoutineCatalog catalog = RoutineToolSupport.Service.Catalog;
            RoutineStore target;
            try { target = catalog.StoreByName(store); }
            catch (RoutineException ex)
            {
                SafetyService.Audit(model, Name, audit, false, "refused", ex.Message, null);
                throw new RpcException(ErrorCodes.InvalidParams, ex.Message + ". Nothing was saved.");
            }

            // 4. compile; refuse on errors, with line numbers
            CompileResult compiled;
            try { compiled = ScriptEngine.Compile(def.Code); }
            catch (InvalidOperationException ex)
            {
                SafetyService.Audit(model, Name, audit, false, "refused", "compiler unavailable: " + ex.Message, null);
                throw new RpcException(ErrorCodes.ToolFailed, ex.Message);
            }
            if (!compiled.Success)
            {
                SafetyService.Audit(model, Name, audit, false, "refused", "compile failed: " + compiled.Errors.Count + " error(s)", null);
                Dictionary<string, object> failure = RunCode.CompileFailure(compiled, Name);
                failure["saved"] = false;
                failure["note"] = "The code did not compile, so the routine was NOT saved. Fix the errors and call save_routine again. Line and column refer to your 'code' text; line 0 means the message is not about a line of your code.";
                return failure;
            }

            // 5. save
            def.EngineVersion = ScriptEngine.EngineVersion;
            def.TemplateVersion = ScriptTemplate.TemplateVersion;
            RoutineEntry existing = null;
            try { existing = target.Read(def.Id); } catch (RoutineException) { }
            RoutineEntry saved;
            try { saved = target.Save(def, overwrite); }
            catch (RoutineException ex)
            {
                SafetyService.Audit(model, Name, audit, false, "refused", ex.Message, null);
                throw new RpcException(ErrorCodes.ToolFailed, ex.Message);
            }

            bool replaced = existing != null;
            string auditProblem = SafetyService.Audit(model, Name, audit, false, replaced ? "overwritten" : "saved",
                (replaced ? "replaced " : "saved ") + def.Id + " in the " + store + " store", null);

            Dictionary<string, object> result = RoutineService.Describe(saved, false);
            result["tool"] = Name;
            result["saved"] = true;
            result["overwritten"] = replaced;
            result["compile"] = RunCode.CompileInfo(compiled);
            IList<DangerFinding> risks = DangerScan.Scan(def.Code);
            if (risks.Count > 0)
            {
                result["riskWarnings"] = RunCode.FindingTexts(risks);
                result["riskNote"] = "The code calls APIs that reach outside Revit. It was saved, but running it asks for acknowledge_risks=true (run_routine) after the user has seen these lines.";
            }
            string other = store == RoutineStore.Personal ? RoutineStore.Team : RoutineStore.Personal;
            RoutineEntry twin = null;
            try { twin = catalog.HasTeam || other == RoutineStore.Personal ? catalog.StoreByName(other).Read(def.Id) : null; } catch (RoutineException) { }
            if (twin != null) { result["warning"] = "A routine with the same id also exists in the " + other + " store; both are listed, and you must pass store='" + store + "' to address this one."; }
            result["note"] = "Saved to the " + store + " store as '" + def.Id + "'" + (replaced ? " (the previous version is in .trash)" : "")
                + ". The user can run it from the ribbon without Claude; here, call run_routine (dry_run defaults to true)."
                + (def.Parameters.Count == 0 ? " It has no parameters." : " It has " + def.Parameters.Count + " parameter(s): see 'parameters'.");
            if (auditProblem != null) { result["auditWarning"] = auditProblem; }
            return result;
        }

        private static string SafeUserName()
        {
            try { return Environment.UserName; } catch (Exception) { return ""; }
        }
    }

    // ====================================================================== run_routine

    internal sealed class RunRoutine : ITool
    {
        private static readonly string[] Allowed = { "id", "store", "parameters", "dry_run", "acknowledge_risks" };

        public string Name { get { return "run_routine"; } }
        public bool ReadOnly { get { return false; } }
        public PermissionLevel Level { get { return PermissionLevel.RunCode; } }
        public bool Irreversible { get { return false; } }

        public string Description
        {
            get
            {
                return "Runs a saved routine in the open Revit session with the given parameter values. No AI is involved in the run: the saved code is compiled (cached) and executed by the same engine as run_code. "
                     + "Values not given take the routine's defaults; every value is validated and converted (see get_routine for the parameter types; length_mm is millimetres). "
                     + "Same rules as run_code: every call needs the switch '" + Switches.RunCode + "' (even a preview, because the code runs); a routine with modifies_model=true is only applied with dry_run=false (needs '" + Switches.Writes + "' too), "
                     + "as ONE undo step 'BIMRadar: <routine name>'; dry_run defaults to true and then runs the routine, rolls everything back and reports what it would have changed; "
                     + "a routine with modifies_model=false always runs rolled back. A failing routine rolls back completely. Compile and run-time errors carry the line in the routine's code. "
                     + "The same 30 s request limit as run_code applies here; the ribbon has no such limit. A best-effort scan refuses risky calls unless acknowledge_risks=true.";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["id"] = Schema.Str("The routine id (from list_routines).");
                props["store"] = RoutineToolSupport.StoreProperty("Needed only when the same id exists in both stores.");
                props["parameters"] = new Dictionary<string, object>
                {
                    { "type", "object" },
                    { "description", "Parameter values by name (see get_routine). Omitted ones use the defaults." }
                };
                props["dry_run"] = Schema.Bool("true (default): run, roll everything back and report what would change. false: apply (routines with modifies_model=true), as one undo step.", true);
                props["acknowledge_risks"] = Schema.Bool("Set true only after the user has seen the refusal listing risky calls and agreed.", false);
                return new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "required", new List<object> { "id" } }, { "additionalProperties", false } };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Arg.Only(arguments, Allowed);
            var options = new RoutineRunOptions
            {
                Store = RoutineToolSupport.StoreName(arguments, false),
                DryRun = WriteRunner<UIApplication>.ParseDryRun(arguments),
                AcknowledgeRisks = Arg.Flag(arguments, "acknowledge_risks", false),
                Source = RoutineRunSource.Mcp
            };
            Dictionary<string, object> values = null;
            object p = Arg.Get(arguments, "parameters");
            if (p != null)
            {
                values = p as Dictionary<string, object>;
                if (values == null) { throw new RpcException(ErrorCodes.InvalidParams, "'parameters' must be an object (name to value)."); }
            }
            RoutineEntry ignored;
            return RoutineToolSupport.Service.RunCore(RoutineToolSupport.Id(arguments), values, app, options, out ignored);
        }
    }

    // ====================================================================== delete_routine

    internal sealed class DeleteRoutine : ITool, ICustomPermission
    {
        public string Name { get { return "delete_routine"; } }
        public bool ReadOnly { get { return false; } }
        public PermissionLevel Level { get { return PermissionLevel.Delete; } }
        public bool Irreversible { get { return false; } }

        public string PermissionText
        {
            get
            {
                return "Permission: delete (needs the switch '" + Switches.Delete + "' in " + Switches.Where + "; '" + Switches.Writes + "' is not needed because no model element is touched). "
                     + "The routine folder is MOVED to the store's .trash folder with a timestamp, never erased, so it can be restored by moving it back; a refused call deletes nothing.";
            }
        }

        public bool IsEnabled(McpSettings s) { return s.AllowDelete; }

        public string Description
        {
            get
            {
                return "Deletes a saved routine by moving its folder to a .trash subfolder of its store (with a timestamp). Works on the personal store, and on the team store only when the user can write there. "
                     + "Use list_routines first and confirm with the user which routine, and which store when the id exists in both.";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["id"] = Schema.Str("The routine id (from list_routines).");
                props["store"] = RoutineToolSupport.StoreProperty("Needed only when the same id exists in both stores.");
                return new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "required", new List<object> { "id" } }, { "additionalProperties", false } };
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Arg.Only(arguments, new[] { "id", "store" });
            string id = RoutineToolSupport.Id(arguments);
            string store = RoutineToolSupport.StoreName(arguments, false);
            string model = RoutineToolSupport.ModelTitle(app);
            var audit = new Dictionary<string, object> { { "routine_id", id } };
            if (store != null) { audit["store"] = store; }

            McpSettings settings = SafetyService.Settings();
            if (!settings.AllowDelete)
            {
                string text = "'delete_routine' is disabled. Nothing was deleted. To allow it, " + Switches.TurnOn("allowDelete")
                    + " (changes apply on the next call, no Revit restart needed)." + (settings.Problem != null ? " Note: " + settings.Problem + "." : "");
                SafetyService.Audit(model, Name, audit, false, "denied", text, null);
                throw new RpcException(ErrorCodes.Disabled, text);
            }

            RoutineEntry e = RoutineToolSupport.Find(RoutineToolSupport.Service, id, store);
            if (e == null)
            {
                SafetyService.Audit(model, Name, audit, false, "refused", "no such routine", null);
                throw new RpcException(ErrorCodes.InvalidParams, "There is no routine '" + id + "'. Nothing was deleted.");
            }
            audit["store"] = e.Store;

            string trash;
            try { trash = RoutineToolSupport.Service.Catalog.StoreByName(e.Store).MoveToTrash(id); }
            catch (RoutineException ex)
            {
                SafetyService.Audit(model, Name, audit, false, "refused", ex.Message, null);
                throw new RpcException(ErrorCodes.ToolFailed, ex.Message);
            }
            string auditProblem = SafetyService.Audit(model, Name, audit, false, "deleted", "moved " + id + " from the " + e.Store + " store to " + trash, null);

            var d = new Dictionary<string, object>();
            d["tool"] = Name;
            d["deleted"] = true;
            d["id"] = id;
            d["store"] = e.Store;
            d["movedTo"] = trash;
            d["note"] = "Moved to the store's .trash folder, not erased. To restore it, move the folder back into the store and rename it to '" + id + "'.";
            if (auditProblem != null) { d["auditWarning"] = auditProblem; }
            return d;
        }
    }
}
