using System;
using System.IO;

namespace BIMRadar.Mcp.Server
{
    /// <summary>Server logging. Implementations must NEVER write to stdout (stdout carries the MCP protocol).</summary>
    internal interface ILog
    {
        void Info(string message);
        void Error(string message);
    }

    /// <summary>Logs to stderr and to %LOCALAPPDATA%\BIMRadar\Mcp\logs\server-yyyyMMdd.log. Never throws.</summary>
    internal sealed class FileStderrLog : ILog
    {
        private readonly object _gate = new object();

        internal static string LogDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMRadar", "Mcp", "logs");
            }
        }

        public void Info(string message) { Write("INFO ", message); }
        public void Error(string message) { Write("ERROR", message); }

        private void Write(string level, string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + level + " " + message;
            lock (_gate)
            {
                try { Console.Error.WriteLine(line); } catch { }
                try
                {
                    Directory.CreateDirectory(LogDir);
                    File.AppendAllText(Path.Combine(LogDir, "server-" + DateTime.Now.ToString("yyyyMMdd") + ".log"), line + Environment.NewLine);
                }
                catch { }
            }
        }
    }
}
