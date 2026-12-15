using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Revit.Routines
{
    /// <summary>Who asked for the run. It decides which settings gates apply and what the audit log records as the source.</summary>
    public enum RoutineRunSource
    {
        /// <summary>Code calling <see cref="RoutineService"/> directly: the settings gates apply like for the MCP tool.</summary>
        Api,
        /// <summary>The run_routine MCP tool (an AI): the gates apply (allowRunCode always, allowWrites to apply).</summary>
        Mcp,
        /// <summary>A person using the Routines dropdown or the Manage window. allowRunCode and allowWrites limit what an AI may do, so they are NOT checked;
        /// the person is asked first (the ribbon code shows the confirm box), the danger scan still refuses without acknowledgement, and the run is one undo step.</summary>
        Ribbon
    }

    /// <summary>How a routine run is started. The defaults suit a person clicking Run in Revit.</summary>
    public sealed class RoutineRunOptions
    {
        /// <summary>"personal" or "team"; null = the id must exist in only one store.</summary>
        public string Store;

        /// <summary>
        /// false (default for a direct call): a routine that modifies the model is applied as ONE undo step "BIMRadar: &lt;routine name&gt;".
        /// true: the routine runs and everything is rolled back, and the result says what would have changed (the MCP tool defaults to this).
        /// A routine that does not modify the model is always run rolled back.
        /// </summary>
        public bool DryRun;

        /// <summary>True only after the user has seen the list of risky calls (Process.Start, network ...) and agreed.</summary>
        public bool AcknowledgeRisks;

        /// <summary>Who asked. Default <see cref="RoutineRunSource.Api"/> (gates apply). Only <see cref="RoutineRunSource.Ribbon"/> skips the settings gates.</summary>
        public RoutineRunSource Source = RoutineRunSource.Api;

        /// <summary>The source as written to the audit log ("api", "mcp", "ribbon").</summary>
        public string Origin
        {
            get { return Source == RoutineRunSource.Ribbon ? "ribbon" : Source == RoutineRunSource.Mcp ? "mcp" : "api"; }
        }
    }

    /// <summary>What a routine run gave back. Never an exception: a refusal or failure is described here.</summary>
    public sealed class RoutineRunResult
    {
        public bool Ok;
        /// <summary>When Ok is false: a message a person can read. Null otherwise.</summary>
        public string Error;
        /// <summary>When Ok is false: an <see cref="ErrorCodes"/> value (Disabled = a gate in settings.json is off).</summary>
        public int ErrorCode;
        /// <summary>The routine that was run (null when it could not be found).</summary>
        public RoutineEntry Routine;
        /// <summary>The same structure the run_routine tool returns (value, output, changes, compile info, note ...). Null when the run was refused before it started.</summary>
        public Dictionary<string, object> Data;
    }

    /// <summary>
    /// The one door to routines, for the MCP tools and for the ribbon (T10): list, read, run, save, delete. It does not use the MCP pipe, the
    /// dispatcher or the listener, and calls no AI: it works with Claude closed and the MCP server stopped. Run and Save must be called on Revit's
    /// API thread (a ribbon command is; the MCP tools are, through the dispatcher). List and Get only read files and may be called from any thread.
    /// </summary>
    public sealed class RoutineService
    {
        private readonly Func<RoutineCatalog> _catalog;

        /// <summary>The real stores: personal under %APPDATA%\BIMRadar\Mcp\routines, team from settings.json. Settings are read again at every call.</summary>
        public RoutineService()
            : this(() => RoutineCatalog.FromSettings(SafetyService.Settings(), null, null))
        {
        }

        internal RoutineService(Func<RoutineCatalog> catalog)
        {
            _catalog = catalog;
        }

        // ------------------------------------------------------------------ read

        /// <summary>Every routine of the personal and the team store, damaged ones included (Error is set). Never throws.</summary>
        public IList<RoutineEntry> List()
        {
            try { return _catalog().List(); }
            catch (Exception) { return new List<RoutineEntry>(); }
        }

        /// <summary>Problems with the stores themselves, such as a team folder that cannot be reached. Empty when fine.</summary>
        public IList<string> Notes()
        {
            try { return _catalog().Notes(); }
            catch (Exception ex) { return new List<string> { ex.Message }; }
        }

        /// <summary>One routine with its code, or null when there is none. Throws <see cref="RoutineException"/> when the id exists in both stores (say which) or is not a valid id.</summary>
        public RoutineEntry Get(string id) { return Get(id, null); }

        public RoutineEntry Get(string id, string store)
        {
            return _catalog().Find(id, store);
        }

        internal RoutineCatalog Catalog { get { return _catalog(); } }

        /// <summary>Loads the compiler on a background thread so the first routine run is not slow. Safe to call any time.</summary>
        public static void WarmUp() { ScriptEngine.WarmUpInBackground(); }

        // ------------------------------------------------------------------ run

        /// <summary>Runs a routine now, applying it as one undo step when it modifies the model. See <see cref="RoutineRunOptions"/> for the defaults.</summary>
        public RoutineRunResult Run(string id, IDictionary<string, object> values, UIApplication uiapp)
        {
            return Run(id, values, uiapp, new RoutineRunOptions());
        }

        public RoutineRunResult Run(string id, IDictionary<string, object> values, UIApplication uiapp, RoutineRunOptions options)
        {
            var result = new RoutineRunResult();
            try
            {
                RoutineEntry entry;
                result.Data = RunCore(id, values, uiapp, options ?? new RoutineRunOptions(), out entry);
                result.Routine = entry;
                object ok;
                result.Ok = result.Data.TryGetValue("ok", out ok) ? ok is bool && (bool)ok : true;
                if (!result.Ok) { result.ErrorCode = ErrorCodes.ToolFailed; result.Error = DescribeFailure(result.Data); }
            }
            catch (RpcException ex) { result.Ok = false; result.ErrorCode = ex.Code; result.Error = ex.Message; }
            catch (ToolException ex) { result.Ok = false; result.ErrorCode = ex.Code; result.Error = ex.Message; }
            catch (RoutineException ex) { result.Ok = false; result.ErrorCode = ErrorCodes.InvalidParams; result.Error = ex.Message; }
            return result;
        }

        private static string DescribeFailure(Dictionary<string, object> data)
        {
            object stage;
            if (data.TryGetValue("stage", out stage) && "compile".Equals(stage))
            {
                var errors = data["errors"] as List<object>;
                string first = "";
                if (errors != null && errors.Count > 0)
                {
                    var e = errors[0] as Dictionary<string, object>;
                    if (e != null) { first = " First error: line " + e["line"] + ": " + e["message"]; }
                }
                return "The routine does not compile." + first;
            }
            object err;
            var ed = data.TryGetValue("error", out err) ? err as Dictionary<string, object> : null;
            object msg;
            if (ed != null && ed.TryGetValue("message", out msg)) { return "The routine failed: " + msg; }
            object cp;
            if (data.TryGetValue("commitProblem", out cp)) { return "Revit refused the routine's changes: " + cp; }
            return "The routine did not complete; see the result details.";
        }

        /// <summary>Shared by the run_routine tool (which wants exceptions as RPC errors) and <see cref="Run(string, IDictionary{string, object}, UIApplication, RoutineRunOptions)"/>.</summary>
        internal Dictionary<string, object> RunCore(string id, IDictionary<string, object> values, UIApplication uiapp, RoutineRunOptions options, out RoutineEntry entry)
        {
            entry = null;
            if (uiapp == null) { throw new RpcException(ErrorCodes.InvalidParams, "No Revit session was given."); }
            RoutineEntry found;
            try { found = _catalog().Find(id, options.Store); }
            catch (RoutineException ex) { throw new RpcException(ErrorCodes.InvalidParams, ex.Message); }
            if (found == null)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "There is no routine '" + id + "'" + (string.IsNullOrEmpty(options.Store) ? "" : " in the " + options.Store + " store") + ". Use list_routines to see the saved ones.");
            }
            entry = found;
            if (!found.IsValid)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "The routine '" + id + "' is damaged and cannot run: " + found.Error);
            }
            RoutineDefinition def = found.Definition;

            BindResult bound = ParameterBinder.Bind(def.Parameters, values);
            if (!bound.Ok)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "The parameter values are not valid for '" + def.Name + "': " + string.Join("; ", bound.Errors.ToArray()) + ".");
            }

            var req = new RunCode.RunRequest
            {
                Source = def.Code,
                Modifies = def.ModifiesModel,
                DryRun = options.DryRun,
                Acknowledge = options.AcknowledgeRisks,
                Parameters = bound.Values,
                ToolName = "run_routine",
                UndoAction = def.Name,
                AuditExtra = new Dictionary<string, object>
                {
                    { "routine_id", def.Id },
                    { "routine_store", found.Store },
                    { "origin", options.Origin },
                    { "source", options.Origin }
                },
                SkipSettingsGates = options.Source == RoutineRunSource.Ribbon,
                ApplyAdvice = "To apply, call run_routine again with the same id and parameters and dry_run=false: one undo step 'BIMRadar: " + def.Name + "'.",
                ReadOnlyAdvice = "This routine is declared read-only (modifies_model=false in its routine.json), so it never changes the model."
            };

            Dictionary<string, object> data = RunCode.Execute(uiapp, req);
            data["routine"] = Describe(found, false);
            if (bound.Defaulted.Count > 0) { data["defaultedParameters"] = new List<object>(bound.Defaulted.ToArray()); }
            return data;
        }

        // ------------------------------------------------------------------ describe

        /// <summary>The description of a routine that tools and windows show: metadata, store, and the parameter definitions. The code only when asked.</summary>
        internal static Dictionary<string, object> Describe(RoutineEntry e, bool includeCode)
        {
            var d = new Dictionary<string, object>();
            d["id"] = e.Id;
            d["store"] = e.Store;
            d["writable"] = e.StoreWritable;
            if (e.Folder != null) { d["folder"] = e.Folder; }
            if (e.Error != null) { d["error"] = e.Error; }
            RoutineDefinition r = e.Definition;
            if (r == null) { return d; }
            d["name"] = r.Name;
            d["description"] = r.Description;
            d["group"] = r.GroupOrDefault;
            d["author"] = r.Author;
            d["modifiesModel"] = r.ModifiesModel;
            d["created"] = r.Created;
            d["updated"] = r.Updated;
            d["formatVersion"] = r.FormatVersion;
            d["engineVersion"] = r.EngineVersion;
            d["templateVersion"] = r.TemplateVersion;
            if (!string.IsNullOrEmpty(r.Icon)) { d["icon"] = r.Icon; }
            var ps = new List<object>();
            foreach (RoutineParameter p in r.Parameters) { ps.Add(p.ToDictionary()); }
            d["parameters"] = ps;
            if (includeCode) { d["code"] = r.Code; }
            return d;
        }
    }
}
