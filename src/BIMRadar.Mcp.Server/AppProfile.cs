using System;
using System.Diagnostics;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>What differs between the host applications the server talks to: names, hints and the process check.</summary>
    internal sealed class AppProfile
    {
        /// <summary>Value of the "app" field in discovery files.</summary>
        internal string Id { get; private set; }
        /// <summary>Name used in messages.</summary>
        internal string Name { get; private set; }
        /// <summary>How to start the listener, completing "... then try again".</summary>
        internal string StartHint { get; private set; }
        internal string StoppedHint { get; private set; }
        private string _processName;

        internal static readonly AppProfile Revit = new AppProfile
        {
            Id = SessionInfo.RevitApp,
            Name = "Revit",
            StartHint = "press Start in the BIMRadar > MCP panel",
            StoppedHint = "press Start on the BIMRadar MCP button in Revit",
            _processName = "Revit"
        };

        internal static readonly AppProfile Navisworks = new AppProfile
        {
            Id = SessionInfo.NavisworksApp,
            Name = "Navisworks",
            StartHint = "run 'BIMRadar MCP Start' on the Tool Add-ins tab",
            StoppedHint = "run 'BIMRadar MCP Start' on the Tool Add-ins tab in Navisworks",
            _processName = "Roamer" // Navisworks Manage and Simulate both run as Roamer.exe
        };

        internal static AppProfile For(string appId)
        {
            if (appId == Revit.Id) { return Revit; }
            if (appId == Navisworks.Id) { return Navisworks; }
            return null;
        }

        /// <summary>True when the pid is a live process whose name contains this application's process name.</summary>
        internal bool IsRunning(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !p.HasExited && p.ProcessName.IndexOf(_processName, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }
    }
}
