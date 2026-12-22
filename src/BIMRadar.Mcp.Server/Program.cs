using System;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // Setup / install.ps1 call the exe with --register-claude or --unregister-claude: edit Claude Desktop's
            // config and exit. This must happen before stdout is taken over for the MCP protocol.
            if (ClaudeCli.IsCliCall(args)) { return RunClaudeCli(args); }
            if (NavisworksRetarget.IsCliCall(args)) { return NavisworksRetarget.Run(args, Console.Out); }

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

            var catalog = new DiscoverySessionCatalog(DiscoverySessionCatalog.DefaultDir);
            var revit = new HostClient(catalog, new PipeLinkFactory(), log);
            var navisworks = new HostClient(catalog, new PipeLinkFactory(), log, null, AppProfile.Navisworks);
            var server = new McpServer(revit, navisworks, version, log);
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
                revit.Close();
                navisworks.Close();
            }
            return 0;
        }

        private static int RunClaudeCli(string[] args)
        {
            var text = new StringWriter();
            int rc;
            try
            {
                rc = ClaudeCli.Run(args, Environment.ProcessPath,
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    DateTime.Now, text);
            }
            catch (Exception ex)
            {
                text.WriteLine("Unexpected error: " + ex.Message);
                rc = 1;
            }
            string outFile = ClaudeCli.OutFile(args);
            if (outFile != null)
            {
                try { File.WriteAllText(outFile, text.ToString(), new UTF8Encoding(false)); } catch (Exception) { }
            }
            if (!ClaudeCli.Quiet(args)) { Console.Out.Write(text.ToString()); }
            try
            {
                Directory.CreateDirectory(FileStderrLog.LogDir);
                File.AppendAllText(Path.Combine(FileStderrLog.LogDir, "server-" + DateTime.Now.ToString("yyyyMMdd") + ".log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " INFO  " + args[0] + " (exit " + rc + ")" + Environment.NewLine + text);
            }
            catch (Exception) { }
            return rc;
        }
    }
}
