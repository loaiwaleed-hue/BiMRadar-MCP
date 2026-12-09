using System;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Server
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // stdout is the MCP protocol channel: take it for ourselves and point Console.Out at stderr so that
            // no stray Console.WriteLine can ever corrupt the protocol.
            Stream stdout = Console.OpenStandardOutput();
            Console.SetOut(Console.Error);

            var utf8 = new UTF8Encoding(false);
            var input = new StreamReader(Console.OpenStandardInput(), utf8, false, 65536);
            var output = new StreamWriter(stdout, utf8, 65536) { AutoFlush = false, NewLine = "\n" };

            ILog log = new FileStderrLog();
            string version = typeof(Program).Assembly.GetName().Version.ToString(3);
            log.Info("BIMRadar MCP server " + version + " started (stdio).");

            var client = new RevitClient(new DiscoverySessionCatalog(DiscoverySessionCatalog.DefaultDir), new PipeLinkFactory(), log);
            var server = new McpServer(client, version, log);
            try
            {
                StdioHost.Run(input, output, server, log);
            }
            catch (Exception ex)
            {
                log.Error("Fatal: " + ex);
                return 1;
            }
            finally
            {
                client.Close();
            }
            return 0;
        }
    }
}
