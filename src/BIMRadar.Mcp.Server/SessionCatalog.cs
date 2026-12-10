using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>Where live Revit sessions come from (discovery folder; faked in tests).</summary>
    internal interface ISessionCatalog
    {
        IList<SessionInfo> ReadLive();
    }

    internal sealed class DiscoverySessionCatalog : ISessionCatalog
    {
        private readonly string _dir;

        internal DiscoverySessionCatalog(string dir) { _dir = dir; }

        internal static string DefaultDir
        {
            get
            {
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMRadar", "Mcp", "sessions");
            }
        }

        /// <summary>Sessions whose process is alive; files of dead processes are skipped (and cleaned).</summary>
        public IList<SessionInfo> ReadLive()
        {
            return SessionStore.ReadAll(_dir, null, true).OrderBy(s => s.Pid).ToList();
        }
    }

    /// <summary>The rules for picking a session. Pure function, unit-tested.</summary>
    internal static class SessionSelector
    {
        /// <summary>Returns the chosen session, or null with a message for the AI in <paramref name="error"/>.</summary>
        internal static SessionInfo Select(IList<SessionInfo> live, int? requestedPid, out string error)
        {
            error = null;
            if (requestedPid.HasValue)
            {
                SessionInfo match = live.FirstOrDefault(s => s.Pid == requestedPid.Value);
                if (match != null) { return match; }
                error = "No live Revit session with pid " + requestedPid.Value + "." + Describe(live);
                return null;
            }

            if (live.Count == 0)
            {
                error = "No Revit session found. Start Revit and press Start in the BIMRadar > MCP panel, then try again.";
                return null;
            }
            if (live.Count == 1) { return live[0]; }

            error = "Several Revit sessions are running; choose one with attach_session (argument pid)." + Describe(live);
            return null;
        }

        internal static string Describe(IList<SessionInfo> live)
        {
            if (live.Count == 0) { return " No Revit session is running."; }
            var sb = new StringBuilder(" Live sessions:");
            foreach (SessionInfo s in live)
            {
                sb.Append("\n- pid ").Append(s.Pid).Append(": Revit ").Append(s.RevitYear)
                  .Append(", document '").Append(string.IsNullOrEmpty(s.ActiveDocTitle) ? "(none)" : s.ActiveDocTitle).Append("'");
            }
            return sb.ToString();
        }
    }
}
