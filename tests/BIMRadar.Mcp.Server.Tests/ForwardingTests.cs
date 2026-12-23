using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static void RegisterForwarding()
        {
            Add("tools: one live session is attached by tools/list and its tools are merged", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "Alpha", "get_project_info", "other_tool");
                var r = h.Send("tools/list")[0];
                Equal("list_sessions,attach_session,list_revit_tools,call_revit_tool,list_navisworks_tools,call_navisworks_tool,clash_to_revit,save_recipe,list_recipes,get_recipe,run_recipe,delete_recipe,get_project_info,other_tool", string.Join(",", Harness.ToolNames(r)), "merged list");
                var gpi = ((List<object>)Harness.Result(r)["tools"]).Select(Obj).First(t => (string)t["name"] == "get_project_info");
                Equal(true, Obj(gpi["annotations"])["readOnlyHint"], "readOnly becomes readOnlyHint");
                Equal("desc of get_project_info", gpi["description"], "description kept");
                Equal("object", Obj(gpi["inputSchema"])["type"], "schema kept");
            });

            Add("tools: several sessions - Revit tools appear only after attach_session", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddRevit(20);
                Equal("list_sessions,attach_session,list_revit_tools,call_revit_tool,list_navisworks_tools,call_navisworks_tool,clash_to_revit,save_recipe,list_recipes,get_recipe,run_recipe,delete_recipe", string.Join(",", Harness.ToolNames(h.Send("tools/list")[0])), "before attach");
                h.Call("attach_session", new Dictionary<string, object> { { "pid", 10L } });
                Equal("list_sessions,attach_session,list_revit_tools,call_revit_tool,list_navisworks_tools,call_navisworks_tool,clash_to_revit,save_recipe,list_recipes,get_recipe,run_recipe,delete_recipe,get_project_info", string.Join(",", Harness.ToolNames(h.Send("tools/list")[0])), "after attach");
            });

            Add("tools: a Revit tool named like a server tool cannot shadow it", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "A", "list_sessions", "get_project_info");
                var names = Harness.ToolNames(h.Send("tools/list")[0]);
                Equal(1, names.Count(n => n == "list_sessions"), "list_sessions once");
            });

            Add("call: tools/call forwards to Revit and returns text + structuredContent", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10, "Alpha");
                h.Send("tools/list");
                var r = h.Call("get_project_info")[0];
                True(!Harness.IsError(r), "not an error");
                var structured = Obj(Harness.Result(r)["structuredContent"]);
                Equal("Project 10", structured["title"], "structured title");
                Equal(3L, structured["levelCount"], "structured levelCount");
                string text = Harness.Text(r);
                True(text.Contains("\n  \"title\": \"Project 10\""), "pretty JSON text");
                Equal(Json.Serialize(structured), Json.Serialize(Json.Parse(text)), "text and structured agree");
                Equal(1, revit.Executed, "ran once in Revit");
            });

            Add("call: first Revit tool call auto-attaches when exactly one session is live", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                var r = h.Call("get_project_info")[0];
                True(!Harness.IsError(r), "worked without tools/list or attach");
                Equal(10, h.Client.Attached.Pid, "attached");
            });

            Add("call: no session and several sessions give actionable tool errors", () =>
            {
                var h = new Harness();
                var none = h.Call("get_project_info")[0];
                True(Harness.IsError(none) && Harness.Text(none).Contains("Start in the BIMRadar"), "no session: how to start");

                h.AddRevit(10);
                h.AddRevit(20);
                var many = h.Call("get_project_info")[0];
                True(Harness.IsError(many) && Harness.Text(many).Contains("attach_session") && Harness.Text(many).Contains("pid 20"), "several: choose");
            });

            Add("call: unknown tool is a protocol error", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                var r = h.Call("does_not_exist")[0];
                Equal((long)ErrorCodes.InvalidParams, Obj(r["error"])["code"], "invalid params");
            });

            Add("errors: Revit errors reach the AI as isError tool results with a clear text", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "A", "busy", "nodoc", "slow", "boom");
                h.Send("tools/list");

                var busy = h.Call("busy")[0];
                True(Harness.IsError(busy) && Harness.Text(busy).Contains("Revit is busy"), "busy");
                True(!busy.ContainsKey("error"), "busy is not a protocol error");

                var nodoc = h.Call("nodoc")[0];
                True(Harness.IsError(nodoc) && Harness.Text(nodoc).Contains("No document is open"), "no document");

                var slow = h.Call("slow")[0];
                True(Harness.IsError(slow) && Harness.Text(slow).Contains("did not finish"), "timeout");

                var boom = h.Call("boom")[0];
                True(Harness.IsError(boom) && Harness.Text(boom).Contains("failed"), "tool failure");
            });

            Add("errors: gate off - preview works, apply gives the AI the setting to change, as a tool error", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "A", "gated");
                var preview = h.Call("gated")[0];
                True(!Harness.IsError(preview) && Obj(Harness.Result(preview)["structuredContent"])["applyEnabled"].Equals(false), "preview allowed while the gate is off");
                var apply = new Dictionary<string, object> { { "dry_run", false } };
                var r = h.Call("gated", apply)[0];
                True(Harness.IsError(r) && Harness.Text(r).Contains("allowWrites") && Harness.Text(r).Contains("Nothing was changed"), "names the setting");
                True(!Harness.Text(r).Contains("Revit reported an error"), "no technical wrapper");
                var via = h.Call("call_revit_tool", new Dictionary<string, object> { { "name", "gated" }, { "arguments", apply } })[0];
                Equal(Harness.Text(r), Harness.Text(via), "same through call_revit_tool");
            });

            Add("errors: unauthorized (wrong token) and invalid reply are tool errors", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                h.Catalog.Sessions[0].Token = "stale-token";
                var r = h.Call("get_project_info")[0];
                True(Harness.IsError(r) && Harness.Text(r).Contains("rejected the session token"), "unauthorized");

                h.Catalog.Sessions[0].Token = revit.Token;
                revit.RawReplyOverride = "this is not json";
                var bad = h.Call("get_project_info")[0];
                True(Harness.IsError(bad) && Harness.Text(bad).Contains("invalid reply"), "invalid reply");
            });

            Add("errors: pipe not accepting (Revit not responding / client limit) and missing pipe", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                revit.BusyForConnect = true;
                var busy = h.Call("get_project_info")[0];
                True(Harness.IsError(busy) && Harness.Text(busy).Contains("Revit is not responding (modal dialog / long command) or its pipe client limit (8) is reached"), "busy or not responding");
                True(!h.Client.Connected, "not connected");

                revit.BusyForConnect = false;
                revit.Exists = false;
                var gone = h.Call("get_project_info")[0];
                True(Harness.IsError(gone) && Harness.Text(gone).Contains("not reachable"), "unreachable");

                revit.Exists = true;
                True(!Harness.IsError(h.Call("get_project_info")[0]), "works again once the pipe is free");
            });
        }
    }
}
