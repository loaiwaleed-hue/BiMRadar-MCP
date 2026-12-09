using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Ribbon;

namespace BIMRadar.Mcp.Revit
{
    /// <summary>
    /// Single start/stop entry point of the core DLL. Both delivery routes (the .addin manifest and the
    /// pyRevit extension) are thin wrappers that call <see cref="Start(UIControlledApplication, string)"/>
    /// or <see cref="Start(UIApplication, string)"/>.
    /// The T1 spike only starts the guard (named mutex), creates an ExternalEvent and reports status.
    /// </summary>
    public static class Host
    {
        public const string RouteAddin = "addin";
        public const string RoutePyRevit = "pyRevit";

        private static readonly object Gate = new object();

        private static bool _started;
        private static string _route = "-";
        private static string _revitYear = "?";
        private static Mutex _mutex;
        private static bool _ownsMutex;
        private static ExternalEvent _event;
        private static PingHandler _handler;
        private static string _eventState = "not created";
        private static string _guardError; // non-null when the mutex could not be created at all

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

        internal static string DllPath
        {
            get { return Assembly.GetExecutingAssembly().Location; }
        }

        /// <summary>Start from an IExternalApplication (OnStartup). route is "addin" or "pyRevit".</summary>
        public static void Start(UIControlledApplication app, string route)
        {
            string year = "?";
            try { year = app.ControlledApplication.VersionNumber; } catch { }
            StartCore(route, year);
        }

        /// <summary>Start from pyRevit's startup.py (passes __revit__, a UIApplication).</summary>
        public static void Start(UIApplication app, string route)
        {
            string year = "?";
            try { year = app.Application.VersionNumber; } catch { }
            StartCore(route, year);

            // pyRevit route that lost the mutex to the add-in: its own Status button would be a duplicate, hide it.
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

        private static void StartCore(string route, string revitYear)
        {
            lock (Gate)
            {
                string r = string.IsNullOrEmpty(route) ? "unknown" : route;
                Logger.Info(r, "Start requested. Revit " + revitYear + ", dll=" + DllPath + ", runtime=" + Environment.Version);

                if (_started)
                {
                    // Same loaded copy of the DLL got a second Start (pyRevit reload, or both routes resolving to
                    // one assembly instance). Nothing to do.
                    Logger.Info(r, "Already running in this assembly instance (started by route '" + _route + "'); not starting again.");
                    return;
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
                    Logger.Error(r, "Guard unavailable: mutex creation failed (" + _guardError + "). Continuing WITHOUT duplicate protection so the ExternalEvent can still be measured.");
                }

                if (_guardError != null)
                {
                    _ownsMutex = false;
                    CreateExternalEvent();
                    _started = true;
                    return;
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
                    return;
                }

                _ownsMutex = true;
                WriteOwnerInfo();
                Logger.Info(r, "Mutex " + MutexName + " acquired; this loader is the active instance.");

                CreateExternalEvent();
                _started = true;
            }
        }

        private static void CreateExternalEvent()
        {
            try
            {
                _handler = new PingHandler();
                _handler.SetRoute(_route);
                _event = ExternalEvent.Create(_handler);
                _eventState = "created OK";
                Logger.Info(_route, "ExternalEvent.Create succeeded.");
            }
            catch (Exception ex)
            {
                _event = null;
                _eventState = "FAILED: " + ex.GetType().Name + ": " + ex.Message;
                Logger.Error(_route, "ExternalEvent.Create FAILED: " + ex);
                return;
            }

            // Raise once so the log shows whether the handler really runs on the API thread.
            RaisePing("startup");
        }

        /// <summary>Raise the spike's ping event. Handler logs a line when Revit executes it.</summary>
        public static void RaisePing(string reason)
        {
            lock (Gate)
            {
                if (_event == null)
                {
                    Logger.Info(_route, "Ping (" + reason + ") skipped: no ExternalEvent in this instance.");
                    return;
                }
                try
                {
                    var request = _event.Raise();
                    Logger.Info(_route, "ExternalEvent.Raise (" + reason + ") returned " + request);
                }
                catch (Exception ex)
                {
                    Logger.Error(_route, "ExternalEvent.Raise (" + reason + ") FAILED: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        /// <summary>Stop: release the mutex and dispose the ExternalEvent. Safe to call repeatedly.</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                if (!_started)
                {
                    return;
                }

                Logger.Info(_route, "Stop requested.");
                try
                {
                    if (_event != null)
                    {
                        _event.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(_route, "ExternalEvent dispose failed: " + ex.Message);
                }
                _event = null;
                _eventState = "disposed";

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
                sb.AppendLine("ExternalEvent: " + _eventState);
                if (_handler != null)
                {
                    sb.AppendLine("ExternalEvent handler runs so far: " + _handler.Count
                        + (_handler.Count > 0 ? " (last " + _handler.LastRunUtc + ", thread " + _handler.LastThreadId + ")" : ""));
                }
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
