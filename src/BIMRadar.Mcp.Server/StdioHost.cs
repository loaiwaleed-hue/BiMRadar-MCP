using System;
using System.IO;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>
    /// The stdio loop: reads newline-delimited JSON-RPC from <c>input</c>, writes ONLY protocol messages to <c>output</c>.
    /// Messages are handled one at a time, in order.
    /// </summary>
    internal static class StdioHost
    {
        internal const int MaxLineChars = 8 * 1024 * 1024;

        internal static void Run(TextReader input, TextWriter output, McpServer server, ILog log)
        {
            var lines = new BoundedLineReader(input, MaxLineChars);
            while (true)
            {
                string line;
                try
                {
                    line = lines.ReadLine();
                }
                catch (LineTooLongException ex)
                {
                    log.Error(ex.Message + " Stopping.");
                    return;
                }
                if (line == null) { log.Info("Input closed; shutting down."); return; }
                if (line.Trim().Length == 0) { continue; }

                foreach (string outLine in server.Handle(line))
                {
                    output.Write(outLine);
                    output.Write('\n');
                }
                output.Flush();
            }
        }
    }
}
