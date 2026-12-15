using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static Dictionary<string, object> Args(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) { d[(string)kv[i]] = kv[i + 1]; }
            return d;
        }

        private static void RegisterMetaTools()
        {
            Add("meta: call_revit_tool and list_revit_tools are always listed, with schemas", () =>
            {
                var h = new Harness();
                var list = ((List<object>)Harness.Result(h.Send("tools/list")[0])["tools"]).Select(Obj).ToList();
                var call = list.First(t => (string)t["name"] == "call_revit_tool");
                var schema = Obj(call["inputSchema"]);
                Equal("name", string.Join(",", ((List<object>)schema["required"]).Select(x => (string)x)), "required");
                var props = Obj(schema["properties"]);
                Equal("string", Obj(props["name"])["type"], "name type");
                Equal("object", Obj(props["arguments"])["type"], "arguments type");
                True(list.Any(t => (string)t["name"] == "list_revit_tools"), "list_revit_tools present");
            });

            Add("meta: list_revit_tools returns names, descriptions and schemas (auto-attaches the single session)", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "Alpha", "get_project_info", "other_tool");
                var r = h.Call("list_revit_tools")[0];
                True(!Harness.IsError(r), "ok");
                var tools = ((List<object>)Obj(Harness.Result(r)["structuredContent"])["tools"]).Select(Obj).ToList();
                Equal("get_project_info,other_tool", string.Join(",", tools.Select(t => (string)t["name"])), "names");
                Equal("desc of other_tool", tools[1]["description"], "description");
                Equal("object", Obj(tools[0]["inputSchema"])["type"], "schema");
                Equal(true, tools[0]["readOnly"], "readOnly");
                Equal(10, h.Client.Attached.Pid, "attached");
            });

            Add("meta: list_revit_tools with no or several sessions gives actionable tool errors", () =>
            {
                var h = new Harness();
                var none = h.Call("list_revit_tools")[0];
                True(Harness.IsError(none) && Harness.Text(none).Contains("Start in the BIMRadar"), "no session");
                h.AddRevit(10);
                h.AddRevit(20);
                var many = h.Call("list_revit_tools")[0];
                True(Harness.IsError(many) && Harness.Text(many).Contains("attach_session"), "several");
            });

            Add("meta: call_revit_tool forwards to Revit with the same result shape as a direct call", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10, "Alpha");
                var viaMeta = h.Call("call_revit_tool", Args("name", "get_project_info"))[0];
                var direct = h.Call("get_project_info")[0];
                True(!Harness.IsError(viaMeta), "not an error");
                Equal(Json.Serialize(Harness.Result(direct)), Json.Serialize(Harness.Result(viaMeta)), "identical results");
                Equal(2, revit.Executed, "ran twice in Revit");
                Equal("Project 10", Obj(Harness.Result(viaMeta)["structuredContent"])["title"], "title");
            });

            Add("meta: call_revit_tool passes arguments through to Revit", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                h.Call("call_revit_tool", Args("name", "get_project_info", "arguments", Args("verbose", true)));
                True(revit.LastArguments != null && revit.LastArguments.ContainsKey("verbose") && (bool)revit.LastArguments["verbose"], "arguments forwarded");
            });

            Add("meta: call_revit_tool maps Revit errors like a direct call", () =>
            {
                var h = new Harness();
                h.AddRevit(10, "Alpha", "get_project_info", "busy", "nodoc", "slow", "boom");
                foreach (string tool in new[] { "busy", "nodoc", "slow", "boom" })
                {
                    var direct = h.Call(tool)[0];
                    var meta = h.Call("call_revit_tool", Args("name", tool))[0];
                    True(Harness.IsError(meta), tool + " is an error");
                    Equal(Harness.Text(direct), Harness.Text(meta), tool + " same text");
                }
            });

            Add("meta: call_revit_tool input problems are tool errors with guidance", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10, "Alpha", "get_project_info", "other_tool");
                var noName = h.Call("call_revit_tool")[0];
                True(Harness.IsError(noName) && Harness.Text(noName).Contains("'name'"), "missing name");
                var badArgs = h.Call("call_revit_tool", Args("name", "get_project_info", "arguments", "x"))[0];
                True(Harness.IsError(badArgs) && Harness.Text(badArgs).Contains("'arguments' must be an object"), "bad arguments");
                var unknown = h.Call("call_revit_tool", Args("name", "nope"))[0];
                True(Harness.IsError(unknown) && Harness.Text(unknown).Contains("Unknown Revit tool 'nope'")
                    && Harness.Text(unknown).Contains("get_project_info, other_tool"), "unknown lists available");
                var own = h.Call("call_revit_tool", Args("name", "call_revit_tool"))[0];
                True(Harness.IsError(own) && Harness.Text(own).Contains("not a Revit tool"), "no recursion");
                Equal(0, revit.Executed, "nothing ran in Revit");
            });

            Add("meta: call_revit_tool reconnects after a drop like a direct call", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                h.Call("call_revit_tool", Args("name", "get_project_info"));
                Equal(1, revit.Connects, "first connect");
                h.Factory.LastLink.Drop = DropMode.BeforeSend;
                var r = h.Call("call_revit_tool", Args("name", "get_project_info"))[0];
                True(!Harness.IsError(r), "recovered");
                Equal(2, revit.Connects, "reconnected");
            });
        }
    }
}
