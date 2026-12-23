using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static void RegisterReconnect()
        {
            Add("reconnect: connection dropped before the send - next call reconnects and the call runs exactly once", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                True(!Harness.IsError(h.Call("get_project_info")[0]), "first call");
                Equal(1, revit.Connects, "one connection");

                h.Factory.LastLink.Drop = DropMode.BeforeSend; // Revit pressed Stop then Start
                var r = h.Call("get_project_info")[0];
                True(!Harness.IsError(r), "transparent reconnect");
                Equal(2, revit.Connects, "second connection");
                Equal(2, revit.Executed, "each call ran once, nothing duplicated");
            });

            Add("forwarding: a tool that reports a long run limit is waited for; others use the default", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10, "A", "get_project_info", "export_nwc");
                revit.TimeoutSeconds["export_nwc"] = 600;
                True(!Harness.IsError(h.Call("export_nwc")[0]), "long call");
                True(!Harness.IsError(h.Call("get_project_info")[0]), "short call");
                Equal("615000", string.Join(",", h.Factory.LastLink.Waits), "only the long tool got its own wait");
            });

            Add("reconnect: connection lost after the send is reported, not retried; the next call reconnects", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                h.Call("get_project_info");
                h.Factory.LastLink.Drop = DropMode.AfterSend;

                var lost = h.Call("get_project_info")[0];
                True(Harness.IsError(lost) && Harness.Text(lost).Contains("unknown"), "result unknown message");
                Equal(2, revit.Executed, "ran once for the lost call, not retried");
                True(!h.Client.Connected, "marked detached");

                var next = h.Call("get_project_info")[0];
                True(!Harness.IsError(next), "reconnects on the next call");
                Equal(3, revit.Executed, "third run");
            });

            Add("reconnect: new token after Revit Start is picked up from the discovery file", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                h.Call("get_project_info");
                h.Factory.LastLink.Drop = DropMode.BeforeSend;

                revit.Token = Auth.NewToken();                // Stop, Start: new token, same pid
                h.Catalog.Sessions[0].Token = revit.Token;    // new discovery file content
                True(!Harness.IsError(h.Call("get_project_info")[0]), "uses the re-read token");
            });

            Add("reconnect: attached session gone, exactly one other live - attaches to it", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "A", "get_project_info");
                h.AddRevit(20, "B", "get_project_info", "extra_tool");
                h.Call("attach_session", new Dictionary<string, object> { { "pid", 10L } });
                h.Send("tools/list");

                h.RemoveRevit(10);                              // Revit 10 closed
                h.Factory.Links.ForEach(l => l.Drop = DropMode.BeforeSend);
                var outputs = h.Call("get_project_info");
                True(!Harness.IsError(outputs[0]), "call succeeded on the other session");
                Equal(20, h.Client.Attached.Pid, "now attached to 20");
                True(outputs.Any(o => Equals(o.ContainsKey("method") ? o["method"] : null, "notifications/tools/list_changed")),
                    "tools/list_changed sent because the tool set changed");
            });

            Add("reconnect: attached session gone and several others live - error asks to choose", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddRevit(20);
                h.AddRevit(30);
                h.Call("attach_session", new Dictionary<string, object> { { "pid", 10L } });
                h.RemoveRevit(10);
                h.Factory.LastLink.Drop = DropMode.BeforeSend;
                var r = h.Call("get_project_info")[0];
                True(Harness.IsError(r) && Harness.Text(r).Contains("you were attached to was closed") && Harness.Text(r).Contains("attach_session"), "explains and lists");
            });

            Add("reconnect: attached Revit still running but MCP stopped - clear message, no silent switch, Start reconnects", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "A");
                h.AddRevit(20, "B");
                h.Call("attach_session", new Dictionary<string, object> { { "pid", 10L } });

                // Stop pressed in Revit 10: pipe and discovery entry gone, but the Revit process lives on.
                var revit10 = h.Factory.Revits[10];
                h.RemoveRevit(10);
                h.RunningRevitPids.Add(10);
                h.Factory.LastLink.Drop = DropMode.BeforeSend;

                var r = h.Call("get_project_info")[0];
                True(Harness.IsError(r), "error");
                string text = Harness.Text(r);
                True(text.Contains("BIMRadar MCP is stopped in this Revit session (pid 10)"), "stopped wording: " + text);
                True(text.Contains("press Start"), "tells the user to press Start");
                True(!text.Contains("closed") && !text.Contains("attach_session"), "not the closed wording");
                Equal(10, h.Client.Attached.Pid, "still attached to the same session");
                Equal(0, revit10.Executed, "nothing ran on the stopped session");
                Equal(0, h.Factory.Revits[20].Connects, "did not connect to the other Revit");

                // Start pressed again: same pid returns to discovery and the next call just works.
                h.Catalog.Sessions.Add(revit10.ToSession("A"));
                h.Factory.Revits[10] = revit10;
                True(!Harness.IsError(h.Call("get_project_info")[0]), "reconnects to the same session");
                Equal(10, h.Client.Attached.Pid, "same session");
            });

            Add("reconnect: a process that is not Revit (pid reused) counts as closed", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddRevit(20, "B");
                h.Call("attach_session", new Dictionary<string, object> { { "pid", 10L } });
                h.RemoveRevit(10);
                h.Factory.LastLink.Drop = DropMode.BeforeSend;
                // RunningRevitPids does not contain 10: the probe says it is not a running Revit.
                var r = h.Call("get_project_info")[0];
                True(!Harness.IsError(r), "falls back to the only live session");
                Equal(20, h.Client.Attached.Pid, "attached to 20");
            });

            Add("reconnect: the real probe says no for a missing pid and for a non-Revit process", () =>
            {
                True(!AppProfile.Revit.IsRunning(int.MaxValue - 1), "no such process");
                True(!AppProfile.Revit.IsRunning(Environment.ProcessId), "the test runner is not Revit");
            });

            Add("list_changed: sent after attach_session switches to a session with different tools, not otherwise", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "A", "get_project_info");
                h.AddRevit(20, "B", "get_project_info", "extra_tool");
                h.AddRevit(30, "C", "get_project_info");

                var first = h.Call("attach_session", new Dictionary<string, object> { { "pid", 10L } });
                Equal(1, first.Count, "no notification before the client ever listed tools");

                h.Send("tools/list");
                var same = h.Call("attach_session", new Dictionary<string, object> { { "pid", 30L } });
                Equal(1, same.Count, "same tool set: no notification");

                var changed = h.Call("attach_session", new Dictionary<string, object> { { "pid", 20L } });
                Equal(2, changed.Count, "different tool set: notification follows the response");
                Equal("notifications/tools/list_changed", changed[1]["method"], "method");
                True(!changed[1].ContainsKey("id"), "a notification has no id");
                Equal("2.0", changed[1]["jsonrpc"], "jsonrpc");
                True(Harness.ToolNames(h.Send("tools/list")[0]).Contains("extra_tool"), "new tool listed");
            });
        }

        private static void RegisterStdio()
        {
            Add("stdio: only JSON-RPC messages reach stdout; logs go elsewhere; Console.Out stays untouched", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                var input = new StringReader(string.Join("\n", new[]
                {
                    "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}",
                    "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
                    "",
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}",
                    "garbage that is not json",
                    "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"get_project_info\",\"arguments\":{}}}",
                    "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"no_such_tool\"}}",
                    "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"ping\"}"
                }) + "\n");

                var stdout = new StringWriter();
                var originalOut = Console.Out;
                var captured = new StringWriter();
                Console.SetOut(captured);
                try { StdioHost.Run(input, stdout, h.Server, h.Log); }
                finally { Console.SetOut(originalOut); }

                Equal("", captured.ToString(), "nothing written through Console.Out");
                string[] lines = stdout.ToString().Split('\n').Where(l => l.Length > 0).ToArray();
                Equal(6, lines.Length, "initialize, tools/list, parse error, tools/call, unknown tool error, ping");
                foreach (string l in lines)
                {
                    var m = (Dictionary<string, object>)Json.Parse(l);   // every line is valid JSON...
                    Equal("2.0", m["jsonrpc"], "...and a JSON-RPC 2.0 message: " + l);
                }
                True(!stdout.ToString().Contains("\r"), "LF line endings only");
                True(h.Log.Lines.Count > 0, "diagnostics went to the log instead");
                True(h.Log.Lines.Any(x => x.Contains("shutting down")), "shutdown logged");
            });

            Add("stdio: an oversized message stops the server without unbounded buffering", () =>
            {
                var h = new Harness();
                var input = new StringReader(new string('x', StdioHost.MaxLineChars + 10));
                var stdout = new StringWriter();
                StdioHost.Run(input, stdout, h.Server, h.Log);
                Equal("", stdout.ToString(), "no output");
                True(h.Log.Lines.Any(x => x.StartsWith("ERROR")), "error logged");
            });
        }
    }
}
