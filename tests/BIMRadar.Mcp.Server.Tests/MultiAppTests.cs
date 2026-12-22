using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static Dictionary<string, object> Structured(Dictionary<string, object> response)
        {
            return Obj(Harness.Result(response)["structuredContent"]);
        }

        private static void RegisterMultiApp()
        {
            Add("discovery: a file without 'app' is a Revit session, appYear taken from revitYear", () =>
            {
                var s = SessionInfo.TryParse("{\"pid\":5,\"revitYear\":\"2024\",\"pipeName\":\"BIMRadarMcp-5\",\"token\":\"t\"}");
                Equal("revit", s.App, "app");
                Equal("2024", s.AppYear, "appYear");
                Equal("2024", s.RevitYear, "revitYear");
            });

            Add("discovery: app and appYear round-trip; a Navisworks file has no revitYear", () =>
            {
                var s = new SessionInfo { Pid = 7, App = "navisworks", AppYear = "2026", PipeName = "BIMRadarMcp-nw-7", Token = "t" };
                True(!s.ToDictionary().ContainsKey("revitYear"), "no revitYear");
                var back = SessionInfo.TryParse(s.ToJson());
                Equal("navisworks", back.App, "app");
                Equal("2026", back.AppYear, "appYear");
                True(back.RevitYear == null, "revitYear null");
            });

            Add("multi: list_sessions shows app, appYear and attached per application", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddNavisworks(20);
                h.Call("attach_session", Args("pid", 20L));
                var sessions = ((List<object>)Structured(h.Call("list_sessions")[0])["sessions"]).Select(Obj).ToList();
                Equal("revit", sessions[0]["app"], "revit app");
                Equal("2022", sessions[0]["appYear"], "revit year");
                Equal(false, sessions[0]["attached"], "revit not attached");
                Equal("navisworks", sessions[1]["app"], "nw app");
                Equal("2025", sessions[1]["appYear"], "nw year");
                Equal(true, sessions[1]["attached"], "nw attached");
            });

            Add("multi: one Revit and one Navisworks session stay attached at the same time", () =>
            {
                var h = new Harness();
                var revit = h.AddRevit(10);
                var nw = h.AddNavisworks(20);
                True(!Harness.IsError(h.Call("attach_session", Args("pid", 10L))[0]), "revit");
                var r = h.Call("attach_session", Args("pid", 20L))[0];
                Equal("get_document_info", ((List<object>)Structured(r)["navisworksTools"])[0], "nw tools");
                Equal(10, h.Client.Attached.Pid, "revit still attached");
                Equal(20, h.Navisworks.Attached.Pid, "nw attached");

                h.Call("get_project_info");
                h.Call("call_navisworks_tool", Args("name", "get_document_info"));
                Equal(1, revit.Executed, "revit ran once");
                Equal(1, nw.Executed, "nw ran once");
            });

            Add("multi: attach_session without pid attaches the only session of each application", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddNavisworks(20);
                var r = h.Call("attach_session")[0];
                True(!Harness.IsError(r), "ok");
                Equal(10, h.Client.Attached.Pid, "revit");
                Equal(20, h.Navisworks.Attached.Pid, "nw");
                True(Structured(r).ContainsKey("navisworks"), "reported");
            });

            Add("multi: attach_session without pid with only Navisworks running attaches it", () =>
            {
                var h = new Harness();
                h.AddNavisworks(20);
                True(!Harness.IsError(h.Call("attach_session")[0]), "ok");
                Equal(20, h.Navisworks.Attached.Pid, "nw");
                True(h.Client.Attached == null, "no revit");
            });

            Add("multi: several Navisworks sessions do not stop the single Revit session attaching", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddNavisworks(20);
                h.AddNavisworks(30);
                var r = h.Call("attach_session")[0];
                True(!Harness.IsError(r), "ok");
                Equal(10, h.Client.Attached.Pid, "revit");
                True(h.Navisworks.Attached == null, "nw not guessed");
                True(((string)Structured(r)["navisworksNotAttached"]).Contains("Several Navisworks"), "why");
            });

            Add("multi: a Navisworks session never counts for Revit auto-attach and its tools are not listed directly", () =>
            {
                var h = new Harness();
                h.AddNavisworks(20);
                h.AddRevit(10);
                var names = Harness.ToolNames(h.Send("tools/list")[0]);
                True(names.Contains("get_project_info"), "revit auto-attached");
                True(!names.Contains("get_document_info"), "nw not listed directly");
                Equal(10, h.Client.Attached.Pid, "revit");
            });

            Add("multi: list_navisworks_tools auto-attaches the single Navisworks session only", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddNavisworks(20);
                var tools = ((List<object>)Structured(h.Call("list_navisworks_tools")[0])["tools"]).Select(Obj).ToList();
                Equal("get_document_info", tools[0]["name"], "tool");
                Equal(20, h.Navisworks.Attached.Pid, "nw");
                True(h.Client.Attached == null, "revit untouched");
            });

            Add("multi: list_navisworks_tools shows the plugin's note about absent tools", () =>
            {
                var h = new Harness();
                h.AddNavisworks(20).ToolsNote = "clash tools need Manage";
                Equal("clash tools need Manage", Structured(h.Call("list_navisworks_tools")[0])["note"], "note");
            });

            Add("multi: Navisworks errors name Navisworks; closed and stopped sessions are told apart", () =>
            {
                var h = new Harness();
                var none = h.Call("list_navisworks_tools")[0];
                True(Harness.IsError(none) && Harness.Text(none).Contains("No Navisworks session found"), "none");

                h.AddNavisworks(20);
                h.Call("list_navisworks_tools");
                h.RemoveRevit(20); // discovery entry and pipe gone
                h.Factory.LastLink.Drop = DropMode.BeforeSend;
                h.RunningNavisworksPids.Add(20);
                var stopped = h.Call("call_navisworks_tool", Args("name", "get_document_info"))[0];
                True(Harness.Text(stopped).Contains("MCP is stopped in this Navisworks session"), "stopped: " + Harness.Text(stopped));
                h.RunningNavisworksPids.Clear();
                var closed = h.Call("call_navisworks_tool", Args("name", "get_document_info"))[0];
                True(Harness.Text(closed).Contains("The Navisworks session (pid 20)"), "closed: " + Harness.Text(closed));
            });

            Add("multi: an unknown pid lists sessions of both applications", () =>
            {
                var h = new Harness();
                h.AddRevit(10);
                h.AddNavisworks(20);
                var r = h.Call("attach_session", Args("pid", 99L))[0];
                True(Harness.IsError(r), "error");
                True(Harness.Text(r).Contains("Revit 2022") && Harness.Text(r).Contains("Navisworks 2025"), Harness.Text(r));
            });
        }
    }
}
