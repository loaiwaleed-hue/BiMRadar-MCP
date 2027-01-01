using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Tests
{
    /// <summary>Tiny test runner: exit code 0 = all passed.</summary>
    internal static partial class Program
    {
        private static readonly List<KeyValuePair<string, Action>> Tests = new List<KeyValuePair<string, Action>>();

        private static void Add(string name, Action body) { Tests.Add(new KeyValuePair<string, Action>(name, body)); }

        private static void True(bool cond, string what) { if (!cond) { throw new Exception("Assertion failed: " + what); } }

        private static void Equal(object expected, object actual, string what)
        {
            if (!Equals(expected, actual))
            {
                throw new Exception("Assertion failed: " + what + " (expected <" + expected + ">, got <" + actual + ">)");
            }
        }

        private static T Throws<T>(Action a) where T : Exception
        {
            try { a(); }
            catch (T ex) { return ex; }
            throw new Exception("Expected " + typeof(T).Name + " but nothing was thrown.");
        }

        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "bimradar-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        private static int Main()
        {
            RegisterJson();
            RegisterEnvelope();
            RegisterDiscovery();
            RegisterAuth();
            RegisterSession();
            RegisterBoundedReader();
            RegisterSerialQueue();
            RegisterSafety();
            RegisterQueryLogic();
            RegisterModifyLogic();
            RegisterCreateLogic();
            RegisterCodeEngine();
            RegisterRoutines();
            RegisterRoutineUi();
            RegisterPins();
            RegisterNavisworks();
            RegisterSettingsAndXlsx();
            RegisterNavisworksRead();
            RegisterNavisworksClash();
            RegisterNavisworksSets();
            RegisterNavisworksFiles();
            RegisterRecipes();
            RegisterWorkflows();
            RegisterMcpWorkflow();
            RegisterNavisworksLiveFixes();
            RegisterNavisworksPanel();
            RegisterNavisworksRules();
            RegisterNavisworksShowInRevit();
            RegisterClashFeed();
            RegisterMatrix();
            RegisterAssignNames();
            RegisterClashReport();
            RegisterReportWeeks();
            RegisterReportModel();
            RegisterReportTheme();
            RegisterNavisworksRunAll();
            RegisterNavisworksMatrix();
            RegisterNwcUpdate();
            RegisterLiveUse();
            RegisterNavisworksViewpoints();
            RegisterRevitReplies();
            RegisterNavisworksOverview();
            RegisterModelCompare();

            int failed = 0;
            foreach (var t in Tests)
            {
                try
                {
                    t.Value();
                    Console.WriteLine("PASS  " + t.Key);
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine("FAIL  " + t.Key + "\n      " + ex.Message);
                }
            }
            Console.WriteLine();
            Console.WriteLine((Tests.Count - failed) + " passed, " + failed + " failed, " + Tests.Count + " total");
            return failed == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ JSON

        private static void RegisterJson()
        {
            Add("json: round trip of nested structure", () =>
            {
                string text = "{\"a\":1,\"b\":[true,false,null,\"x\"],\"c\":{\"d\":-2.5,\"e\":\"\"}}";
                string again = Json.Serialize(Json.Parse(text));
                Equal(text, again, "serialize(parse(text))");
            });

            Add("json: numbers become long or double", () =>
            {
                var d = (Dictionary<string, object>)Json.Parse("{\"i\":42,\"n\":-7,\"f\":1.5,\"e\":1e3,\"big\":12345678901}");
                True(d["i"] is long && (long)d["i"] == 42, "int is long");
                True(d["n"] is long && (long)d["n"] == -7, "negative is long");
                True(d["f"] is double && (double)d["f"] == 1.5, "fraction is double");
                True(d["e"] is double && (double)d["e"] == 1000.0, "exponent is double");
                True(d["big"] is long && (long)d["big"] == 12345678901L, "big int is long");
            });

            Add("json: string escapes and unicode survive", () =>
            {
                string original = "line1\nline2\t\"quoted\" back\\slash \u00e9 \u0627\u0644\u0639\u0631\u0628\u064a\u0629 \ud83d\ude00 \u0001";
                string json = Json.Serialize(original);
                True(!json.Contains("\n"), "serialized string has no raw newline");
                Equal(original, Json.Parse(json), "string round trip");
            });

            Add("json: \\u escapes parse", () =>
            {
                Equal("A\u00e9", Json.Parse("\"\\u0041\\u00e9\""), "unicode escape");
            });

            Add("json: output is single line even for nested values", () =>
            {
                var d = new Dictionary<string, object>();
                d["list"] = new List<object> { "a\nb", 1, 2.5 };
                True(!Json.Serialize(d).Contains("\n"), "single line");
            });

            Add("json: dictionaries, arrays, enums, null and numeric types serialize", () =>
            {
                var d = new Dictionary<string, object>();
                d["n"] = null;
                d["int"] = 3;
                d["dbl"] = 0.25;
                d["arr"] = new object[] { 1L, "x" };
                d["mode"] = DayOfWeek.Monday;
                Equal("{\"n\":null,\"int\":3,\"dbl\":0.25,\"arr\":[1,\"x\"],\"mode\":\"Monday\"}", Json.Serialize(d), "mixed serialize");
            });

            Add("json: NaN and infinity become null", () =>
            {
                Equal("null", Json.Serialize(double.NaN), "NaN");
                Equal("null", Json.Serialize(double.PositiveInfinity), "Infinity");
            });

            Add("json: invalid input is rejected", () =>
            {
                string[] bad = { "", "{", "{\"a\":}", "[1,]", "{\"a\" 1}", "tru", "\"abc", "1 2", "{\"a\":1}}", "\"\\x\"", "nul" };
                foreach (string b in bad)
                {
                    Throws<JsonParseException>(() => Json.Parse(b));
                }
            });

            Add("json: nesting depth is limited", () =>
            {
                string deep = new string('[', 200) + new string(']', 200);
                Throws<JsonParseException>(() => Json.Parse(deep));
            });

            Add("json: whitespace is tolerated", () =>
            {
                var d = (Dictionary<string, object>)Json.Parse("  {\n \"a\" : [ 1 , 2 ] }\r\n");
                Equal(2, ((List<object>)d["a"]).Count, "array length");
            });
        }

        // ------------------------------------------------------------------ Envelope

        private static void RegisterEnvelope()
        {
            Add("envelope: valid request with params", () =>
            {
                Request r = Request.Parse("{\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"x\"}}");
                Equal(7L, r.Id, "id");
                Equal("tools/call", r.Method, "method");
                Equal("x", r.Params["name"], "param");
            });

            Add("envelope: string id and missing params", () =>
            {
                Request r = Request.Parse("{\"id\":\"abc\",\"method\":\"ping\"}");
                Equal("abc", r.Id, "id");
                Equal(0, r.Params.Count, "empty params");
            });

            Add("envelope: invalid JSON gives ParseError", () =>
            {
                var ex = Throws<RpcException>(() => Request.Parse("{nope"));
                Equal(ErrorCodes.ParseError, ex.Code, "code");
            });

            Add("envelope: non-object gives InvalidRequest", () =>
            {
                Equal(ErrorCodes.InvalidRequest, Throws<RpcException>(() => Request.Parse("[1,2]")).Code, "array");
                Equal(ErrorCodes.InvalidRequest, Throws<RpcException>(() => Request.Parse("5")).Code, "number");
            });

            Add("envelope: missing method keeps the id for the error reply", () =>
            {
                var ex = Throws<RpcException>(() => Request.Parse("{\"id\":3}"));
                Equal(ErrorCodes.InvalidRequest, ex.Code, "code");
                Equal(3L, ex.Id, "id echoed");
            });

            Add("envelope: missing id and bad id type are rejected", () =>
            {
                Equal(ErrorCodes.InvalidRequest, Throws<RpcException>(() => Request.Parse("{\"method\":\"ping\"}")).Code, "missing id");
                Equal(ErrorCodes.InvalidRequest, Throws<RpcException>(() => Request.Parse("{\"id\":{},\"method\":\"ping\"}")).Code, "object id");
            });

            Add("envelope: non-object params rejected", () =>
            {
                var ex = Throws<RpcException>(() => Request.Parse("{\"id\":1,\"method\":\"m\",\"params\":[1]}"));
                Equal(ErrorCodes.InvalidParams, ex.Code, "code");
            });

            Add("envelope: result and error lines", () =>
            {
                Equal("{\"id\":1,\"result\":{\"ok\":true}}",
                    Envelope.Result(1L, new Dictionary<string, object> { { "ok", true } }), "result line");
                Equal("{\"id\":\"a\",\"error\":{\"code\":-32601,\"message\":\"nope\"}}",
                    Envelope.Error("a", ErrorCodes.MethodNotFound, "nope"), "error line");
                Equal("{\"id\":null,\"error\":{\"code\":-32700,\"message\":\"m\"}}",
                    Envelope.Error(null, ErrorCodes.ParseError, "m"), "error with null id");
            });
        }

        // ------------------------------------------------------------------ Discovery

        private static SessionInfo Sample(int pid)
        {
            return new SessionInfo
            {
                Pid = pid,
                RevitYear = "2022",
                ActiveDocTitle = "Project \"A\" \u00e9",
                PipeName = "BIMRadarMcp-" + pid,
                Token = Auth.NewToken(),
                StartedUtc = "2026-12-09T10:00:00.0000000Z",
                Route = "addin"
            };
        }

        private static void RegisterDiscovery()
        {
            Add("discovery: session json round trip", () =>
            {
                SessionInfo a = Sample(1234);
                SessionInfo b = SessionInfo.TryParse(a.ToJson());
                True(b != null, "parsed");
                Equal(a.Pid, b.Pid, "pid");
                Equal(a.RevitYear, b.RevitYear, "revitYear");
                Equal(a.ActiveDocTitle, b.ActiveDocTitle, "activeDocTitle");
                Equal(a.PipeName, b.PipeName, "pipeName");
                Equal(a.Token, b.Token, "token");
                Equal(a.StartedUtc, b.StartedUtc, "startedUtc");
                Equal(a.Route, b.Route, "route");
            });

            Add("discovery: invalid session json returns null", () =>
            {
                True(SessionInfo.TryParse("not json") == null, "garbage");
                True(SessionInfo.TryParse("{\"pid\":1}") == null, "missing pipe/token");
                True(SessionInfo.TryParse("[]") == null, "array");
            });

            Add("discovery: write then read back, atomic rename leaves no temp file", () =>
            {
                string dir = TempDir();
                try
                {
                    SessionInfo a = Sample(Environment.ProcessId);
                    SessionStore.Write(dir, a, null);
                    True(File.Exists(SessionStore.FilePath(dir, a.Pid)), "file exists");
                    True(Directory.GetFiles(dir, "*.tmp").Length == 0, "no temp file");
                    var read = SessionStore.ReadAll(dir, null, true);
                    Equal(1, read.Count, "one live session");
                    Equal(a.Token, read[0].Token, "token");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("discovery: rewriting replaces the file (activeDocTitle update)", () =>
            {
                string dir = TempDir();
                try
                {
                    SessionInfo a = Sample(Environment.ProcessId);
                    SessionStore.Write(dir, a, null);
                    a.ActiveDocTitle = "Other";
                    SessionStore.Write(dir, a, null);
                    Equal("Other", SessionStore.ReadAll(dir, null, true)[0].ActiveDocTitle, "updated title");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("discovery: afterCreate hook runs on the temp file", () =>
            {
                string dir = TempDir();
                try
                {
                    string seen = null;
                    SessionStore.Write(dir, Sample(5), p => seen = p);
                    True(seen != null && seen.EndsWith(".tmp"), "hook got temp path");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("discovery: stale (dead pid) files are ignored and cleaned", () =>
            {
                string dir = TempDir();
                try
                {
                    SessionStore.Write(dir, Sample(111), null);
                    SessionStore.Write(dir, Sample(222), null);
                    Func<int, bool> alive = pid => pid == 222;

                    var peek = SessionStore.ReadAll(dir, alive, false);
                    Equal(1, peek.Count, "only live session returned");
                    Equal(222, peek[0].Pid, "live pid");
                    True(File.Exists(SessionStore.FilePath(dir, 111)), "cleanStale=false keeps the stale file");

                    SessionStore.ReadAll(dir, alive, true);
                    True(!File.Exists(SessionStore.FilePath(dir, 111)), "cleanStale=true deletes the stale file");
                    True(File.Exists(SessionStore.FilePath(dir, 222)), "live file stays");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("discovery: real process liveness (this process alive, absurd pid dead)", () =>
            {
                True(ProcessUtil.IsAlive(Environment.ProcessId), "own pid alive");
                True(!ProcessUtil.IsAlive(int.MaxValue - 1), "unused pid dead");
            });

            Add("discovery: corrupt or mismatched files are skipped, not deleted", () =>
            {
                string dir = TempDir();
                try
                {
                    File.WriteAllText(Path.Combine(dir, "9.json"), "{ half written");
                    SessionInfo wrongName = Sample(77);
                    File.WriteAllText(Path.Combine(dir, "88.json"), wrongName.ToJson());
                    var read = SessionStore.ReadAll(dir, p => false, true);
                    Equal(0, read.Count, "nothing returned");
                    True(File.Exists(Path.Combine(dir, "9.json")), "corrupt file kept");
                    True(File.Exists(Path.Combine(dir, "88.json")), "mismatched file kept");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("discovery: delete removes the file and tolerates a missing one", () =>
            {
                string dir = TempDir();
                try
                {
                    SessionStore.Write(dir, Sample(3), null);
                    SessionStore.Delete(dir, 3);
                    True(!File.Exists(SessionStore.FilePath(dir, 3)), "deleted");
                    SessionStore.Delete(dir, 3);
                    SessionStore.Delete(Path.Combine(dir, "missing"), 3);
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("discovery: reading a missing folder gives an empty list", () =>
            {
                Equal(0, SessionStore.ReadAll(Path.Combine(Path.GetTempPath(), "bimradar-no-such-" + Guid.NewGuid().ToString("N")), null, true).Count, "empty");
            });
        }

        // ------------------------------------------------------------------ Token

        private static void RegisterAuth()
        {
            Add("auth: tokens are 64 hex chars and unique", () =>
            {
                string a = Auth.NewToken(), b = Auth.NewToken();
                Equal(64, a.Length, "length");
                True(a.All(c => Uri.IsHexDigit(c)), "hex");
                True(a != b, "unique");
            });

            Add("auth: token comparison", () =>
            {
                True(Auth.TokensEqual("abc123", "abc123"), "equal");
                True(!Auth.TokensEqual("abc123", "abc124"), "differs in last char");
                True(!Auth.TokensEqual("abc123", "abc12"), "shorter");
                True(!Auth.TokensEqual("abc123", "abc1234"), "longer");
                True(!Auth.TokensEqual("abc123", null), "null provided");
                True(!Auth.TokensEqual("", ""), "empty expected never matches");
                True(!Auth.TokensEqual(null, "x"), "null expected never matches");
            });
        }

        // ------------------------------------------------------------------ RpcSession

        private sealed class FakeBackend : IToolBackend
        {
            public int Calls;
            public string LastName;

            public IList<object> ListTools()
            {
                var t = new Dictionary<string, object>();
                t["name"] = "echo";
                t["description"] = "Echoes";
                t["inputSchema"] = new Dictionary<string, object> { { "type", "object" } };
                return new List<object> { t };
            }

            public object CallTool(string name, Dictionary<string, object> arguments)
            {
                Calls++;
                LastName = name;
                if (name == "busy") { throw new RpcException(ErrorCodes.Busy, "Revit is busy (modal dialog or command running)"); }
                if (name == "nodoc") { throw new RpcException(ErrorCodes.NoDocument, "no document open"); }
                if (name == "boom") { throw new InvalidOperationException("kaboom"); }
                return new Dictionary<string, object> { { "echo", arguments } };
            }

            public Dictionary<string, object> ServerInfo()
            {
                return new Dictionary<string, object> { { "server", "fake" } };
            }
        }

        private static Dictionary<string, object> Obj(string json) { return (Dictionary<string, object>)Json.Parse(json); }

        private static void RegisterSession()
        {
            const string token = "t0k3n";

            Add("session: first message must be hello with the right token", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                var r = Obj(s.HandleLine("{\"id\":1,\"method\":\"tools/list\"}", out close));
                True(close, "connection closed");
                Equal((long)ErrorCodes.Unauthorized, ((Dictionary<string, object>)r["error"])["code"], "unauthorized code");
                True(!s.Authenticated, "not authenticated");
            });

            Add("session: wrong token is rejected and closes", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                var r = Obj(s.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"nope\"}}", out close));
                True(close, "closed");
                True(r.ContainsKey("error"), "error response");
                True(!s.Authenticated, "not authenticated");
            });

            Add("session: missing token is rejected", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                s.HandleLine("{\"id\":1,\"method\":\"hello\"}", out close);
                True(close && !s.Authenticated, "rejected");
            });

            Add("session: garbage before auth closes the connection", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                var r = Obj(s.HandleLine("garbage", out close));
                True(close, "closed");
                Equal((long)ErrorCodes.ParseError, ((Dictionary<string, object>)r["error"])["code"], "parse error code");
            });

            Add("session: correct hello authenticates; tools/list and ping work", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                var hello = Obj(s.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"t0k3n\"}}", out close));
                True(!close && s.Authenticated, "authenticated");
                Equal("fake", ((Dictionary<string, object>)hello["result"])["server"], "server info");

                var list = Obj(s.HandleLine("{\"id\":2,\"method\":\"tools/list\"}", out close));
                var tools = (List<object>)((Dictionary<string, object>)list["result"])["tools"];
                Equal(1, tools.Count, "one tool");
                Equal("echo", ((Dictionary<string, object>)tools[0])["name"], "tool name");

                var ping = Obj(s.HandleLine("{\"id\":3,\"method\":\"ping\"}", out close));
                True(ping.ContainsKey("result"), "ping result");
            });

            Add("session: tools/call passes name and arguments", () =>
            {
                var b = new FakeBackend();
                var s = new RpcSession(b, token);
                bool close;
                s.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"t0k3n\"}}", out close);
                var r = Obj(s.HandleLine("{\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"x\":1}}}", out close));
                Equal(9L, r["id"], "id echoed");
                var echoed = (Dictionary<string, object>)((Dictionary<string, object>)r["result"])["echo"];
                Equal(1L, echoed["x"], "argument");
                Equal("echo", b.LastName, "tool name");
            });

            Add("session: tools/call validation", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                s.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"t0k3n\"}}", out close);
                var noName = Obj(s.HandleLine("{\"id\":2,\"method\":\"tools/call\",\"params\":{}}", out close));
                Equal((long)ErrorCodes.InvalidParams, ((Dictionary<string, object>)noName["error"])["code"], "missing name");
                var badArgs = Obj(s.HandleLine("{\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":[1]}}", out close));
                Equal((long)ErrorCodes.InvalidParams, ((Dictionary<string, object>)badArgs["error"])["code"], "arguments not object");
                True(!close, "authenticated connection stays open on bad requests");
            });

            Add("session: backend errors map to error responses", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                s.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"t0k3n\"}}", out close);

                var busy = Obj(s.HandleLine("{\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"busy\"}}", out close));
                var be = (Dictionary<string, object>)busy["error"];
                Equal((long)ErrorCodes.Busy, be["code"], "busy code");
                True(((string)be["message"]).Contains("Revit is busy"), "busy message");

                var nodoc = Obj(s.HandleLine("{\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"nodoc\"}}", out close));
                Equal((long)ErrorCodes.NoDocument, ((Dictionary<string, object>)nodoc["error"])["code"], "no document code");

                var boom = Obj(s.HandleLine("{\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"boom\"}}", out close));
                Equal((long)ErrorCodes.InternalError, ((Dictionary<string, object>)boom["error"])["code"], "unexpected exception");
                True(!close, "connection stays open");
            });

            Add("session: unknown method and re-hello", () =>
            {
                var s = new RpcSession(new FakeBackend(), token);
                bool close;
                s.HandleLine("{\"id\":1,\"method\":\"hello\",\"params\":{\"token\":\"t0k3n\"}}", out close);
                var r = Obj(s.HandleLine("{\"id\":2,\"method\":\"nope\"}", out close));
                Equal((long)ErrorCodes.MethodNotFound, ((Dictionary<string, object>)r["error"])["code"], "method not found");
                var again = Obj(s.HandleLine("{\"id\":3,\"method\":\"hello\"}", out close));
                True(again.ContainsKey("result"), "hello after auth is harmless");
            });

            Add("session: tools never run before authentication", () =>
            {
                var b = new FakeBackend();
                var s = new RpcSession(b, token);
                bool close;
                s.HandleLine("{\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\"}}", out close);
                Equal(0, b.Calls, "backend not called");
            });
        }

        // ------------------------------------------------------------------ BoundedLineReader

        private sealed class EndlessReader : TextReader
        {
            public long Served;
            public override int Read() { Served++; return 'a'; }
        }

        private static void RegisterBoundedReader()
        {
            Add("lines: reads LF and CRLF lines, empty lines, and a final unterminated line", () =>
            {
                var r = new BoundedLineReader(new StringReader("one\r\ntwo\n\nthree"), 100);
                Equal("one", r.ReadLine(), "CRLF stripped");
                Equal("two", r.ReadLine(), "LF line");
                Equal("", r.ReadLine(), "empty line");
                Equal("three", r.ReadLine(), "unterminated final line");
                True(r.ReadLine() == null, "end of input");
            });

            Add("lines: empty input and only a newline", () =>
            {
                True(new BoundedLineReader(new StringReader(""), 10).ReadLine() == null, "empty input is null");
                var r = new BoundedLineReader(new StringReader("\n"), 10);
                Equal("", r.ReadLine(), "single empty line");
                True(r.ReadLine() == null, "then end");
            });

            Add("lines: a line of exactly the limit is accepted, one char more is rejected", () =>
            {
                Equal(new string('x', 5), new BoundedLineReader(new StringReader("xxxxx\n"), 5).ReadLine(), "exact limit");
                Throws<LineTooLongException>(() => new BoundedLineReader(new StringReader("xxxxxx\n"), 5).ReadLine());
            });

            Add("lines: a peer that never sends a newline is cut off at the limit (bounded memory)", () =>
            {
                var endless = new EndlessReader();
                var r = new BoundedLineReader(endless, 1000);
                Throws<LineTooLongException>(() => r.ReadLine());
                True(endless.Served <= 1002, "read at most limit+1 characters, read " + endless.Served);
            });

            Add("lines: unterminated overlong tail at end of input is rejected too", () =>
            {
                Throws<LineTooLongException>(() => new BoundedLineReader(new StringReader(new string('y', 50)), 10).ReadLine());
            });

            Add("lines: invalid arguments", () =>
            {
                Throws<ArgumentNullException>(() => new BoundedLineReader(null, 10));
                Throws<ArgumentOutOfRangeException>(() => new BoundedLineReader(new StringReader(""), 0));
            });

            Add("lines: JSON messages split across lines feed the envelope parser", () =>
            {
                var r = new BoundedLineReader(new StringReader("{\"id\":1,\"method\":\"ping\"}\n{\"id\":2,\"method\":\"ping\"}\n"), 1000);
                Equal(1L, Request.Parse(r.ReadLine()).Id, "first id");
                Equal(2L, Request.Parse(r.ReadLine()).Id, "second id");
            });
        }
    }
}
