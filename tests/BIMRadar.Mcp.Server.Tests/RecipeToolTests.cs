using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static Dictionary<string, object> RD(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) { d[(string)pairs[i]] = pairs[i + 1]; }
            return d;
        }

        private static List<object> Arr(params object[] items) { return items.ToList(); }

        private static Dictionary<string, object> Body(Dictionary<string, object> response)
        {
            return (Dictionary<string, object>)Harness.Result(response)["structuredContent"];
        }

        /// <summary>A pretend plugin whose tools declare dry_run unless their name starts with "get_".</summary>
        private sealed class SchemaBackend : IToolBackend
        {
            public Func<string, Dictionary<string, object>, object> Handler;
            public string[] Tools;
            public readonly List<string> Calls = new List<string>();

            public IList<object> ListTools()
            {
                return Tools.Select(n => (object)RD("name", n, "description", n, "readOnly", n.StartsWith("get_"),
                    "inputSchema", RD("type", "object", "properties", n.StartsWith("get_") || n == "plain"
                        ? RD("x", RD()) : RD("x", RD(), "dry_run", RD(), "id", RD(), "parameters", RD())))).ToList();
            }

            public object CallTool(string name, Dictionary<string, object> arguments)
            {
                Calls.Add(name + " " + Json.Serialize(arguments));
                return Handler != null ? Handler(name, arguments) : RD("done", name);
            }

            public Dictionary<string, object> ServerInfo() { return RD(); }
        }

        private sealed class BackendLink : IRevitLink
        {
            private readonly RpcSession _session;
            internal BackendLink(IToolBackend backend, string token) { _session = new RpcSession(backend, token); }
            public string Send(string requestLine) { bool close; return _session.HandleLine(requestLine, out close); }
            public void Dispose() { }
        }

        private sealed class BackendFactory : ILinkFactory
        {
            public readonly Dictionary<int, KeyValuePair<IToolBackend, string>> Backends = new Dictionary<int, KeyValuePair<IToolBackend, string>>();
            public IRevitLink Connect(SessionInfo session) { var b = Backends[session.Pid]; return new BackendLink(b.Key, b.Value); }
        }

        private sealed class RecipeRig
        {
            public readonly SchemaBackend Revit = new SchemaBackend { Tools = new[] { "get_thing", "change", "plain", "run_routine" } };
            public readonly SchemaBackend Navisworks = new SchemaBackend { Tools = new[] { "clash_between", "get_document_info" } };
            public readonly McpServer Server;
            public McpSettings Settings = McpSettings.AllOn(null);
            public readonly string Root = Path.Combine(Path.GetTempPath(), "bimradar-recipe-tests-" + Guid.NewGuid().ToString("N"));
            private long _id;

            public RecipeRig(bool revit = true, bool navisworks = true)
            {
                var catalog = new FakeCatalog();
                var factory = new BackendFactory();
                Action<int, IToolBackend, string> add = (pid, backend, app) =>
                {
                    string token = Auth.NewToken();
                    factory.Backends[pid] = new KeyValuePair<IToolBackend, string>(backend, token);
                    catalog.Sessions.Add(new SessionInfo
                    {
                        Pid = pid, App = app, AppYear = "2025", RevitYear = app == "revit" ? "2025" : null, PipeName = "p" + pid,
                        Token = token, StartedUtc = "2026-12-09T00:00:00Z", Route = "addin", ActiveDocTitle = "d"
                    });
                };
                if (revit) { add(1, Revit, "revit"); }
                if (navisworks) { add(2, Navisworks, "navisworks"); }
                var log = new ListLog();
                Server = new McpServer(new HostClient(catalog, factory, log, p => false),
                    new HostClient(catalog, factory, log, p => false, AppProfile.Navisworks), "1", log, new RecipeEnvironment
                    {
                        Settings = () => Settings, PersonalRoutinesRoot = Path.Combine(Root, "routines"), Audit = () => new NoAudit()
                    });
            }

            public Dictionary<string, object> Call(string tool, Dictionary<string, object> args)
            {
                var msg = RD("jsonrpc", "2.0", "id", ++_id, "method", "tools/call", "params", RD("name", tool, "arguments", args));
                return Harness.Parse(Server.Handle(Json.Serialize(msg)))[0];
            }
        }

        private static Dictionary<string, object> RStep(string tool, string app, params object[] arguments)
        {
            return RD("tool", tool, "app", app, "arguments", RD(arguments));
        }

        private static List<Dictionary<string, object>> StepRows(Dictionary<string, object> response)
        {
            return ((List<object>)Body(response)["steps"]).Cast<Dictionary<string, object>>().ToList();
        }

        /// <summary>A Revit with run_workflow (600 s) and run_routine behind the fake pipe, and a saved two-step workflow.</summary>
        private static Harness WorkflowRig(out FakeRevit revit, bool newAddin = true)
        {
            var h = new Harness();
            revit = newAddin ? h.AddRevit(1, "Doc", "run_routine", "run_workflow") : h.AddRevit(1, "Doc", "run_routine");
            if (newAddin) { revit.TimeoutSeconds["run_workflow"] = 600; }
            revit.Handler = (n, a) => RD("ok", true, "singleUndo", true);
            ToolCall(h, "save_recipe", RD("name", "Flow", "steps", Arr(RD("routine", "a"), RD("routine", "b"))));
            return h;
        }

        private static Dictionary<string, object> ToolCall(Harness h, string tool, Dictionary<string, object> args)
        {
            var msg = RD("jsonrpc", "2.0", "id", Guid.NewGuid().ToString("N"), "method", "tools/call", "params", RD("name", tool, "arguments", args));
            return Harness.Parse(h.Server.Handle(Json.Serialize(msg)))[0];
        }

        private static void RegisterRecipeTools()
        {
            Add("run_recipe: a workflow goes to run_workflow in one call, with the long wait; a preview by default", () =>
            {
                FakeRevit revit;
                Harness h = WorkflowRig(out revit);
                var run = ToolCall(h, "run_recipe", RD("id", "flow", "parameters", RD("level", "L1"), "dry_run", false, "acknowledge_risks", true));
                True(!Harness.IsError(run), Harness.Text(run));
                Equal(1, revit.Executed, "one call");
                Equal("{\"id\":\"flow\",\"store\":\"personal\",\"dry_run\":false,\"parameters\":{\"level\":\"L1\"},\"acknowledge_risks\":true}",
                    Json.Serialize(revit.LastArguments), "arguments");
                Equal(615000, h.Factory.LastLink.Waits.Last(), "waits past the add-in's 600 s");

                ToolCall(h, "run_recipe", RD("id", "flow"));
                Equal(true, revit.LastArguments["dry_run"], "preview by default");
                True(!revit.LastArguments.ContainsKey("acknowledge_risks"), "not acknowledged by itself");

                revit.Handler = (n, a) => RD("ok", false, "error", "Step 2 (b) failed: boom (line 3)", "failedStep", 2L);
                var failed = ToolCall(h, "run_recipe", RD("id", "flow", "dry_run", false));
                True(Harness.IsError(failed) && Harness.Text(failed).Contains("Step 2"), Harness.Text(failed));
                Equal(3, revit.Executed, "a failure is not retried step by step");
            });

            Add("run_recipe: a refusal from Revit is passed on and nothing falls back", () =>
            {
                FakeRevit revit;
                Harness h = WorkflowRig(out revit);
                revit.Handler = (n, a) => { throw new RpcException(ErrorCodes.Disabled, "run code is off"); };
                var run = ToolCall(h, "run_recipe", RD("id", "flow", "dry_run", false));
                True(Harness.IsError(run) && Harness.Text(run).Contains("run code is off"), Harness.Text(run));
                Equal(1, revit.Executed, "no run_routine calls");
            });

            Add("run_recipe: no final answer is reported as unknown, never as failed, never retried", () =>
            {
                Action<string, Action<Harness, FakeRevit>> check = (what, arrange) =>
                {
                    foreach (string tool in new[] { "run_recipe", "run_workflow" })
                    {
                        FakeRevit revit;
                        Harness h = WorkflowRig(out revit);
                        ToolCall(h, "run_recipe", RD("id", "flow"));   // connect
                        arrange(h, revit);
                        int before = revit.Executed;
                        var run = ToolCall(h, tool, RD("id", "flow", "dry_run", false));
                        True(!Harness.IsError(run), what + " " + tool + ": " + Harness.Text(run));
                        Equal("unknown", Body(run)["outcome"], what + " " + tool);
                        True(((string)Body(run)["note"]).Contains("Do NOT run it again"), "told not to repeat");
                        True(revit.Executed - before <= 1, what + ": at most once");
                    }
                };
                check("timeout in Revit", (h, r) => r.Handler = (n, a) => { throw new RpcException(ErrorCodes.Timeout, "did not finish within 600 s."); });
                check("connection lost", (h, r) => h.Factory.LastLink.Drop = DropMode.AfterSend);
                check("unreadable answer", (h, r) => r.RawReplyOverride = "garbage");

                FakeRevit other;
                Harness named = WorkflowRig(out other);
                other.Handler = (n, a) => { throw new RpcException(ErrorCodes.Timeout, "slow"); };
                True(((string)Body(ToolCall(named, "run_recipe", RD("id", "flow", "dry_run", false)))["note"]).Contains("BIMRadar: Flow"), "names the undo entry");
            });

            Add("run_recipe: an unreachable Revit runs nothing and does not fall back", () =>
            {
                FakeRevit revit;
                Harness h = WorkflowRig(out revit);
                revit.BusyForConnect = true;
                h.Client.Close();
                var run = ToolCall(h, "run_recipe", RD("id", "flow", "dry_run", false));
                True(Harness.IsError(run) && Harness.Text(run).Contains("Nothing was run"), Harness.Text(run));
                Equal(0, revit.Executed, "nothing");
            });

            Add("run_recipe: an add-in without run_workflow runs step by step as before and says so", () =>
            {
                FakeRevit revit;
                Harness h = WorkflowRig(out revit, false);
                var run = ToolCall(h, "run_recipe", RD("id", "flow", "dry_run", false));
                True(!Harness.IsError(run), Harness.Text(run));
                Equal(2, revit.Executed, "one run_routine per step");
                Equal(false, Body(run)["singleUndo"], "flag");
                string note = (string)Body(run)["note"];
                True(note.Contains("older than this server") && note.Contains("separate Ctrl+Z"), note);
            });

            Add("run_recipe: a mixed recipe stays step by step and says each Revit step is its own undo", () =>
            {
                var rig = new RecipeRig();
                rig.Revit.Tools = new[] { "change", "run_routine", "run_workflow" };
                rig.Call("save_recipe", RD("name", "m", "steps", Arr(RD("routine", "a"), RStep("change", "revit"))));
                var run = rig.Call("run_recipe", RD("id", "m", "dry_run", false));
                True(!Harness.IsError(run) && ((string)Body(run)["note"]).Contains("separate Ctrl+Z"), Harness.Text(run));
                True(rig.Revit.Calls.All(c => !c.StartsWith("run_workflow")), "not used");
                True(((string)Body(rig.Call("run_recipe", RD("id", "m")))["note"]).Contains("own undo step"), "preview says it too");
                True(Harness.IsError(rig.Call("run_recipe", RD("id", "m", "acknowledge_risks", true))), "workflows only");
            });

            Add("recipes: save checks tools and warns for a session that is not attached", () =>
            {
                var rig = new RecipeRig(true, false);
                var saved = rig.Call("save_recipe", RD("name", "A b", "steps",
                    Arr(RStep("change", "revit", "y", 1L), RStep("clash_between", "navisworks"))));
                True(!Harness.IsError(saved), Harness.Text(saved));
                Equal("a-b", Body(saved)["id"], "slug");
                string warnings = Json.Serialize(Body(saved)["warnings"]);
                True(warnings.Contains("Navisworks") && warnings.Contains("does not list an argument 'y'"), warnings);
                True(File.Exists(Path.Combine(rig.Root, "recipes", "a-b", "recipe.json")), "beside the routines");

                var missing = rig.Call("save_recipe", RD("name", "c", "steps", Arr(RStep("nope", "revit"))));
                True(Harness.IsError(missing) && Harness.Text(missing).Contains("no tool 'nope'"), Harness.Text(missing));
                True(Harness.IsError(rig.Call("save_recipe", RD("name", "c", "steps", Arr(RStep("run_code", "revit"))))), "run_code refused");
                True(Harness.IsError(rig.Call("save_recipe", RD("name", "A b", "steps", Arr(RStep("change", "revit"))))), "exists");
                True(!Harness.IsError(rig.Call("save_recipe", RD("name", "A b", "overwrite", true, "steps", Arr(RStep("change", "revit"))))), "overwrite");
            });

            Add("recipes: list, get, delete (needs the delete switch)", () =>
            {
                var rig = new RecipeRig();
                rig.Call("save_recipe", RD("name", "one", "steps", Arr(RStep("change", "revit"))));
                Equal(1L, Body(rig.Call("list_recipes", RD()))["count"], "listed");
                Equal("one", Body(rig.Call("get_recipe", RD("id", "one")))["name"], "get");
                True(Harness.IsError(rig.Call("get_recipe", RD("id", "..\\x"))), "traversal id");
                rig.Settings = McpSettings.Closed(null, null);
                True(Harness.IsError(rig.Call("delete_recipe", RD("id", "one"))), "switch off");
                rig.Settings = McpSettings.AllOn(null);
                True(!Harness.IsError(rig.Call("delete_recipe", RD("id", "one"))), "deleted");
                Equal(0L, Body(rig.Call("list_recipes", RD()))["count"], "gone");
                Equal(1, Directory.GetDirectories(Path.Combine(rig.Root, "recipes", ".trash")).Length, "in trash");
            });

            Add("recipes: run previews by default, passes results on and applies with dry_run=false", () =>
            {
                var rig = new RecipeRig();
                rig.Navisworks.Handler = (n, a) => a.ContainsKey("dry_run") && (bool)a["dry_run"]
                    ? RD("dryRun", true) : RD("applied", true, "testId", "t9", "resultIds", Arr("r1", "r2"));
                rig.Call("save_recipe", RD("name", "r", "parameters", Arr(RD("name", "level", "type", "string", "required", true)), "steps", Arr(
                    RStep("clash_between", "navisworks", "x", "Ducts {{level}}"),
                    RStep("change", "revit", "x", "{{steps.1.result.resultIds}}"),
                    RStep("get_thing", "revit", "x", "{{level}}"),
                    RStep("plain", "revit"))));

                var preview = rig.Call("run_recipe", RD("id", "r", "parameters", RD("level", "L1")));
                True(!Harness.IsError(preview), Harness.Text(preview));
                Equal("ok,skipped,ok,skipped", string.Join(",", StepRows(preview).Select(r => (string)r["status"])), "statuses");
                Equal("clash_between {\"x\":\"Ducts L1\",\"dry_run\":true}", rig.Navisworks.Calls.Single(), "preview call");
                Equal("get_thing {\"x\":\"L1\"}", rig.Revit.Calls.Single(), "only the read ran");

                rig.Revit.Calls.Clear();
                var run = rig.Call("run_recipe", RD("id", "r", "parameters", RD("level", "L1"), "dry_run", false));
                Equal("ok,ok,ok,ok", string.Join(",", StepRows(run).Select(r => (string)r["status"])), "statuses");
                Equal("change {\"x\":[\"r1\",\"r2\"],\"dry_run\":false}", rig.Revit.Calls[0], "typed value passed on");
                True(StepRows(run)[0].ContainsKey("elapsedMs"), "timing");
            });

            Add("recipes: run stops at the first failure and does nothing when a tool is missing", () =>
            {
                var rig = new RecipeRig();
                rig.Call("save_recipe", RD("name", "r", "steps", Arr(RStep("change", "revit", "x", 1L), RStep("plain", "revit"), RStep("change", "revit"))));
                rig.Revit.Handler = (n, a) => { if (n == "plain") { throw new RpcException(ErrorCodes.ToolFailed, "bang"); } return RD(); };
                var run = rig.Call("run_recipe", RD("id", "r", "dry_run", false));
                True(Harness.IsError(run), "error result");
                Equal("ok,failed,not_run", string.Join(",", StepRows(run).Select(r => (string)r["status"])), "statuses");
                True(((string)StepRows(run)[1]["error"]).Contains("bang"), "reason");
                Equal(2, rig.Revit.Calls.Count, "third never called");

                rig.Call("save_recipe", RD("name", "s", "steps", Arr(RStep("change", "revit"), RStep("clash_between", "navisworks"))));
                rig.Navisworks.Tools = new[] { "get_document_info" };
                var other = new RecipeRig(true, false);
                Directory.CreateDirectory(Path.Combine(other.Root, "recipes", "s"));
                File.Copy(Path.Combine(rig.Root, "recipes", "s", "recipe.json"), Path.Combine(other.Root, "recipes", "s", "recipe.json"));
                var none = other.Call("run_recipe", RD("id", "s", "dry_run", false));
                True(Harness.IsError(none) && Harness.Text(none).Contains("Nothing was run"), Harness.Text(none));
                Equal(0, other.Revit.Calls.Count, "first step did not run");
            });

            Add("recipes: routine steps go through run_routine and ok=false fails the step", () =>
            {
                var rig = new RecipeRig();
                rig.Revit.Handler = (n, a) => RD("ok", false, "error", "script failed");
                rig.Call("save_recipe", RD("name", "w", "parameters", Arr(RD("name", "gap", "type", "length_mm", "default", 10L)),
                    "steps", Arr(RD("routine", "renumber", "arguments", RD("gap", "{{gap}}")))));
                var run = rig.Call("run_recipe", RD("id", "w", "dry_run", false));
                Equal("run_routine {\"id\":\"renumber\",\"dry_run\":false,\"parameters\":{\"gap\":10}}", rig.Revit.Calls.Single(), "millimetres kept");
                True(Harness.IsError(run) && ((string)StepRows(run)[0]["error"]) == "script failed", Harness.Text(run));
            });

            Add("recipes: switched-off steps are not run, and an applied routine result reads like a preview one", () =>
            {
                var rig = new RecipeRig();
                rig.Revit.Handler = (n, a) => n == "run_routine" ? RD("ok", true, "result", RD("value", RD("count", 3L))) : RD("done", n);
                var saved = rig.Call("save_recipe", RD("name", "w", "group", "G", "steps", Arr(
                    RD("routine", "count", "arguments", RD()),
                    RD("routine", "off", "arguments", RD(), "enabled", false),
                    RD("routine", "use", "arguments", RD("n", "{{steps.1.result.value.count}}")))));
                True(!Harness.IsError(saved) && (string)Body(saved)["group"] == "G", Harness.Text(saved));
                var run = rig.Call("run_recipe", RD("id", "w", "dry_run", false));
                True(!Harness.IsError(run), Harness.Text(run));
                Equal("skipped", StepRows(run)[1]["status"], "off");
                Equal(2, rig.Revit.Calls.Count, "two calls");
                True(rig.Revit.Calls[1].Contains("\"n\":3"), rig.Revit.Calls[1]);

                rig.Call("save_recipe", RD("name", "x", "steps", Arr(
                    RD("routine", "count", "enabled", false),
                    RD("routine", "use", "arguments", RD("n", "{{steps.1.result.value}}")))));
                var refused = rig.Call("run_recipe", RD("id", "x", "dry_run", false));
                True(Harness.IsError(refused) && Harness.Text(refused).Contains("switched off"), Harness.Text(refused));
                Equal(2, rig.Revit.Calls.Count, "nothing ran");
            });

            Add("recipes: clash_between then clash_to_revit as a server step", () =>
            {
                var rig = new RecipeRig();
                rig.Navisworks.Handler = (n, a) => RD("resultIds", Arr());
                var step = RStep("clash_to_revit", "server", "test", "t", "result_ids", "{{steps.1.result.resultIds}}", "action", "color");
                step["skip_if_empty"] = true;
                var saved = rig.Call("save_recipe", RD("name", "c", "steps", Arr(RStep("clash_between", "navisworks"), step)));
                True(!Harness.IsError(saved), Harness.Text(saved));
                var run = rig.Call("run_recipe", RD("id", "c", "dry_run", false));
                Equal("ok,skipped", string.Join(",", StepRows(run).Select(r => (string)r["status"])), "no clashes, nothing to colour");
            });
        }
    }
}
