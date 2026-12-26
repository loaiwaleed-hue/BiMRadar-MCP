using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>
    /// MCP protocol logic (JSON-RPC 2.0 messages, one per line). Pure: takes one input line and returns the
    /// output lines to write. It never touches the console, so nothing but protocol can reach stdout.
    /// </summary>
    internal sealed class McpServer
    {
        internal static readonly string[] SupportedProtocolVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        private const string ServerName = "bimradar-mcp";
        private const string Instructions =
            "BIMRadar MCP works inside running Autodesk Revit and Navisworks sessions on this PC. Use list_sessions to see running sessions, "
            + "attach_session to choose one when several are running (a single session is attached automatically), "
            + "then call the Revit tools, for example get_project_info. If your client does not show the Revit tools directly, "
            + "use list_revit_tools to see them and call_revit_tool to run one by name. "
            + "Navisworks tools are separate: use list_navisworks_tools and call_navisworks_tool. One Revit and one Navisworks "
            + "session can be attached at the same time. clash_to_revit takes Navisworks clash results to their elements in Revit. "
            + "save_recipe and run_recipe store a sequence of tool calls and routines and repeat it without AI.";

        private static readonly string[] OwnToolNames =
        {
            "list_sessions", "attach_session", "list_revit_tools", "call_revit_tool",
            "list_navisworks_tools", "call_navisworks_tool", "clash_to_revit",
            "save_recipe", "list_recipes", "get_recipe", "run_recipe", "delete_recipe"
        };

        private readonly RecipeService _recipes;

        private readonly HostClient _revit;
        private readonly HostClient _navisworks;
        private readonly string _version;
        private readonly ILog _log;
        private string _advertisedSignature; // null until the client asked for tools/list

        internal McpServer(HostClient revit, HostClient navisworks, string version, ILog log, RecipeEnvironment recipes = null)
        {
            _recipes = new RecipeService(revit, navisworks, recipes ?? new RecipeEnvironment(), RunServerStep, ServerStepSchema);
            _revit = revit;
            _navisworks = navisworks;
            _version = version;
            _log = log;
        }

        /// <summary>Handles one incoming line. Returns zero or more output lines (response first, then notifications).</summary>
        internal IList<string> Handle(string line)
        {
            var output = new List<string>();

            object parsed;
            try
            {
                parsed = Json.Parse(line);
            }
            catch (JsonParseException ex)
            {
                output.Add(ErrorLine(null, ErrorCodes.ParseError, "Invalid JSON: " + ex.Message));
                return output;
            }

            var msg = parsed as Dictionary<string, object>;
            if (msg == null)
            {
                output.Add(ErrorLine(null, ErrorCodes.InvalidRequest, "Expected a single JSON-RPC message object (batches are not supported)."));
                return output;
            }

            object id;
            bool hasId = msg.TryGetValue("id", out id);
            object methodObj;
            string method = msg.TryGetValue("method", out methodObj) ? methodObj as string : null;

            if (method == null)
            {
                // A response to something we sent (we send no requests) or garbage: ignore, but never answer a response.
                if (hasId && !msg.ContainsKey("result") && !msg.ContainsKey("error"))
                {
                    output.Add(ErrorLine(id, ErrorCodes.InvalidRequest, "Missing 'method'."));
                }
                return output;
            }

            Dictionary<string, object> prms = new Dictionary<string, object>();
            object rawParams;
            if (msg.TryGetValue("params", out rawParams) && rawParams != null)
            {
                prms = rawParams as Dictionary<string, object>;
                if (prms == null)
                {
                    if (hasId) { output.Add(ErrorLine(id, ErrorCodes.InvalidParams, "'params' must be an object.")); }
                    return output;
                }
            }

            if (!hasId)
            {
                // Notification: never answered.
                if (method == "notifications/initialized") { _log.Info("Client initialized."); }
                return output;
            }

            try
            {
                object result = Dispatch(method, prms, output);
                output.Insert(0, ResultLine(id, result));
                AppendListChangedIfNeeded(output);
            }
            catch (RpcException ex)
            {
                output.Insert(0, ErrorLine(id, ex.Code, ex.Message));
            }
            catch (Exception ex)
            {
                _log.Error("Unhandled error in '" + method + "': " + ex);
                output.Insert(0, ErrorLine(id, ErrorCodes.InternalError, ex.GetType().Name + ": " + ex.Message));
            }
            return output;
        }

        private object Dispatch(string method, Dictionary<string, object> prms, List<string> output)
        {
            switch (method)
            {
                case "initialize": return Initialize(prms);
                case "ping": return new Dictionary<string, object>();
                case "tools/list": return ListTools();
                case "tools/call": return CallTool(prms);
                default:
                    throw new RpcException(ErrorCodes.MethodNotFound, "Method '" + method + "' is not supported.");
            }
        }

        // ------------------------------------------------------------------ initialize

        private object Initialize(Dictionary<string, object> prms)
        {
            object requested;
            string version = SupportedProtocolVersions[0];
            if (prms.TryGetValue("protocolVersion", out requested) && requested is string
                && SupportedProtocolVersions.Contains((string)requested))
            {
                version = (string)requested; // echo a version we support
            }

            var tools = new Dictionary<string, object>();
            tools["listChanged"] = true;
            var capabilities = new Dictionary<string, object>();
            capabilities["tools"] = tools;

            var info = new Dictionary<string, object>();
            info["name"] = ServerName;
            info["version"] = _version;

            var result = new Dictionary<string, object>();
            result["protocolVersion"] = version;
            result["capabilities"] = capabilities;
            result["serverInfo"] = info;
            result["instructions"] = Instructions;
            return result;
        }

        // ------------------------------------------------------------------ tools/list

        private object ListTools()
        {
            _revit.TryAutoAttach();

            var list = new List<object>();
            list.Add(ListSessionsTool());
            list.Add(AttachSessionTool());
            list.Add(ListRevitToolsTool());
            list.Add(CallRevitToolTool());
            list.Add(ListNavisworksToolsTool());
            list.Add(CallNavisworksToolTool());
            list.Add(ClashToRevitTool());
            list.AddRange(RecipeSchemas.All());
            foreach (object t in _revit.Tools)
            {
                string name = HostClient.ToolName(t);
                if (Array.IndexOf(OwnToolNames, name) >= 0) { continue; } // server-own tools win
                list.Add(ConvertRevitTool((Dictionary<string, object>)t));
            }

            _advertisedSignature = _revit.ToolsSignature;
            var result = new Dictionary<string, object>();
            result["tools"] = list;
            return result;
        }

        private static Dictionary<string, object> ConvertRevitTool(Dictionary<string, object> t)
        {
            var d = new Dictionary<string, object>();
            d["name"] = t["name"];
            object desc;
            d["description"] = t.TryGetValue("description", out desc) ? desc : "";
            object schema;
            d["inputSchema"] = t.TryGetValue("inputSchema", out schema) && schema is Dictionary<string, object>
                ? schema
                : new Dictionary<string, object> { { "type", "object" } };
            object ro;
            if (t.TryGetValue("readOnly", out ro) && ro is bool)
            {
                d["annotations"] = new Dictionary<string, object> { { "readOnlyHint", (bool)ro } };
            }
            return d;
        }

        private static Dictionary<string, object> ListSessionsTool()
        {
            var d = new Dictionary<string, object>();
            d["name"] = "list_sessions";
            d["description"] = "Lists the running Revit and Navisworks sessions that have BIMRadar MCP started: pid, app, year, "
                + "active document, route, and which ones this server is attached to. Read-only.";
            d["inputSchema"] = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>() },
                { "additionalProperties", false }
            };
            d["annotations"] = new Dictionary<string, object> { { "readOnlyHint", true } };
            return d;
        }

        private static Dictionary<string, object> AttachSessionTool()
        {
            var d = new Dictionary<string, object>();
            d["name"] = "attach_session";
            d["description"] = "Attaches to a running Revit or Navisworks session so its tools can be used (one of each can be attached "
                + "at the same time). Without 'pid' it attaches to the only running session of each application; with several "
                + "sessions, pass the pid shown by list_sessions. Does not change anything in the application.";
            d["inputSchema"] = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "pid", new Dictionary<string, object>
                            {
                                { "type", "integer" },
                                { "description", "Process id of the Revit or Navisworks session (see list_sessions)." }
                            }
                        }
                    }
                },
                { "additionalProperties", false }
            };
            return d;
        }

        private static Dictionary<string, object> ListRevitToolsTool()
        {
            var d = new Dictionary<string, object>();
            d["name"] = "list_revit_tools";
            d["description"] = "Lists the tools of the attached Revit session (name, description, input schema, read-only flag). "
                + "Use it when the Revit tools are not shown directly in your tool list; run them with call_revit_tool. "
                + "A single running session is attached automatically. Read-only.";
            d["inputSchema"] = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>() },
                { "additionalProperties", false }
            };
            d["annotations"] = new Dictionary<string, object> { { "readOnlyHint", true } };
            return d;
        }

        private static Dictionary<string, object> CallRevitToolTool()
        {
            var d = new Dictionary<string, object>();
            d["name"] = "call_revit_tool";
            d["description"] = "Runs one Revit tool by name in the attached Revit session and returns its result. Use list_revit_tools to see "
                + "the names and the arguments each tool expects. A single running session is attached automatically. "
                + "Works exactly like calling the Revit tool directly (same errors, same undo behaviour).";
            d["inputSchema"] = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "name", new Dictionary<string, object>
                            {
                                { "type", "string" },
                                { "description", "Name of the Revit tool, for example get_project_info." }
                            }
                        },
                        { "arguments", new Dictionary<string, object>
                            {
                                { "type", "object" },
                                { "description", "Arguments for that tool (see its schema from list_revit_tools). Omit for tools without arguments." }
                            }
                        }
                    }
                },
                { "required", new List<object> { "name" } },
                { "additionalProperties", false }
            };
            return d;
        }

        private static Dictionary<string, object> ListNavisworksToolsTool()
        {
            var d = ListRevitToolsTool();
            d["name"] = "list_navisworks_tools";
            d["description"] = "Lists the tools of the attached Navisworks session (name, description, input schema, read-only flag). "
                + "Run them with call_navisworks_tool. A single running Navisworks session is attached automatically. Read-only.";
            return d;
        }

        private static Dictionary<string, object> CallNavisworksToolTool()
        {
            var d = CallRevitToolTool();
            d["name"] = "call_navisworks_tool";
            d["description"] = "Runs one Navisworks tool by name in the attached Navisworks session and returns its result. Use "
                + "list_navisworks_tools to see the names and arguments. A single running Navisworks session is attached automatically.";
            var props = (Dictionary<string, object>)((Dictionary<string, object>)d["inputSchema"])["properties"];
            ((Dictionary<string, object>)props["name"])["description"] = "Name of the Navisworks tool, for example get_document_info.";
            ((Dictionary<string, object>)props["arguments"])["description"] =
                "Arguments for that tool (see its schema from list_navisworks_tools). Omit for tools without arguments.";
            return d;
        }

        private static Dictionary<string, object> ClashToRevitTool()
        {
            Func<string, string, Dictionary<string, object>> prop = (type, description) =>
                new Dictionary<string, object> { { "type", type }, { "description", description } };
            var props = new Dictionary<string, object>
            {
                { "test", prop("string", "Clash test name or id.") },
                { "result_ids", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "minItems", 1 }, { "maxItems", ClashToRevit.MaxResults },
                        { "items", new Dictionary<string, object> { { "type", "string" } } },
                        { "description", "Clash result ids from get_clash_results." }
                    }
                },
                { "action", new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object> { "find", "select", "show_3d", "color" } }, { "default", "find" }
                    }
                },
                { "dry_run", prop("boolean", "show_3d and color: true (default) previews, false applies. select applies unless dry_run is true.") },
                { "view_id", new Dictionary<string, object>
                    {
                        { "type", new List<object> { "integer", "string" } }, { "description", "color only: the view to colour (default: the active view)." }
                    }
                },
                { "view_name", prop("string", "show_3d only: name of the new view.") },
                { "document_map", prop("object", "Only when a source file is not recognised: {\"source file name\": \"Revit document title\"}.") }
            };
            var d = new Dictionary<string, object>();
            d["name"] = "clash_to_revit";
            d["description"] = "Takes up to " + ClashToRevit.MaxResults + " Navisworks clash results to Revit. find (default) reports for item1 and item2: "
                + "found, not_found, document_not_open or linked_model_not_open, with the Revit document, category and label. select selects the "
                + "elements in Revit; show_3d creates a 3D view with a section box around them; color paints item1 red and item2 green (as Navisworks does) in the active view. "
                + "Needs a Navisworks Manage session and the models open as the active document of running Revit sessions. Revit's own write "
                + "switches and undo apply.";
            d["inputSchema"] = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", props },
                { "required", new List<object> { "test", "result_ids" } },
                { "additionalProperties", false }
            };
            return d;
        }

        private object RunClashToRevit(Dictionary<string, object> args)
        {
            bool failed;
            Dictionary<string, object> data = new ClashToRevit(_revit, _navisworks, Environment.UserName).Run(args, out failed);
            return ToolResult(PrettyJson.Format(data), data, failed);
        }

        // ------------------------------------------------------------------ tools/call

        private object CallTool(Dictionary<string, object> prms)
        {
            object nameObj;
            if (!prms.TryGetValue("name", out nameObj) || !(nameObj is string) || ((string)nameObj).Length == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "tools/call needs a string 'name'.");
            }
            string name = (string)nameObj;

            var args = new Dictionary<string, object>(StringComparer.Ordinal);
            object rawArgs;
            if (prms.TryGetValue("arguments", out rawArgs) && rawArgs != null)
            {
                args = rawArgs as Dictionary<string, object>;
                if (args == null) { throw new RpcException(ErrorCodes.InvalidParams, "'arguments' must be an object."); }
            }

            try
            {
                switch (name)
                {
                    case "list_sessions": return ListSessions();
                    case "attach_session": return AttachSession(args);
                    case "list_revit_tools": return ListAppTools(_revit);
                    case "call_revit_tool": return CallAppToolByName(_revit, args);
                    case "list_navisworks_tools": return ListAppTools(_navisworks);
                    case "call_navisworks_tool": return CallAppToolByName(_navisworks, args);
                    case "clash_to_revit": return RunClashToRevit(args);
                    case "save_recipe": return Reply(_recipes.Save(args), false);
                    case "list_recipes": return Reply(_recipes.List(args), false);
                    case "get_recipe": return Reply(_recipes.Get(args), false);
                    case "run_recipe":
                        bool failed;
                        Dictionary<string, object> run = _recipes.Run(args, out failed);
                        return Reply(run, failed);
                    case "delete_recipe": return Reply(_recipes.Delete(args), false);
                    default: return CallRevitTool(name, args);
                }
            }
            catch (ServerToolException ex)
            {
                return ToolResult(ex.Message, null, true);
            }
            catch (BIMRadar.Mcp.Shared.Recipes.RecipeException ex)
            {
                return ToolResult(ex.Message, null, true);
            }
        }

        private static object Reply(Dictionary<string, object> data, bool isError)
        {
            return ToolResult(PrettyJson.Format(data), data, isError);
        }

        /// <summary>A recipe step that calls one of this server's own tools.</summary>
        private BIMRadar.Mcp.Shared.Recipes.RecipeCallResult RunServerStep(string tool, Dictionary<string, object> args)
        {
            var result = (Dictionary<string, object>)(tool == "clash_to_revit" ? RunClashToRevit(args) : ListSessions());
            object data, error;
            result.TryGetValue("structuredContent", out data);
            bool failed = result.TryGetValue("isError", out error) && error is bool && (bool)error;
            return new BIMRadar.Mcp.Shared.Recipes.RecipeCallResult
            {
                Data = data, Error = failed ? "a Revit action failed (see result)" : null
            };
        }

        private static Dictionary<string, object> ServerStepSchema(string tool)
        {
            Dictionary<string, object> d = tool == "clash_to_revit" ? ClashToRevitTool() : ListSessionsTool();
            return (Dictionary<string, object>)d["inputSchema"];
        }

        private object ListSessions()
        {
            var sessions = new List<object>();
            foreach (SessionInfo s in _revit.LiveSessions())
            {
                HostClient client = ClientFor(s.App);
                bool attached = client != null && client.Attached != null && client.Attached.Pid == s.Pid;
                sessions.Add(Describe(s, attached));
            }
            var data = new Dictionary<string, object>();
            data["sessions"] = sessions;
            return ToolResult(PrettyJson.Format(data), data, false);
        }

        private HostClient ClientFor(string appId)
        {
            if (appId == _revit.App.Id) { return _revit; }
            if (appId == _navisworks.App.Id) { return _navisworks; }
            return null;
        }

        private object AttachSession(Dictionary<string, object> args)
        {
            int? pid = null;
            object p;
            if (args.TryGetValue("pid", out p) && p != null)
            {
                if (!(p is long)) { throw new ServerToolException("'pid' must be an integer (see list_sessions)."); }
                pid = (int)(long)p;
            }
            return pid.HasValue ? AttachByPid(pid.Value) : AttachOnlySessions();
        }

        /// <summary>The pid decides the application; the other application's attachment is left alone.</summary>
        private object AttachByPid(int pid)
        {
            HostClient client = _revit;
            IList<SessionInfo> live = _revit.LiveSessions();
            SessionInfo match = live.FirstOrDefault(s => s.Pid == pid);
            if (match != null)
            {
                client = ClientFor(match.App);
                if (client == null) { throw new ServerToolException("Session pid " + pid + " belongs to an application this server does not support."); }
            }
            else if (SessionSelector.Of(live, _navisworks.App).Count > 0)
            {
                throw new ServerToolException("No live session with pid " + pid + "." + SessionSelector.Describe(live));
            }

            SessionInfo attached = client.Attach(pid);
            var data = new Dictionary<string, object>();
            data["attached"] = true;
            data["session"] = Describe(attached, true);
            data[ToolsKey(client)] = Names(client);
            return ToolResult(PrettyJson.Format(data), data, false);
        }

        /// <summary>
        /// No pid: attach the only Revit session and the only Navisworks session. With Revit sessions running, the
        /// rules (and errors) for Revit decide the outcome and Navisworks is attached only when it is unambiguous.
        /// </summary>
        private object AttachOnlySessions()
        {
            IList<SessionInfo> live = _revit.LiveSessions();
            int navisworksCount = SessionSelector.Of(live, _navisworks.App).Count;
            bool navisworksOnly = SessionSelector.Of(live, _revit.App).Count == 0 && navisworksCount > 0;
            HostClient primary = navisworksOnly ? _navisworks : _revit;

            SessionInfo attached = primary.Attach(null);
            var data = new Dictionary<string, object>();
            data["attached"] = true;
            data["session"] = Describe(attached, true);
            data[ToolsKey(primary)] = Names(primary);

            if (primary == _revit && navisworksCount > 0)
            {
                try
                {
                    var other = new Dictionary<string, object>();
                    other["session"] = Describe(_navisworks.Attach(null), true);
                    other["tools"] = Names(_navisworks);
                    data["navisworks"] = other;
                }
                catch (ServerToolException ex)
                {
                    // Revit is attached; say why Navisworks was not instead of failing the whole call.
                    data["navisworksNotAttached"] = ex.Message;
                }
            }
            return ToolResult(PrettyJson.Format(data), data, false);
        }

        private static string ToolsKey(HostClient client) { return client.App.Id + "Tools"; }

        private static List<object> Names(HostClient client)
        {
            var names = new List<object>();
            foreach (object t in client.Tools) { names.Add(HostClient.ToolName(t)); }
            return names;
        }

        private object ListAppTools(HostClient client)
        {
            client.EnsureConnected(); // auto-attach when exactly one session is live
            var tools = new List<object>();
            foreach (object t in client.Tools)
            {
                var src = t as Dictionary<string, object>;
                if (src == null) { continue; }
                var d = new Dictionary<string, object>();
                d["name"] = src["name"];
                object v;
                d["description"] = src.TryGetValue("description", out v) ? v : "";
                d["inputSchema"] = src.TryGetValue("inputSchema", out v) && v is Dictionary<string, object>
                    ? v : new Dictionary<string, object> { { "type", "object" } };
                d["readOnly"] = src.TryGetValue("readOnly", out v) && v is bool ? v : false;
                tools.Add(d);
            }
            var data = new Dictionary<string, object>();
            data["tools"] = tools;
            if (!string.IsNullOrEmpty(client.ToolsNote)) { data["note"] = client.ToolsNote; }
            return ToolResult(PrettyJson.Format(data), data, false);
        }

        private object CallAppToolByName(HostClient client, Dictionary<string, object> args)
        {
            string app = client.App.Id;
            object nameObj;
            if (!args.TryGetValue("name", out nameObj) || !(nameObj is string) || ((string)nameObj).Length == 0)
            {
                throw new ServerToolException("call_" + app + "_tool needs a string 'name' (see list_" + app + "_tools).");
            }
            string name = (string)nameObj;
            if (Array.IndexOf(OwnToolNames, name) >= 0)
            {
                throw new ServerToolException("'" + name + "' is not a " + client.App.Name + " tool: call it directly instead of through call_" + app + "_tool.");
            }

            var inner = new Dictionary<string, object>(StringComparer.Ordinal);
            object rawArgs;
            if (args.TryGetValue("arguments", out rawArgs) && rawArgs != null)
            {
                inner = rawArgs as Dictionary<string, object>;
                if (inner == null) { throw new ServerToolException("'arguments' must be an object."); }
            }

            client.EnsureConnected();
            if (!client.HasTool(name))
            {
                throw new ServerToolException("Unknown " + client.App.Name + " tool '" + name + "'. Available: " + string.Join(", ", Names(client)) + ".");
            }
            return Forward(client, name, inner);
        }

        private object CallRevitTool(string name, Dictionary<string, object> args)
        {
            _revit.EnsureConnected(); // auto-attach when exactly one session is live; loads Revit's tool list
            if (!_revit.HasTool(name))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Unknown tool '" + name + "'. Use tools/list to see the available tools.");
            }

            return Forward(_revit, name, args);
        }

        private object Forward(HostClient client, string name, Dictionary<string, object> args)
        {
            object result;
            try { result = client.Call(name, args); }
            catch (ServerToolException ex) when (ex.OutcomeUnknown && name == BIMRadar.Mcp.Shared.Workflows.McpWorkflow.ToolName)
            {
                // A workflow that may still be running is not reported as failed, or it could be run twice.
                object id, store, preview;
                args.TryGetValue("id", out id);
                args.TryGetValue("store", out store);
                bool dryRun = !args.TryGetValue("dry_run", out preview) || !(preview is bool) || (bool)preview;
                result = RecipeService.UnknownOutcome(id as string, store as string, "BIMRadar: <workflow name>", dryRun, ex.Message);
            }
            var structured = result as Dictionary<string, object> ?? new Dictionary<string, object> { { "value", result } };
            return ToolResult(PrettyJson.Format(result), structured, false);
        }

        private static Dictionary<string, object> Describe(SessionInfo s, bool attached)
        {
            var d = new Dictionary<string, object>();
            d["pid"] = s.Pid;
            d["app"] = s.App;
            d["appYear"] = s.AppYear;
            if (s.App == SessionInfo.RevitApp) { d["revitYear"] = s.RevitYear; }
            d["activeDocTitle"] = s.ActiveDocTitle;
            d["route"] = s.Route;
            d["attached"] = attached;
            return d;
        }

        // ------------------------------------------------------------------ notifications

        private void AppendListChangedIfNeeded(List<string> output)
        {
            if (_advertisedSignature != null && _advertisedSignature != _revit.ToolsSignature)
            {
                _advertisedSignature = _revit.ToolsSignature;
                var n = new Dictionary<string, object>();
                n["jsonrpc"] = "2.0";
                n["method"] = "notifications/tools/list_changed";
                output.Add(Json.Serialize(n));
            }
        }

        // ------------------------------------------------------------------ message builders

        internal static Dictionary<string, object> ToolResult(string text, Dictionary<string, object> structured, bool isError)
        {
            var content = new Dictionary<string, object>();
            content["type"] = "text";
            content["text"] = text;
            var result = new Dictionary<string, object>();
            result["content"] = new List<object> { content };
            if (structured != null) { result["structuredContent"] = structured; }
            if (isError) { result["isError"] = true; }
            return result;
        }

        private static string ResultLine(object id, object result)
        {
            var d = new Dictionary<string, object>();
            d["jsonrpc"] = "2.0";
            d["id"] = id;
            d["result"] = result;
            return Json.Serialize(d);
        }

        private static string ErrorLine(object id, int code, string message)
        {
            var err = new Dictionary<string, object>();
            err["code"] = code;
            err["message"] = message;
            var d = new Dictionary<string, object>();
            d["jsonrpc"] = "2.0";
            d["id"] = id;
            d["error"] = err;
            return Json.Serialize(d);
        }
    }
}
