using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal sealed class ListLog : ILog
    {
        public readonly List<string> Lines = new List<string>();
        public void Info(string message) { Lines.Add("INFO " + message); }
        public void Error(string message) { Lines.Add("ERROR " + message); }
    }

    internal sealed class NoAudit : IAuditSink { public string Write(AuditEntry entry) { return null; } }

    internal sealed class FakeCatalog : ISessionCatalog
    {
        public readonly List<SessionInfo> Sessions = new List<SessionInfo>();
        public IList<SessionInfo> ReadLive() { return Sessions.ToList(); }
    }

    /// <summary>A pretend Revit: real Shared.RpcSession (hello/token/tools protocol) over a scripted backend.</summary>
    internal sealed class FakeRevit : IToolBackend, IToolListNote
    {
        public int Pid;
        public string Token = Auth.NewToken();
        public bool Exists = true;
        public bool BusyForConnect;
        public int Executed;      // how many tool calls actually ran
        public int Connects;
        public string ToolsNote;
        public string ToolListNote { get { return ToolsNote; } }
        public List<string> ToolNames = new List<string> { "get_project_info" };
        public string RawReplyOverride;
        public Dictionary<string, object> LastArguments;
        public readonly Dictionary<string, object> Properties = new Dictionary<string, object>(); // tool -> schema properties
        public readonly Dictionary<string, long> TimeoutSeconds = new Dictionary<string, long>();

        public IList<object> ListTools()
        {
            var list = ToolNames.Select(n => new Dictionary<string, object>
            {
                { "name", n },
                { "description", "desc of " + n },
                { "inputSchema", new Dictionary<string, object> { { "type", "object" } } },
                { "readOnly", true }
            }).ToList();
            foreach (var d in list)
            {
                object properties;
                if (Properties.TryGetValue((string)d["name"], out properties))
                {
                    d["inputSchema"] = new Dictionary<string, object> { { "type", "object" }, { "properties", properties } };
                }
                long seconds;
                if (TimeoutSeconds.TryGetValue((string)d["name"], out seconds)) { d["timeoutSeconds"] = seconds; }
            }
            return list.Cast<object>().ToList();
        }

        /// <summary>When set, answers every tool call instead of the canned replies.</summary>
        public Func<string, Dictionary<string, object>, object> Handler;

        public object CallTool(string name, Dictionary<string, object> arguments)
        {
            Executed++;
            LastArguments = arguments;
            if (Handler != null) { return Handler(name, arguments); }
            switch (name)
            {
                case "busy": throw new RpcException(ErrorCodes.Busy, "Revit is busy (a modal dialog is open)");
                case "nodoc": throw new RpcException(ErrorCodes.NoDocument, "No document is open in Revit.");
                case "slow": throw new RpcException(ErrorCodes.Timeout, "Tool 'slow' started but did not finish within 30 s.");
                case "gated":
                    // Gate off: a preview (dry_run absent or true) is allowed, applying (dry_run=false) is refused.
                    if (arguments.ContainsKey("dry_run") && arguments["dry_run"] is bool && !(bool)arguments["dry_run"])
                    {
                        throw new RpcException(ErrorCodes.Disabled, "'gated' is a write tool and it is disabled. Nothing was changed. To enable it, set allowWrites to true in C:\\settings.json.");
                    }
                    return new Dictionary<string, object> { { "dryRun", true }, { "count", 2L }, { "applyEnabled", false } };
                case "boom": throw new RpcException(ErrorCodes.ToolFailed, "Tool 'boom' failed: InvalidOperationException");
            }
            return new Dictionary<string, object>
            {
                { "title", "Project " + Pid },
                { "levelCount", 3L },
                { "path", "C:\\models\\p" + Pid + ".rvt" }
            };
        }

        public Dictionary<string, object> ServerInfo()
        {
            return new Dictionary<string, object> { { "server", "fake-revit" }, { "pid", Pid } };
        }

        public SessionInfo ToSession(string doc)
        {
            return new SessionInfo
            {
                Pid = Pid, RevitYear = "2022", ActiveDocTitle = doc, PipeName = "BIMRadarMcp-" + Pid,
                Token = Token, StartedUtc = "2026-12-09T00:00:00Z", Route = "addin"
            };
        }
    }

    internal enum DropMode { None, BeforeSend, AfterSend }

    internal sealed class FakeLink : ITimedLink
    {
        private readonly FakeRevit _revit;
        private readonly RpcSession _session;
        public DropMode Drop = DropMode.None;
        public bool Disposed;
        public readonly List<int> Waits = new List<int>();

        public string Send(string requestLine, int responseTimeoutMs)
        {
            Waits.Add(responseTimeoutMs);
            return Send(requestLine);
        }

        public FakeLink(FakeRevit revit)
        {
            _revit = revit;
            _session = new RpcSession(revit, revit.Token);
        }

        public string Send(string requestLine)
        {
            if (Disposed) { throw new LinkBrokenBeforeSendException("disposed"); }
            if (Drop == DropMode.BeforeSend) { throw new LinkBrokenBeforeSendException("pipe is broken"); }
            if (Drop == DropMode.AfterSend)
            {
                // The request reached Revit and ran, but the connection died before the answer came back.
                bool c;
                _session.HandleLine(requestLine, out c);
                throw new LinkClosedException("Revit closed the connection.");
            }
            if (_revit.RawReplyOverride != null) { return _revit.RawReplyOverride; }
            bool close;
            return _session.HandleLine(requestLine, out close);
        }

        public void Dispose() { Disposed = true; }
    }

    internal sealed class FakeFactory : ILinkFactory
    {
        public readonly Dictionary<int, FakeRevit> Revits = new Dictionary<int, FakeRevit>();
        public readonly List<FakeLink> Links = new List<FakeLink>();

        public IRevitLink Connect(SessionInfo session)
        {
            FakeRevit r;
            if (!Revits.TryGetValue(session.Pid, out r) || !r.Exists) { throw new LinkUnavailableException("pipe missing"); }
            if (r.BusyForConnect) { throw new LinkBusyException("busy"); }
            r.Connects++;
            var link = new FakeLink(r);
            Links.Add(link);
            return link;
        }

        public FakeLink LastLink { get { return Links[Links.Count - 1]; } }
    }

    /// <summary>Wires an McpServer to fakes and offers JSON-RPC helpers.</summary>
    internal sealed class Harness
    {
        public readonly FakeCatalog Catalog = new FakeCatalog();
        public readonly FakeFactory Factory = new FakeFactory();
        public readonly ListLog Log = new ListLog();
        public readonly HostClient Client;
        public readonly HostClient Navisworks;
        public readonly McpServer Server;
        public readonly RecipeEnvironment Recipes;
        public McpSettings Settings = McpSettings.AllOn(null);
        private long _id;

        /// <summary>Pids the fake process probe reports as a running Revit (default: none, so a missing session means closed).</summary>
        public readonly HashSet<int> RunningRevitPids = new HashSet<int>();

        public readonly HashSet<int> RunningNavisworksPids = new HashSet<int>();

        public Harness()
        {
            Client = new HostClient(Catalog, Factory, Log, pid => RunningRevitPids.Contains(pid));
            Navisworks = new HostClient(Catalog, Factory, Log, pid => RunningNavisworksPids.Contains(pid), AppProfile.Navisworks);
            // Recipes and routines go to a folder of their own, never to the real user profile.
            Recipes = new RecipeEnvironment
            {
                Settings = () => Settings,
                PersonalRoutinesRoot = Path.Combine(Path.GetTempPath(), "bimradar-server-tests-" + Guid.NewGuid().ToString("N"), "routines"),
                Audit = () => new NoAudit()
            };
            Server = new McpServer(Client, Navisworks, "9.9.9", Log, Recipes);
        }

        public FakeRevit AddRevit(int pid, string doc = "Doc", params string[] tools)
        {
            var r = new FakeRevit { Pid = pid };
            if (tools.Length > 0) { r.ToolNames = tools.ToList(); }
            Factory.Revits[pid] = r;
            Catalog.Sessions.Add(r.ToSession(doc));
            return r;
        }

        /// <summary>A pretend Navisworks: same protocol fake, discovery entry marked app=navisworks.</summary>
        public FakeRevit AddNavisworks(int pid, string doc = "Coordination")
        {
            var r = new FakeRevit { Pid = pid, ToolNames = new List<string> { "get_document_info" } };
            Factory.Revits[pid] = r;
            var session = r.ToSession(doc);
            session.App = "navisworks";
            session.AppYear = "2025";
            session.RevitYear = null;
            session.PipeName = "BIMRadarMcp-nw-" + pid;
            Catalog.Sessions.Add(session);
            return r;
        }

        public void RemoveRevit(int pid)
        {
            Factory.Revits.Remove(pid);
            Catalog.Sessions.RemoveAll(s => s.Pid == pid);
        }

        /// <summary>Sends a request; returns all output lines parsed (first = the response).</summary>
        public List<Dictionary<string, object>> Send(string method, Dictionary<string, object> prms = null)
        {
            var msg = new Dictionary<string, object>();
            msg["jsonrpc"] = "2.0";
            msg["id"] = ++_id;
            msg["method"] = method;
            if (prms != null) { msg["params"] = prms; }
            return Parse(Server.Handle(Json.Serialize(msg)));
        }

        public List<Dictionary<string, object>> Call(string tool, Dictionary<string, object> args = null)
        {
            return Send("tools/call", new Dictionary<string, object>
            {
                { "name", tool },
                { "arguments", args ?? new Dictionary<string, object>() }
            });
        }

        public static List<Dictionary<string, object>> Parse(IList<string> lines)
        {
            return lines.Select(l => (Dictionary<string, object>)Json.Parse(l)).ToList();
        }

        public static Dictionary<string, object> Result(Dictionary<string, object> response)
        {
            return (Dictionary<string, object>)response["result"];
        }

        public static string Text(Dictionary<string, object> toolResponse)
        {
            var content = (List<object>)Result(toolResponse)["content"];
            return (string)((Dictionary<string, object>)content[0])["text"];
        }

        public static bool IsError(Dictionary<string, object> toolResponse)
        {
            object e;
            return Result(toolResponse).TryGetValue("isError", out e) && e is bool && (bool)e;
        }

        public static List<string> ToolNames(Dictionary<string, object> listResponse)
        {
            return ((List<object>)Result(listResponse)["tools"]).Select(t => (string)((Dictionary<string, object>)t)["name"]).ToList();
        }
    }
}
