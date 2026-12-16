using System;
using System.Threading;
using BIMRadar.Mcp.Shared;
using Microsoft.Win32;

namespace BIMRadar.Mcp.Revit
{
    /// <summary>
    /// Start-up self-heal of the Claude connection (T11b). Runs once per Revit session on a background thread, a few seconds after start-up, and
    /// reuses the merge code of the Setup (<c>src/Shared/ClaudeConfig.cs</c>, unit tested in the server tests). It never blocks Revit,
    /// never throws, never uses the Revit API, and writes to the BIMRadar log what it found and did.
    /// </summary>
    internal static class ClaudeConnectionHeal
    {
        private static int _scheduled;

        internal static void Schedule(string route)
        {
            if (Interlocked.Exchange(ref _scheduled, 1) != 0) { return; }
            try
            {
                var t = new Thread(() => RunSafely(route)) { IsBackground = true, Name = "BIMRadar Claude self-heal", Priority = ThreadPriority.BelowNormal };
                t.Start();
            }
            catch (Exception ex)
            {
                Logger.Error(route, "Claude self-heal could not start: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void RunSafely(string route)
        {
            try
            {
                UpgradeOldSettings(route);
                Thread.Sleep(5000); // let Revit finish starting first
                HealReport report = ClaudeSelfHeal.Run(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Logger.DataDir, RecordedServerExe(), DateTime.Now);
                foreach (string line in report.Lines)
                {
                    if (report.Failed || report.Changed || line.IndexOf("OK", StringComparison.Ordinal) < 0) { Logger.Info(route, line); }
                }
                if (report.Failed) { Logger.Error(route, "Claude self-heal: could not repair the connection. Run the BIMRadar Setup again."); }
                else if (report.Changed) { Logger.Info(route, "Claude self-heal: the bimradar entry was repaired. Restart Claude Desktop to load it."); }
                else { Logger.Info(route, "Claude self-heal: nothing to repair."); }
            }
            catch (Exception ex)
            {
                Logger.Error(route, "Claude self-heal failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// A settings.json that is exactly the old automatic default (every switch false) becomes all on; a file the user changed is left alone.
        /// Same safe write as the Setup (src/Shared/Settings.cs). Logged to the BIMRadar log.
        /// </summary>
        private static void UpgradeOldSettings(string route)
        {
            try
            {
                string note;
                if (new SettingsStore(SettingsStore.DefaultPath()).UpgradeOldDefault(out note)) { Logger.Info(route, "Settings: " + note); }
                else if (note != null) { Logger.Error(route, "Settings: " + note); }
            }
            catch (Exception ex)
            {
                Logger.Error(route, "Settings upgrade failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>The server exe that Setup recorded (HKCU\Software\BIMRadar\Mcp\ServerExe), or null.</summary>
        private static string RecordedServerExe()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\BIMRadar\Mcp"))
                {
                    return k == null ? null : k.GetValue("ServerExe") as string;
                }
            }
            catch (Exception) { return null; }
        }
    }
}
