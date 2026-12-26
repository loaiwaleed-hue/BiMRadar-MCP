using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Why a call to an application failed, for callers that write their own message.</summary>
    internal enum CallFailure
    {
        Other,
        /// <summary>No answer: a dialog or a long command is in the way, or all client slots are taken.</summary>
        Busy,
        /// <summary>The application runs, but its BIMRadar listener is stopped or cannot be opened.</summary>
        Stopped,
        /// <summary>No document is open.</summary>
        NoDocument
    }

    /// <summary>A failure to report to the AI as a tool result with isError:true (clear text, not a protocol error).</summary>
    internal sealed class ServerToolException : Exception
    {
        internal ServerToolException(string message) : base(message) { }
        internal ServerToolException(string message, CallFailure kind) : base(message) { Kind = kind; }

        internal CallFailure Kind { get; private set; }

        /// <summary>The call was sent and no final answer came back: it may have run, or still be running.</summary>
        internal bool OutcomeUnknown { get; set; }
    }

    /// <summary>
    /// The server's connection to ONE session of one application (Revit or Navisworks; see <see cref="App"/>): attach rules, hello/token handshake, tool list, forwarding,
    /// error mapping and reconnect. Policy (D2): one long-lived pipe connection; when it drops, the next call
    /// re-reads the discovery files and reconnects; a call is only re-sent when it provably never left the server.
    /// </summary>
    internal sealed class HostClient
    {
        private readonly ISessionCatalog _catalog;
        private readonly ILinkFactory _factory;
        private readonly ILog _log;
        private readonly Func<int, bool> _isRunning;

        internal AppProfile App { get; private set; }

        private IRevitLink _link;
        private long _nextId = 1;
        private List<object> _tools = new List<object>();

        /// <param name="isRunning">True when the given pid is a running process of this application. Injectable for tests.</param>
        internal HostClient(ISessionCatalog catalog, ILinkFactory factory, ILog log, Func<int, bool> isRunning = null, AppProfile app = null)
        {
            App = app ?? AppProfile.Revit;
            _catalog = catalog;
            _factory = factory;
            _log = log;
            _isRunning = isRunning ?? App.IsRunning;
        }

        /// <summary>A second, unattached client of the same application, to reach another session without moving this one.</summary>
        internal HostClient Sibling() { return new HostClient(_catalog, _factory, _log, _isRunning, App); }

        internal SessionInfo Attached { get; private set; }
        internal bool Connected { get { return _link != null; } }

        /// <summary>The tool descriptors the application reported on the last connect (name, description, inputSchema, readOnly).</summary>
        internal IList<object> Tools { get { return _tools; } }

        /// <summary>The application's remark about its tool list (e.g. why tools are absent), or null.</summary>
        internal string ToolsNote { get; private set; }

        /// <summary>Changes whenever the set of Revit tools changes (used for tools/list_changed).</summary>
        internal string ToolsSignature { get { return Json.Serialize(_tools); } }

        internal IList<SessionInfo> LiveSessions() { return _catalog.ReadLive(); }

        internal bool HasTool(string name)
        {
            return _tools.Any(t => string.Equals(ToolName(t), name, StringComparison.Ordinal));
        }

        internal static string ToolName(object tool)
        {
            var d = tool as Dictionary<string, object>;
            object n;
            return d != null && d.TryGetValue("name", out n) ? n as string : null;
        }

        // ------------------------------------------------------------------ attach / connect

        /// <summary>attach_session: pid optional (default = the only live session).</summary>
        internal SessionInfo Attach(int? pid)
        {
            string error;
            SessionInfo target = SessionSelector.Select(_catalog.ReadLive(), pid, out error, App);
            if (target == null) { throw new ServerToolException(error); }
            ConnectTo(target);
            return target;
        }

        /// <summary>Attaches when exactly one session is live and nothing is attached yet. Never throws.</summary>
        internal void TryAutoAttach()
        {
            if (Attached != null) { return; }
            try { EnsureConnected(); }
            catch (ServerToolException ex) { _log.Info("Auto-attach not possible: " + FirstLine(ex.Message)); }
        }

        /// <summary>Makes sure there is a live connection, reconnecting (re-reading discovery) if it dropped.</summary>
        internal void EnsureConnected()
        {
            if (_link != null) { return; }

            IList<SessionInfo> live = SessionSelector.Of(_catalog.ReadLive(), App);
            SessionInfo target = null;
            string prefix = "";

            if (Attached != null)
            {
                int pid = Attached.Pid;
                target = live.FirstOrDefault(s => s.Pid == pid);
                if (target == null && _isRunning(pid))
                {
                    // The application is still open but its MCP listener is stopped (discovery entry removed). Do not
                    // switch to another session silently; keep Attached so Start reconnects to the same session.
                    _log.Info("Attached " + App.Name + " session pid " + pid + " is running but MCP is stopped.");
                    throw new ServerToolException("BIMRadar MCP is stopped in this " + App.Name + " session (pid " + pid
                        + ") \u2014 " + App.StoppedHint + ", then try again.", CallFailure.Stopped);
                }
                if (target == null)
                {
                    _log.Info("Attached " + App.Name + " session pid " + pid + " is gone.");
                    Attached = null;
                    prefix = "The " + App.Name + " session (pid " + pid + ") you were attached to was closed. ";
                }
                else
                {
                    _log.Info("Reconnecting to " + App.Name + " session pid " + pid + ".");
                }
            }

            if (target == null)
            {
                string error;
                target = SessionSelector.Select(live, null, out error, App);
                if (target == null) { throw new ServerToolException(prefix + error); }
            }

            ConnectTo(target);
        }

        private void ConnectTo(SessionInfo s)
        {
            DropLink();

            IRevitLink link;
            try
            {
                link = _factory.Connect(s);
            }
            catch (LinkBusyException)
            {
                throw new ServerToolException("Could not connect to this " + App.Name + " session (pid " + s.Pid + "): " + App.Name + " is not responding (modal dialog / long command) "
                    + "or its pipe client limit (8) is reached. Close the dialog or some other BIMRadar client and retry.", CallFailure.Busy);
            }
            catch (LinkUnavailableException ex)
            {
                throw new ServerToolException(App.Name + " session pid " + s.Pid + " is not reachable (" + ex.Message
                    + "). " + App.Name + " may have been closed or MCP stopped: " + App.StartHint + ", then try again.", CallFailure.Stopped);
            }

            try
            {
                var hello = Rpc(link, "hello", new Dictionary<string, object> { { "token", s.Token } });
                ThrowIfError(hello);
                var list = Rpc(link, "tools/list", new Dictionary<string, object>());
                ThrowIfError(list);
                _tools = ParseTools(list);
                ToolsNote = ParseNote(list);
            }
            catch (ServerToolException)
            {
                link.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is LinkBrokenBeforeSendException || ex is LinkClosedException)
            {
                link.Dispose();
                throw new ServerToolException("Lost the connection to " + App.Name + " session pid " + s.Pid + " while connecting (" + ex.Message + "). Try again.");
            }

            _link = link;
            Attached = s;
            _log.Info("Attached to " + App.Name + " session pid " + s.Pid + " (" + App.Name + " " + s.AppYear + "), " + _tools.Count + " tool(s).");
        }

        private void DropLink()
        {
            IRevitLink l = _link;
            _link = null;
            if (l != null) { try { l.Dispose(); } catch { } }
        }

        internal void Close() { DropLink(); }

        // ------------------------------------------------------------------ calls

        /// <summary>Forwards a tool call. Returns the application's result object; throws ServerToolException with a clear message.</summary>
        internal object Call(string name, Dictionary<string, object> arguments)
        {
            for (int attempt = 0; ; attempt++)
            {
                EnsureConnected();

                Dictionary<string, object> response;
                try
                {
                    response = Rpc(_link, "tools/call", new Dictionary<string, object>
                    {
                        { "name", name },
                        { "arguments", arguments }
                    }, ResponseWaitMs(name));
                }
                catch (ServerToolException ex)
                {
                    // An unreadable answer to a call that was sent: it may well have run.
                    ex.OutcomeUnknown = true;
                    throw;
                }
                catch (LinkBrokenBeforeSendException ex)
                {
                    // The message never reached the application, so sending it again on a fresh connection is safe.
                    DropLink();
                    if (attempt == 0) { _log.Info("Stale connection (" + ex.Message + "); reconnecting."); continue; }
                    throw new ServerToolException("Could not reach " + App.Name + " (" + ex.Message + "). Try again.");
                }
                catch (LinkClosedException ex)
                {
                    DropLink();
                    throw new ServerToolException("The connection to " + App.Name + " was lost while running '" + name + "' (" + ex.Message
                        + "). Whether the tool ran is unknown. The next call reconnects automatically.", ex.TimedOut ? CallFailure.Busy : CallFailure.Other)
                    { OutcomeUnknown = true };
                }

                ThrowIfError(response);
                object result;
                response.TryGetValue("result", out result);
                return result;
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// How long to wait for this tool's answer when the application reports "timeoutSeconds" for it (its own run
        /// limit), plus a margin so the application's clear timeout error arrives first. 0 = the link's default.
        /// </summary>
        internal int ResponseWaitMs(string name)
        {
            foreach (object t in _tools)
            {
                object v;
                if (ToolName(t) == name && ((Dictionary<string, object>)t).TryGetValue("timeoutSeconds", out v) && v is long)
                {
                    long seconds = Math.Max(0, Math.Min((long)v, 3600));
                    return seconds == 0 ? 0 : (int)(seconds + 15) * 1000;
                }
            }
            return 0;
        }

        private Dictionary<string, object> Rpc(IRevitLink link, string method, Dictionary<string, object> prms, int waitMs = 0)
        {
            var request = new Dictionary<string, object>();
            request["id"] = _nextId++;
            request["method"] = method;
            request["params"] = prms;

            var timed = link as ITimedLink;
            string line = timed != null && waitMs > 0 ? timed.Send(Json.Serialize(request), waitMs) : link.Send(Json.Serialize(request));
            try
            {
                var d = Json.Parse(line) as Dictionary<string, object>;
                if (d != null) { return d; }
            }
            catch (JsonParseException) { }
            throw new ServerToolException(App.Name + " sent an invalid reply.");
        }

        private void ThrowIfError(Dictionary<string, object> response)
        {
            object err;
            if (!response.TryGetValue("error", out err) || err == null) { return; }

            var e = err as Dictionary<string, object>;
            int code = ErrorCodes.InternalError;
            string message = "Unknown error";
            if (e != null)
            {
                object c, m;
                if (e.TryGetValue("code", out c) && c is long) { code = (int)(long)c; }
                if (e.TryGetValue("message", out m) && m is string) { message = (string)m; }
            }
            CallFailure kind = code == ErrorCodes.Busy || code == ErrorCodes.Timeout ? CallFailure.Busy
                : code == ErrorCodes.NoDocument ? CallFailure.NoDocument : CallFailure.Other;
            throw new ServerToolException(MapError(code, message, App), kind) { OutcomeUnknown = code == ErrorCodes.Timeout };
        }

        /// <summary>Turns an application-side error into text the AI can act on.</summary>
        internal static string MapError(int code, string message, AppProfile app = null)
        {
            string name = (app ?? AppProfile.Revit).Name;
            switch (code)
            {
                case ErrorCodes.Busy:
                    return message + " (" + name + " is busy)";
                case ErrorCodes.NoDocument:
                case ErrorCodes.Disabled:
                    return message;
                case ErrorCodes.Timeout:
                    return message + " The tool may still be running in " + name + ".";
                case ErrorCodes.Unauthorized:
                    return name + " rejected the session token (" + message + "). " + name + "'s MCP was probably restarted; the next call re-reads the session file.";
                default:
                    return name + " reported an error (" + code + "): " + message;
            }
        }

        private static List<object> ParseTools(Dictionary<string, object> response)
        {
            var result = new List<object>();
            object r;
            var rd = response.TryGetValue("result", out r) ? r as Dictionary<string, object> : null;
            object tools;
            var list = rd != null && rd.TryGetValue("tools", out tools) ? tools as List<object> : null;
            if (list != null)
            {
                foreach (object t in list)
                {
                    if (t is Dictionary<string, object> && ToolName(t) != null) { result.Add(t); }
                }
            }
            return result;
        }

        private static string ParseNote(Dictionary<string, object> response)
        {
            object r, n;
            var rd = response.TryGetValue("result", out r) ? r as Dictionary<string, object> : null;
            return rd != null && rd.TryGetValue("note", out n) ? n as string : null;
        }

        private static string FirstLine(string s)
        {
            int i = s.IndexOf('\n');
            return i < 0 ? s : s.Substring(0, i);
        }
    }
}
