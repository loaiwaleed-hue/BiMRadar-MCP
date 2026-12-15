using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>A failure to report to the AI as a tool result with isError:true (clear text, not a protocol error).</summary>
    internal sealed class ServerToolException : Exception
    {
        internal ServerToolException(string message) : base(message) { }
    }

    /// <summary>
    /// The server's connection to ONE Revit session: attach rules, hello/token handshake, tool list, forwarding,
    /// error mapping and reconnect. Policy (D2): one long-lived pipe connection; when it drops, the next call
    /// re-reads the discovery files and reconnects; a call is only re-sent when it provably never left the server.
    /// </summary>
    internal sealed class RevitClient
    {
        private readonly ISessionCatalog _catalog;
        private readonly ILinkFactory _factory;
        private readonly ILog _log;
        private readonly Func<int, bool> _isRevitRunning;

        private IRevitLink _link;
        private long _nextId = 1;
        private List<object> _tools = new List<object>();

        /// <param name="isRevitRunning">True when the given pid is a running Revit process. Injectable for tests.</param>
        internal RevitClient(ISessionCatalog catalog, ILinkFactory factory, ILog log, Func<int, bool> isRevitRunning = null)
        {
            _catalog = catalog;
            _factory = factory;
            _log = log;
            _isRevitRunning = isRevitRunning ?? IsRevitProcess;
        }

        /// <summary>True when the pid is a live process whose name contains "Revit".</summary>
        internal static bool IsRevitProcess(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !p.HasExited && p.ProcessName.IndexOf("Revit", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        internal SessionInfo Attached { get; private set; }
        internal bool Connected { get { return _link != null; } }

        /// <summary>The tool descriptors Revit reported on the last connect (name, description, inputSchema, readOnly).</summary>
        internal IList<object> RevitTools { get { return _tools; } }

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
            SessionInfo target = SessionSelector.Select(_catalog.ReadLive(), pid, out error);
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

            IList<SessionInfo> live = _catalog.ReadLive();
            SessionInfo target = null;
            string prefix = "";

            if (Attached != null)
            {
                int pid = Attached.Pid;
                target = live.FirstOrDefault(s => s.Pid == pid);
                if (target == null && _isRevitRunning(pid))
                {
                    // Revit is still open but its MCP listener is stopped (discovery entry removed). Do not
                    // switch to another Revit silently; keep Attached so Start reconnects to the same session.
                    _log.Info("Attached Revit session pid " + pid + " is running but MCP is stopped.");
                    throw new ServerToolException("BIMRadar MCP is stopped in this Revit session (pid " + pid
                        + ") \u2014 press Start on the BIMRadar MCP button in Revit, then try again.");
                }
                if (target == null)
                {
                    _log.Info("Attached Revit session pid " + pid + " is gone.");
                    Attached = null;
                    prefix = "The Revit session (pid " + pid + ") you were attached to was closed. ";
                }
                else
                {
                    _log.Info("Reconnecting to Revit session pid " + pid + ".");
                }
            }

            if (target == null)
            {
                string error;
                target = SessionSelector.Select(live, null, out error);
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
                throw new ServerToolException("Could not connect to this Revit session (pid " + s.Pid + "): Revit is not responding (modal dialog / long command) "
                    + "or its pipe client limit (8) is reached. Close the dialog or some other BIMRadar client and retry.");
            }
            catch (LinkUnavailableException ex)
            {
                throw new ServerToolException("Revit session pid " + s.Pid + " is not reachable (" + ex.Message
                    + "). Revit may have been closed or MCP stopped: press Start in the BIMRadar > MCP panel, then try again.");
            }

            try
            {
                var hello = Rpc(link, "hello", new Dictionary<string, object> { { "token", s.Token } });
                ThrowIfError(hello);
                var list = Rpc(link, "tools/list", new Dictionary<string, object>());
                ThrowIfError(list);
                _tools = ParseTools(list);
            }
            catch (ServerToolException)
            {
                link.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is LinkBrokenBeforeSendException || ex is LinkClosedException)
            {
                link.Dispose();
                throw new ServerToolException("Lost the connection to Revit session pid " + s.Pid + " while connecting (" + ex.Message + "). Try again.");
            }

            _link = link;
            Attached = s;
            _log.Info("Attached to Revit session pid " + s.Pid + " (Revit " + s.RevitYear + "), " + _tools.Count + " Revit tool(s).");
        }

        private void DropLink()
        {
            IRevitLink l = _link;
            _link = null;
            if (l != null) { try { l.Dispose(); } catch { } }
        }

        internal void Close() { DropLink(); }

        // ------------------------------------------------------------------ calls

        /// <summary>Forwards a Revit tool call. Returns Revit's result object; throws ServerToolException with a clear message.</summary>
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
                    });
                }
                catch (LinkBrokenBeforeSendException ex)
                {
                    // The message never reached Revit, so sending it again on a fresh connection is safe.
                    DropLink();
                    if (attempt == 0) { _log.Info("Stale connection (" + ex.Message + "); reconnecting."); continue; }
                    throw new ServerToolException("Could not reach Revit (" + ex.Message + "). Try again.");
                }
                catch (LinkClosedException ex)
                {
                    DropLink();
                    throw new ServerToolException("The connection to Revit was lost while running '" + name + "' (" + ex.Message
                        + "). Whether the tool ran is unknown. The next call reconnects automatically.");
                }

                ThrowIfError(response);
                object result;
                response.TryGetValue("result", out result);
                return result;
            }
        }

        // ------------------------------------------------------------------ helpers

        private Dictionary<string, object> Rpc(IRevitLink link, string method, Dictionary<string, object> prms)
        {
            var request = new Dictionary<string, object>();
            request["id"] = _nextId++;
            request["method"] = method;
            request["params"] = prms;

            string line = link.Send(Json.Serialize(request));
            try
            {
                var d = Json.Parse(line) as Dictionary<string, object>;
                if (d != null) { return d; }
            }
            catch (JsonParseException) { }
            throw new ServerToolException("Revit sent an invalid reply.");
        }

        private static void ThrowIfError(Dictionary<string, object> response)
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
            throw new ServerToolException(MapError(code, message));
        }

        /// <summary>Turns a Revit-side error into text the AI can act on.</summary>
        internal static string MapError(int code, string message)
        {
            switch (code)
            {
                case ErrorCodes.Busy:
                    return message + " (Revit is busy)";
                case ErrorCodes.NoDocument:
                case ErrorCodes.Disabled:
                    return message;
                case ErrorCodes.Timeout:
                    return message + " The tool may still be running in Revit.";
                case ErrorCodes.Unauthorized:
                    return "Revit rejected the session token (" + message + "). Revit's MCP was probably restarted; the next call re-reads the session file.";
                default:
                    return "Revit reported an error (" + code + "): " + message;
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

        private static string FirstLine(string s)
        {
            int i = s.IndexOf('\n');
            return i < 0 ? s : s.Substring(0, i);
        }
    }
}
