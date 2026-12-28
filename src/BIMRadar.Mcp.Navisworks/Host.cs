using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using BIMRadar.Mcp.Revit.Transport;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// Start/Stop/Status of the listener in one Navisworks process: single-instance mutex, named pipe, discovery
    /// file. All members are called on the main thread (plugin load, menu commands, unload).
    /// </summary>
    internal static class Host
    {
        private const int RequestTimeoutMs = 30000;
        private const string Route = "nw";

        private static MainThreadDispatcher _dispatcher;
        private static Mutex _mutex;
        private static PipeServer _pipe;
        private static SessionInfo _session;
        private static System.Windows.Forms.Timer _titleTimer;

        private static int Pid { get { return Process.GetCurrentProcess().Id; } }
        private static string SessionsDir { get { return Path.Combine(Logger.DataDir, "sessions"); } }
        private static string PipeShortName { get { return "BIMRadarMcp-nw-" + Pid; } }
        private static string MutexName { get { return @"Local\BIMRadarMcp-nw-" + Pid; } }

        /// <summary>Starts the listener. Returns a message for the user.</summary>
        internal static string Start()
        {
            if (_pipe != null) { return "BIMRadar MCP is already running."; }
            try
            {
                if (_dispatcher == null) { _dispatcher = new MainThreadDispatcher(); }

                bool createdNew;
                _mutex = new Mutex(true, MutexName, out createdNew);
                if (!createdNew)
                {
                    _mutex.Dispose();
                    _mutex = null;
                    return "Another copy of the BIMRadar MCP plugin is already listening in this Navisworks.";
                }

                if (!Directory.Exists(SessionsDir))
                {
                    Directory.CreateDirectory(SessionsDir);
                    UserOnlyAcl.RestrictDirectory(SessionsDir);
                }
                try { new SettingsStore(SettingsStore.DefaultPath()).Load(); } catch (Exception) { } // creates settings.json when missing
                SessionStore.ReadAll(SessionsDir, null, true); // clean files of dead processes

                string token = Auth.NewToken();
                var backend = new NavisworksBackend(_dispatcher, ServerInfo, () => RequestTimeoutMs);
                _pipe = new PipeServer(PipeShortName, token, backend, Route);
                _pipe.Start();

                string year = NavisworksProduct.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
                _session = new SessionInfo
                {
                    Pid = Pid,
                    App = SessionInfo.NavisworksApp,
                    AppYear = year,
                    ActiveDocTitle = DocumentTitle(),
                    PipeName = PipeShortName,
                    Token = token,
                    StartedUtc = DateTime.UtcNow.ToString("o"),
                    Route = "plugin"
                };
                SessionStore.Write(SessionsDir, _session, UserOnlyAcl.RestrictFile);
                // Keeps the document title in the discovery file current (a WinForms timer ticks on the main thread).
                _titleTimer = new System.Windows.Forms.Timer { Interval = 5000 };
                _titleTimer.Tick += (s, e) => { RefreshTitle(); Viewer.FeedWatch.Tick(); };
                _titleTimer.Start();
                Logger.Info(Route, "Started. Navisworks " + year + ".");
                return "BIMRadar MCP started.";
            }
            catch (Exception ex)
            {
                Logger.Error(Route, "Start failed: " + ex);
                Stop();
                return "BIMRadar MCP could not start: " + ex.Message + "\nLog: " + Logger.CurrentLogFile;
            }
        }

        internal static string Stop()
        {
            if (_pipe == null && _mutex == null) { return "BIMRadar MCP is not running."; }
            if (_titleTimer != null) { _titleTimer.Dispose(); _titleTimer = null; }
            if (_session != null)
            {
                SessionStore.Delete(SessionsDir, _session.Pid);
                _session = null;
            }
            // Release callers that are waiting for this (the main) thread before joining the pipe threads.
            if (_dispatcher != null) { _dispatcher.Shutdown(); _dispatcher = null; }
            if (_pipe != null)
            {
                try { _pipe.Stop(); } catch (Exception ex) { Logger.Error(Route, "Pipe stop failed: " + ex.Message); }
                _pipe = null;
            }
            if (_mutex != null)
            {
                try { _mutex.ReleaseMutex(); } catch (Exception ex) { Logger.Error(Route, "ReleaseMutex failed: " + ex.Message); }
                _mutex.Dispose();
                _mutex = null;
            }
            Logger.Info(Route, "Stopped.");
            return "BIMRadar MCP stopped.";
        }

        internal static string Status()
        {
            if (_pipe == null) { return "BIMRadar MCP is stopped.\nLog: " + Logger.CurrentLogFile; }
            return "BIMRadar MCP is running.\nPipe: \\\\.\\pipe\\" + PipeShortName
                + "\nNavisworks " + NavisworksProduct.Year + (NavisworksProduct.IsManage ? " Manage" : " (no Clash API)")
                + "\nClients connected: " + _pipe.ClientCount + ", requests: " + _pipe.RequestsHandled
                + "\nLog: " + Logger.CurrentLogFile;
        }

        /// <summary>The title in the discovery file is read at start and refreshed by a timer.</summary>
        internal static void RefreshTitle()
        {
            if (_session == null) { return; }
            string title = DocumentTitle();
            if (title == _session.ActiveDocTitle) { return; }
            _session.ActiveDocTitle = title;
            try { SessionStore.Write(SessionsDir, _session, UserOnlyAcl.RestrictFile); }
            catch (Exception ex) { Logger.Error(Route, "Writing the discovery file failed: " + ex.Message); }
        }

        private static string DocumentTitle()
        {
            try
            {
                var doc = Autodesk.Navisworks.Api.Application.ActiveDocument;
                return doc == null || doc.IsClear ? "" : doc.Title ?? "";
            }
            catch (Exception) { return ""; }
        }

        private static Dictionary<string, object> ServerInfo()
        {
            return new Dictionary<string, object>
            {
                { "server", "BIMRadar.Mcp.Navisworks" },
                { "version", typeof(Host).Assembly.GetName().Version.ToString() },
                { "app", SessionInfo.NavisworksApp },
                { "pid", Pid }
            };
        }
    }
}
