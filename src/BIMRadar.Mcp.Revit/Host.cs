using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Ribbon;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Transport;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit
{
    /// <summary>
    /// Single start/stop entry point of the core DLL. Both delivery routes (the .addin manifest and the
    /// pyRevit extension) are thin wrappers that call <see cref="Start(UIControlledApplication, string)"/>
    /// or <see cref="Start(UIApplication, string)"/>.
    /// Start: single-instance mutex, ExternalEvent dispatcher, named-pipe listener, discovery file.
    /// </summary>
    public static class Host
    {
        public const string RouteAddin = "addin";
        public const string RoutePyRevit = "pyRevit";

        private static readonly object Gate = new object();

        private static bool _started;
        private static string _route = "-";
        private static string _lastRoute;
        private static string _revitYear = "?";
        private static Mutex _mutex;
        private static bool _ownsMutex;
        private static string _guardError; // non-null when the mutex could not be created at all

        private static Dispatcher _dispatcher;
        private static PipeServer _pipe;
        private static SessionInfo _session;
        private static Action _unhookEvents;

        /// <summary>Per-request timeout for tool calls (default 30 s).</summary>
        public static int RequestTimeoutSeconds = 30;

        /// <summary>Named mutex for this Revit process. Local\ = per logon session; one Revit = one pid.</summary>
        internal static string MutexName
        {
            get { return @"Local\BIMRadarMcp-" + CurrentPid; }
        }

        private static int CurrentPid
        {
            get { return System.Diagnostics.Process.GetCurrentProcess().Id; }
        }

        private static string OwnerFile
        {
            get { return Path.Combine(Logger.DataDir, "owner-" + CurrentPid + ".txt"); }
        }

        internal static string SessionsDir
        {
            get { return Path.Combine(Logger.DataDir, "sessions"); }
        }

        internal static string PipeShortName
        {
            get { return "BIMRadarMcp-" + CurrentPid; }
        }

        internal static string DllPath
        {
            get { return Assembly.GetExecutingAssembly().Location; }
        }

        /// <summary>Route used by the last Start (so buttons can restart with the same route).</summary>
        internal static string LastRoute
        {
            get { lock (Gate) { return _lastRoute; } }
        }

        // ------------------------------------------------------------------ start

        /// <summary>Start from an IExternalApplication (OnStartup). route is "addin" or "pyRevit".</summary>
        public static void Start(UIControlledApplication app, string route)
        {
            string year = "?";
            try { year = app.ControlledApplication.VersionNumber; } catch { }

            bool started = StartCore(route, year, null);
            if (started)
            {
                HookEvents(app);
                ClaudeConnectionHeal.Schedule(route);
            }
        }

        /// <summary>Start from pyRevit's startup.py or a button (passes a UIApplication).</summary>
        public static void Start(UIApplication app, string route)
        {
            string year = "?";
            string title = null;
            try { year = app.Application.VersionNumber; } catch { }
            try { if (app.ActiveUIDocument != null) { title = app.ActiveUIDocument.Document.Title; } } catch { }

            bool started = StartCore(route, year, title);
            if (started)
            {
                HookEvents(app);
                ClaudeConnectionHeal.Schedule(route);
            }

            // pyRevit route that lost the mutex to the add-in: its own buttons would be duplicates, hide them.
            // Never done when the guard was unavailable (we then do not know that a peer owns the UI).
            if (route == RoutePyRevit && PeerOwnsInstance)
            {
                PeerButtonHider.Schedule(app);
            }
        }

        /// <summary>True when this loader holds the single-instance mutex.</summary>
        public static bool IsActiveInstance
        {
            get { lock (Gate) { return _started && _ownsMutex; } }
        }

        /// <summary>Route that owns the instance ("addin"/"pyRevit"); read from the owner file when it is not us.</summary>
        public static string ActiveRoute
        {
            get
            {
                lock (Gate)
                {
                    if (_started && _ownsMutex) { return _route; }
                    string info = ReadOwnerInfo();
                    int i = info.IndexOf("route=", StringComparison.Ordinal);
                    if (i < 0) { return "unknown"; }
                    int j = info.IndexOf(';', i);
                    return info.Substring(i + 6, (j < 0 ? info.Length : j) - i - 6);
                }
            }
        }

        /// <summary>True when another loader definitely owns the mutex (not when the guard is merely unavailable).</summary>
        internal static bool PeerOwnsInstance
        {
            get { lock (Gate) { return _started && !_ownsMutex && _guardError == null; } }
        }

        /// <returns>true when this call started the services (this loader is the active instance).</returns>
        private static bool StartCore(string route, string revitYear, string activeDocTitle)
        {
            lock (Gate)
            {
                string r = string.IsNullOrEmpty(route) ? "unknown" : route;
                _lastRoute = r;
                Logger.Info(r, "Start requested. Revit " + revitYear + ", dll=" + DllPath + ", runtime=" + Environment.Version);

                if (_started)
                {
                    // Same loaded copy of the DLL got a second Start (pyRevit reload, or both routes resolving to
                    // one assembly instance). Nothing to do.
                    Logger.Info(r, "Already running in this assembly instance (started by route '" + _route + "'); not starting again.");
                    return false;
                }

                _route = r;
                _revitYear = revitYear;

                bool createdNew = false;
                _guardError = null;
                try
                {
                    _mutex = new Mutex(true, MutexName, out createdNew);
                }
                catch (Exception ex)
                {
                    // Distinct from "another loader owns it": we do not know who runs, so do not claim anyone does.
                    _mutex = null;
                    _guardError = ex.GetType().Name + ": " + ex.Message;
                    Logger.Error(r, "Guard unavailable: mutex creation failed (" + _guardError + "). Continuing WITHOUT duplicate protection; the pipe is not started.");
                }

                if (_guardError != null)
                {
                    _ownsMutex = false;
                    CreateDispatcher();
                    _started = true;
                    return true;
                }

                if (!createdNew)
                {
                    // Another copy of the DLL (loaded from a different folder, by the other route) owns the mutex.
                    _ownsMutex = false;
                    if (_mutex != null)
                    {
                        _mutex.Dispose();
                        _mutex = null;
                    }
                    Logger.Info(r, "Already running: mutex " + MutexName + " is owned by another loader. Owner info: " + ReadOwnerInfo() + ". Not starting a second listener.");
                    // Still mark started so Status works and repeated Start calls stay no-ops.
                    _started = true;
                    return false;
                }

                _ownsMutex = true;
                WriteOwnerInfo();
                Logger.Info(r, "Mutex " + MutexName + " acquired; this loader is the active instance.");

                CreateDispatcher();
                StartPipeAndSession(activeDocTitle);
                _started = true;
                return true;
            }
        }

        private static void CreateDispatcher()
        {
            _dispatcher = new Dispatcher();
            _dispatcher.Initialize(_route);
        }

        private static void StartPipeAndSession(string activeDocTitle)
        {
            try
            {
                EnsureSessionsDir();
                try { SafetyService.Settings(); } catch (Exception) { } // creates settings.json with safe defaults when missing
                SessionStore.ReadAll(SessionsDir, null, true); // clean files of dead processes

                string token = Auth.NewToken();
                var backend = new RevitBackend(_dispatcher, ServerInfo, () => RequestTimeoutSeconds * 1000);
                _pipe = new PipeServer(PipeShortName, token, backend, _route);
                _pipe.Start();

                _session = new SessionInfo
                {
                    Pid = CurrentPid,
                    RevitYear = _revitYear,
                    AppYear = _revitYear,
                    ActiveDocTitle = activeDocTitle ?? "",
                    PipeName = PipeShortName,
                    Token = token,
                    StartedUtc = DateTime.UtcNow.ToString("o"),
                    Route = _route
                };
                WriteSessionFile();
            }
            catch (Exception ex)
            {
                Logger.Error(_route, "Starting the pipe/discovery file failed: " + ex);
            }
        }

        /// <summary>Creates the sessions folder if needed and restricts it to the current user (so temp files are never readable by others).</summary>
        private static void EnsureSessionsDir()
        {
            if (!Directory.Exists(SessionsDir))
            {
                Directory.CreateDirectory(SessionsDir);
                UserOnlyAcl.RestrictDirectory(SessionsDir);
            }
        }

        private static void WriteSessionFile()
        {
            if (_session == null) { return; }
            try
            {
                EnsureSessionsDir();
                SessionStore.Write(SessionsDir, _session, UserOnlyAcl.RestrictFile);
            }
            catch (Exception ex)
            {
                Logger.Error(_route, "Writing the discovery file failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static Dictionary<string, object> ServerInfo()
        {
            var d = new Dictionary<string, object>();
            d["server"] = "BIMRadar.Mcp.Revit";
            d["version"] = typeof(Host).Assembly.GetName().Version.ToString();
            d["revitYear"] = _revitYear;
            d["pid"] = CurrentPid;
            d["route"] = _route;
            return d;
        }

        // ------------------------------------------------------------------ active document tracking

        private static void HookEvents(UIControlledApplication app)
        {
            EventHandler<ViewActivatedEventArgs> onView = (s, e) => SetActiveDoc(SafeTitle(e));
            EventHandler<DocumentOpenedEventArgs> onOpen = (s, e) => SetActiveDoc(e.Document != null ? e.Document.Title : null);
            try
            {
                app.ViewActivated += onView;
                app.ControlledApplication.DocumentOpened += onOpen;
                _unhookEvents = () =>
                {
                    app.ViewActivated -= onView;
                    app.ControlledApplication.DocumentOpened -= onOpen;
                };
            }
            catch (Exception ex)
            {
                Logger.Error(_route, "Hooking document events failed: " + ex.Message);
            }
        }

        private static void HookEvents(UIApplication app)
        {
            EventHandler<ViewActivatedEventArgs> onView = (s, e) => SetActiveDoc(SafeTitle(e));
            EventHandler<DocumentOpenedEventArgs> onOpen = (s, e) => SetActiveDoc(e.Document != null ? e.Document.Title : null);
            try
            {
                app.ViewActivated += onView;
                app.Application.DocumentOpened += onOpen;
                _unhookEvents = () =>
                {
                    app.ViewActivated -= onView;
                    app.Application.DocumentOpened -= onOpen;
                };
            }
            catch (Exception ex)
            {
                Logger.Error(_route, "Hooking document events failed: " + ex.Message);
            }
        }

        private static string SafeTitle(ViewActivatedEventArgs e)
        {
            try { return e.Document != null ? e.Document.Title : null; } catch { return null; }
        }

        private static void SetActiveDoc(string title)
        {
            if (title == null) { return; }
            lock (Gate)
            {
                if (_session == null || _session.ActiveDocTitle == title) { return; }
                _session.ActiveDocTitle = title;
                WriteSessionFile();
            }
        }

        // ------------------------------------------------------------------ stop

        /// <summary>Stop: pipe, discovery file, dispatcher and mutex. Safe to call repeatedly. Stops only this loader's instance.</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                if (!_started)
                {
                    return;
                }

                Logger.Info(_route, "Stop requested.");

                try { if (_unhookEvents != null) { _unhookEvents(); } }
                catch (Exception ex) { Logger.Error(_route, "Unhooking events failed: " + ex.Message); }
                _unhookEvents = null;

                if (_pipe != null)
                {
                    try { _pipe.Stop(); } catch (Exception ex) { Logger.Error(_route, "Pipe stop failed: " + ex.Message); }
                    _pipe = null;
                }

                if (_session != null)
                {
                    SessionStore.Delete(SessionsDir, _session.Pid);
                    _session = null;
                }

                if (_dispatcher != null)
                {
                    _dispatcher.Shutdown();
                }

                if (_mutex != null)
                {
                    try { if (_ownsMutex) { _mutex.ReleaseMutex(); } }
                    catch (Exception ex) { Logger.Error(_route, "ReleaseMutex failed: " + ex.Message); }
                    _mutex.Dispose();
                    _mutex = null;
                }
                if (_ownsMutex)
                {
                    try { File.Delete(OwnerFile); } catch { }
                }

                _ownsMutex = false;
                _guardError = null;
                _started = false;
                Logger.Info(_route, "Stopped.");
            }
        }

        // ------------------------------------------------------------------ status

        /// <summary>Human-readable status text (used by the Status button).</summary>
        public static string Status()
        {
            lock (Gate)
            {
                string mutexLine;
                bool mutexExists = false;
                try
                {
                    Mutex probe;
                    if (Mutex.TryOpenExisting(MutexName, out probe))
                    {
                        mutexExists = true;
                        probe.Dispose();
                    }
                }
                catch { }

                if (_guardError != null)
                {
                    mutexLine = "guard unavailable: " + _guardError;
                }
                else if (_ownsMutex)
                {
                    mutexLine = "held by THIS loader (route " + _route + ")";
                }
                else if (mutexExists)
                {
                    mutexLine = "held by ANOTHER loader: " + ReadOwnerInfo();
                }
                else
                {
                    mutexLine = "not held";
                }

                var sb = new StringBuilder();
                sb.AppendLine("Loaded by route: " + (_started ? _route : "(not started)"));
                sb.AppendLine("Revit year: " + _revitYear + "   (build " + BuildSymbol + ")");
                sb.AppendLine("Runtime: " + Environment.Version + "   process pid " + CurrentPid);
                sb.AppendLine("DLL: " + DllPath);
                sb.AppendLine("Mutex " + MutexName + ": " + mutexLine);
                sb.AppendLine("This loader is the active instance: " + (_ownsMutex ? "yes" : (_guardError != null ? "unknown (guard unavailable, no duplicate protection)" : "no")));
                sb.AppendLine("ExternalEvent: " + (_dispatcher != null ? _dispatcher.State : "not created"));
                if (_pipe != null)
                {
                    sb.AppendLine("Pipe: \\\\.\\pipe\\" + _pipe.PipeName);
                    sb.AppendLine("Clients connected: " + _pipe.ClientCount + " (max " + PipeServer.MaxClients + ")");
                    sb.AppendLine("Pipe messages handled: " + _pipe.RequestsHandled);
                    sb.AppendLine("Permission gates (" + SafetyService.SettingsPath + "):");
                    sb.AppendLine(SafetyService.Settings().Describe());
                    sb.AppendLine("Audit log folder: " + SafetyService.AuditDirectory);
                }
                else
                {
                    sb.AppendLine("Pipe: not running" + (_started && !_ownsMutex ? " in this loader" : ""));
                }
                if (_dispatcher != null)
                {
                    sb.AppendLine("Tool requests served on the API thread: " + _dispatcher.RequestsServed);
                }
                sb.AppendLine("Routines dropdown: " + RoutinesRibbon.StatusLine + " (it works without the listener)");
                sb.AppendLine("Pinned buttons: " + PinsRibbon.StatusLine);
                sb.AppendLine("Discovery file: " + (_session != null ? SessionStore.FilePath(SessionsDir, _session.Pid) : "(none)"));
                sb.AppendLine("Log: " + Logger.CurrentLogFile);
                return sb.ToString();
            }
        }

        private static string BuildSymbol
        {
            get
            {
#if R27
                return "R27";
#elif R26
                return "R26";
#elif R25
                return "R25";
#elif R24
                return "R24";
#elif R23
                return "R23";
#elif R22
                return "R22";
#else
                return "unknown";
#endif
            }
        }

        private static void WriteOwnerInfo()
        {
            try
            {
                Directory.CreateDirectory(Logger.DataDir);
                File.WriteAllText(OwnerFile, "route=" + _route + "; dll=" + DllPath + "; since=" + DateTime.Now.ToString("s"));
            }
            catch (Exception ex)
            {
                Logger.Error(_route, "Could not write owner file: " + ex.Message);
            }
        }

        private static string ReadOwnerInfo()
        {
            try
            {
                return File.Exists(OwnerFile) ? File.ReadAllText(OwnerFile).Trim() : "(owner info file not found)";
            }
            catch (Exception ex)
            {
                return "(could not read owner info: " + ex.Message + ")";
            }
        }
    }
}
