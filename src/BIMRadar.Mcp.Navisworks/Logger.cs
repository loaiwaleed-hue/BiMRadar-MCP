using System;
using System.Diagnostics;
using System.IO;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>Tiny append-only file logger. Never throws: logging must not break Navisworks start-up.</summary>
    internal static class Logger
    {
        private static readonly object Gate = new object();

        /// <summary>%LOCALAPPDATA%\BIMRadar\Mcp</summary>
        internal static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMRadar", "Mcp");
            }
        }

        /// <summary>%LOCALAPPDATA%\BIMRadar\Mcp\logs</summary>
        internal static string LogDir
        {
            get { return Path.Combine(DataDir, "logs"); }
        }

        internal static string CurrentLogFile
        {
            get { return Path.Combine(LogDir, "mcp-nw-" + DateTime.Now.ToString("yyyyMMdd") + ".log"); }
        }

        internal static void Info(string route, string message)
        {
            Write("INFO ", route, message);
        }

        internal static void Error(string route, string message)
        {
            Write("ERROR", route, message);
        }

        private static void Write(string level, string route, string message)
        {
            try
            {
                string line = string.Format(
                    "{0:yyyy-MM-dd HH:mm:ss.fff} {1} pid={2} route={3} {4}",
                    DateTime.Now, level, Process.GetCurrentProcess().Id, route ?? "-", message);
                lock (Gate)
                {
                    Directory.CreateDirectory(LogDir);
                    File.AppendAllText(CurrentLogFile, line + Environment.NewLine);
                }
            }
            catch
            {
                // Logging is best effort.
            }
        }
    }
}
