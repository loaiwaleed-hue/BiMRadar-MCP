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
            "BIMRadar MCP works inside a running Autodesk Revit session on this PC. Use list_sessions to see running Revit sessions, "
            + "attach_session to choose one when several are running (a single session is attached automatically), "
            + "then call the Revit tools, for example get_project_info. If your client does not show the Revit tools directly, "
            + "use list_revit_tools to see them and call_revit_tool to run one by name.";

        private static readonly string[] OwnToolNames = { "list_sessions", "attach_session", "list_revit_tools", "call_revit_tool" };

        private readonly RevitClient _client;
        private readonly string _version;
        private readonly ILog _log;
        private string _advertisedSignature; // null until the client asked for tools/list

        internal McpServer(RevitClient client, string version, ILog log)
        {
            _client = client;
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
            _client.TryAutoAttach();

            var list = new List<object>();
            list.Add(ListSessionsTool());
            list.Add(AttachSessionTool());
            list.Add(ListRevitToolsTool());
            list.Add(CallRevitToolTool());
            foreach (object t in _client.RevitTools)
            {
                string name = RevitClient.ToolName(t);
                if (Array.IndexOf(OwnToolNames, name) >= 0) { continue; } // server-own tools win
                list.Add(ConvertRevitTool((Dictionary<string, object>)t));
            }

            _advertisedSignature = _client.ToolsSignature;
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
            d["description"] = "Lists the running Revit sessions that have BIMRadar MCP started: pid, Revit year, active document, "
                + "route, and which one this server is attached to. Read-only.";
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
            d["description"] = "Attaches to a running Revit session so its tools can be used. Without 'pid' it attaches to the only running "
                + "session; with several sessions, pass the pid shown by list_sessions. Does not change anything in Revit.";
            d["inputSchema"] = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "pid", new Dictionary<string, object>
                            {
                                { "type", "integer" },
                                { "description", "Process id of the Revit session (see list_sessions)." }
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
                    case "list_revit_tools": return ListRevitTools();
                    case "call_revit_tool": return CallRevitToolByName(args);
                    default: return CallRevitTool(name, args);
                }
            }
            catch (ServerToolException ex)
            {
                return ToolResult(ex.Message, null, true);
            }
        }

        private object ListSessions()
        {
            int? attachedPid = _client.Attached != null ? (int?)_client.Attached.Pid : null;
            var sessions = new List<object>();
            foreach (SessionInfo s in _client.LiveSessions())
            {
                sessions.Add(Describe(s, attachedPid.HasValue && attachedPid.Value == s.Pid ? true : false));
            }
            var data = new Dictionary<string, object>();
            data["sessions"] = sessions;
            return ToolResult(PrettyJson.Format(data), data, false);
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

            SessionInfo s = _client.Attach(pid);
            var names = new List<object>();
            foreach (object t in _client.RevitTools) { names.Add(RevitClient.ToolName(t)); }

            var data = new Dictionary<string, object>();
            data["attached"] = true;
            data["session"] = Describe(s, true);
            data["revitTools"] = names;
            return ToolResult(PrettyJson.Format(data), data, false);
        }

        private object ListRevitTools()
        {
            _client.EnsureConnected(); // auto-attach when exactly one session is live
            var tools = new List<object>();
            foreach (object t in _client.RevitTools)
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
            return ToolResult(PrettyJson.Format(data), data, false);
        }

        private object CallRevitToolByName(Dictionary<string, object> args)
        {
            object nameObj;
            if (!args.TryGetValue("name", out nameObj) || !(nameObj is string) || ((string)nameObj).Length == 0)
            {
                throw new ServerToolException("call_revit_tool needs a string 'name' (see list_revit_tools).");
            }
            string name = (string)nameObj;
            if (Array.IndexOf(OwnToolNames, name) >= 0)
            {
                throw new ServerToolException("'" + name + "' is not a Revit tool: call it directly instead of through call_revit_tool.");
            }

            var inner = new Dictionary<string, object>(StringComparer.Ordinal);
            object rawArgs;
            if (args.TryGetValue("arguments", out rawArgs) && rawArgs != null)
            {
                inner = rawArgs as Dictionary<string, object>;
                if (inner == null) { throw new ServerToolException("'arguments' must be an object."); }
            }

            _client.EnsureConnected();
            if (!_client.HasTool(name))
            {
                var names = new List<string>();
                foreach (object t in _client.RevitTools) { names.Add(RevitClient.ToolName(t)); }
                throw new ServerToolException("Unknown Revit tool '" + name + "'. Available: " + string.Join(", ", names) + ".");
            }
            return ForwardToRevit(name, inner);
        }

        private object CallRevitTool(string name, Dictionary<string, object> args)
        {
            _client.EnsureConnected(); // auto-attach when exactly one session is live; loads Revit's tool list
            if (!_client.HasTool(name))
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Unknown tool '" + name + "'. Use tools/list to see the available tools.");
            }

            return ForwardToRevit(name, args);
        }

        private object ForwardToRevit(string name, Dictionary<string, object> args)
        {
            object result = _client.Call(name, args);
            var structured = result as Dictionary<string, object> ?? new Dictionary<string, object> { { "value", result } };
            return ToolResult(PrettyJson.Format(result), structured, false);
        }

        private static Dictionary<string, object> Describe(SessionInfo s, bool attached)
        {
            var d = new Dictionary<string, object>();
            d["pid"] = s.Pid;
            d["revitYear"] = s.RevitYear;
            d["activeDocTitle"] = s.ActiveDocTitle;
            d["route"] = s.Route;
            d["attached"] = attached;
            return d;
        }

        // ------------------------------------------------------------------ notifications

        private void AppendListChangedIfNeeded(List<string> output)
        {
            if (_advertisedSignature != null && _advertisedSignature != _client.ToolsSignature)
            {
                _advertisedSignature = _client.ToolsSignature;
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
