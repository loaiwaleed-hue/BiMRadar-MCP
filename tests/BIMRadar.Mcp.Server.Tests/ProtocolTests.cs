using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static Dictionary<string, object> Obj(object o) { return (Dictionary<string, object>)o; }

        private static void RegisterProtocol()
        {
            Add("mcp: initialize echoes every supported protocol version", () =>
            {
                foreach (string v in new[] { "2025-06-18", "2025-03-26", "2024-11-05" })
                {
                    var h = new Harness();
                    var r = Harness.Result(h.Send("initialize", new Dictionary<string, object>
                    {
                        { "protocolVersion", v }, { "capabilities", new Dictionary<string, object>() },
                        { "clientInfo", new Dictionary<string, object> { { "name", "t" }, { "version", "1" } } }
                    })[0]);
                    Equal(v, r["protocolVersion"], "echoed version " + v);
                }
            });

            Add("mcp: initialize with an unknown version answers with the newest supported one", () =>
            {
                var h = new Harness();
                var r = Harness.Result(h.Send("initialize", new Dictionary<string, object> { { "protocolVersion", "1999-01-01" } })[0]);
                Equal("2025-06-18", r["protocolVersion"], "fallback version");
            });

            Add("mcp: initialize result has serverInfo, version and tools.listChanged", () =>
            {
                var h = new Harness();
                var resp = h.Send("initialize", new Dictionary<string, object> { { "protocolVersion", "2025-06-18" } })[0];
                Equal("2.0", resp["jsonrpc"], "jsonrpc");
                var r = Harness.Result(resp);
                var info = Obj(r["serverInfo"]);
                Equal("bimradar-mcp", info["name"], "server name");
                Equal("9.9.9", info["version"], "server version");
                var tools = Obj(Obj(r["capabilities"])["tools"]);
                Equal(true, tools["listChanged"], "listChanged");
            });

            Add("mcp: notifications/initialized and other notifications get no answer", () =>
            {
                var h = new Harness();
                Equal(0, h.Server.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}").Count, "initialized");
                Equal(0, h.Server.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}").Count, "cancelled");
                Equal(0, h.Server.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"whatever\"}").Count, "unknown notification");
            });

            Add("mcp: ping returns an empty result and string/number ids are echoed", () =>
            {
                var h = new Harness();
                var a = Harness.Parse(h.Server.Handle("{\"jsonrpc\":\"2.0\",\"id\":\"abc\",\"method\":\"ping\"}"))[0];
                Equal("abc", a["id"], "string id");
                Equal(0, Obj(a["result"]).Count, "empty result");
                var b = Harness.Parse(h.Server.Handle("{\"jsonrpc\":\"2.0\",\"id\":42,\"method\":\"ping\"}"))[0];
                Equal(42L, b["id"], "number id");
            });

            Add("mcp: malformed input becomes JSON-RPC errors, never an exception", () =>
            {
                var h = new Harness();
                var bad = Harness.Parse(h.Server.Handle("{nope"))[0];
                Equal((long)ErrorCodes.ParseError, Obj(bad["error"])["code"], "parse error");
                Equal(null, bad["id"], "null id");

                var batch = Harness.Parse(h.Server.Handle("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]"))[0];
                Equal((long)ErrorCodes.InvalidRequest, Obj(batch["error"])["code"], "batch rejected");

                var unknown = h.Send("resources/list")[0];
                Equal((long)ErrorCodes.MethodNotFound, Obj(unknown["error"])["code"], "unknown method");

                var noName = h.Send("tools/call", new Dictionary<string, object>())[0];
                Equal((long)ErrorCodes.InvalidParams, Obj(noName["error"])["code"], "missing tool name");

                var badArgs = h.Send("tools/call", new Dictionary<string, object> { { "name", "list_sessions" }, { "arguments", new List<object>() } })[0];
                Equal((long)ErrorCodes.InvalidParams, Obj(badArgs["error"])["code"], "arguments not an object");

                var badParams = Harness.Parse(h.Server.Handle("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"ping\",\"params\":[1]}"))[0];
                Equal((long)ErrorCodes.InvalidParams, Obj(badParams["error"])["code"], "params not an object");
            });

            Add("mcp: tools/list with no Revit session offers only the server's own tools", () =>
            {
                var h = new Harness();
                var r = h.Send("tools/list")[0];
                var names = Harness.ToolNames(r);
                Equal("list_sessions,attach_session,list_revit_tools,call_revit_tool,list_navisworks_tools,call_navisworks_tool,clash_to_revit,save_recipe,list_recipes,get_recipe,run_recipe,delete_recipe", string.Join(",", names), "own tools");
                var attach = Obj(((List<object>)Harness.Result(r)["tools"])[1]);
                var pidSchema = Obj(Obj(Obj(attach["inputSchema"])["properties"])["pid"]);
                Equal("integer", pidSchema["type"], "pid schema");
            });

            Add("pretty json: indented output round-trips", () =>
            {
                var d = new Dictionary<string, object>
                {
                    { "a", 1L }, { "list", new List<object> { "x", new Dictionary<string, object> { { "k", true } } } },
                    { "empty", new Dictionary<string, object>() }, { "none", null }
                };
                string pretty = PrettyJson.Format(d);
                True(pretty.Contains("\n  \"a\": 1"), "indented property");
                Equal(Json.Serialize(d), Json.Serialize(Json.Parse(pretty)), "same data after re-parse");
            });
        }

        private static void RegisterSessions()
        {
            Add("sessions: selector rules (none, one, many, requested pid)", () =>
            {
                string err;
                var none = new List<SessionInfo>();
                True(SessionSelector.Select(none, null, out err) == null && err.Contains("No Revit session found"), "none");

                var s1 = new FakeRevit { Pid = 10 }.ToSession("A");
                var s2 = new FakeRevit { Pid = 20 }.ToSession("B");
                Equal(10, SessionSelector.Select(new List<SessionInfo> { s1 }, null, out err).Pid, "single session is the default");

                True(SessionSelector.Select(new List<SessionInfo> { s1, s2 }, null, out err) == null, "several without pid");
                True(err.Contains("pid 10") && err.Contains("pid 20") && err.Contains("attach_session"), "error lists the choices");

                Equal(20, SessionSelector.Select(new List<SessionInfo> { s1, s2 }, 20, out err).Pid, "requested pid");
                True(SessionSelector.Select(new List<SessionInfo> { s1, s2 }, 99, out err) == null && err.Contains("pid 99"), "unknown pid");
            });

            Add("sessions: list_sessions shows live sessions and the attached flag, never the token", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "Alpha");
                h.AddRevit(20, "Beta");
                var before = h.Call("list_sessions")[0];
                var sessions = (List<object>)Obj(Harness.Result(before)["structuredContent"])["sessions"];
                Equal(2, sessions.Count, "two sessions");
                True(sessions.All(s => Equal2(Obj(s)["attached"], false)), "none attached");

                h.Call("attach_session", new Dictionary<string, object> { { "pid", 20L } });
                var after = h.Call("list_sessions")[0];
                var list = ((List<object>)Obj(Harness.Result(after)["structuredContent"])["sessions"]).Select(Obj).ToList();
                Equal(true, list.First(s => (long)s["pid"] == 20)["attached"], "20 attached");
                Equal(false, list.First(s => (long)s["pid"] == 10)["attached"], "10 not attached");
                Equal("Beta", list.First(s => (long)s["pid"] == 20)["activeDocTitle"], "doc title");
                True(!Harness.Text(after).Contains(h.Factory.Revits[10].Token), "token not exposed");
                True(!Harness.Text(after).Contains("token"), "no token field");
            });

            Add("sessions: attach_session without pid attaches the only session", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                var r = h.Call("attach_session")[0];
                True(!Harness.IsError(r), "no error");
                Equal(true, Obj(Harness.Result(r)["structuredContent"])["attached"], "attached");
                Equal(10, h.Client.Attached.Pid, "attached pid");
            });

            Add("sessions: attach_session errors are tool results with isError", () =>
            {
                var h = new Harness();
                var none = h.Call("attach_session")[0];
                True(Harness.IsError(none) && Harness.Text(none).Contains("No Revit session found"), "no sessions");

                h.AddRevit(10);
                h.AddRevit(20);
                var many = h.Call("attach_session")[0];
                True(Harness.IsError(many) && Harness.Text(many).Contains("pid 10") && Harness.Text(many).Contains("pid 20"), "several: lists choices");

                var unknown = h.Call("attach_session", new Dictionary<string, object> { { "pid", 99L } })[0];
                True(Harness.IsError(unknown), "unknown pid");

                var badType = h.Call("attach_session", new Dictionary<string, object> { { "pid", "abc" } })[0];
                True(Harness.IsError(badType) && Harness.Text(badType).Contains("integer"), "pid must be an integer");
            });

            Add("sessions: real discovery files - stale pids are skipped", () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "bimradar-srv-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var alive = new FakeRevit { Pid = Environment.ProcessId }.ToSession("Live");
                    var dead = new FakeRevit { Pid = int.MaxValue - 1 }.ToSession("Dead");
                    SessionStore.Write(dir, alive, null);
                    SessionStore.Write(dir, dead, null);
                    var live = new DiscoverySessionCatalog(dir).ReadLive();
                    Equal(1, live.Count, "one live session");
                    Equal("Live", live[0].ActiveDocTitle, "the live one");
                }
                finally { if (Directory.Exists(dir)) { Directory.Delete(dir, true); } }
            });
        }

        private static bool Equal2(object a, object b) { return Equals(a, b); }
    }
}
