using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The Windows side of "Show in Revit": the real client, the process checks and the window.</summary>
    internal static class RevitLink
    {
        private const int Restore = 9; // SW_RESTORE

        private sealed class Log : ILog
        {
            public void Info(string message) { Logger.Info("nw", "Show in Revit: " + message); }
            public void Error(string message) { Logger.Error("nw", "Show in Revit: " + message); }
        }

        internal static ShowInRevit Finder()
        {
            var client = new HostClient(new DiscoverySessionCatalog(DiscoverySessionCatalog.DefaultDir),
                new PipeLinkFactory(ShowInRevit.ResponseTimeoutMs), new Log());
            return new ShowInRevit(client, Environment.UserName, IsRunning);
        }

        private static bool IsRunning()
        {
            Process[] processes = Process.GetProcessesByName("Revit");
            foreach (Process p in processes) { p.Dispose(); }
            return processes.Length > 0;
        }

        /// <summary>False when Windows did not let the window come forward.</summary>
        internal static bool BringToFront(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    IntPtr window = p.MainWindowHandle;
                    if (window == IntPtr.Zero) { return false; }
                    if (IsIconic(window)) { ShowWindowAsync(window, Restore); }
                    return SetForegroundWindow(window);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("nw", "Bringing Revit to the front failed: " + ex.Message);
                return false;
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindowAsync(IntPtr window, int command);
    }
}
