using System;
using System.Collections.Generic;
using System.IO;

namespace BIMRadar.Mcp.Shared
{
    internal enum HealAction { Nothing, Register, LeaveAlone }

    internal sealed class HealReport
    {
        internal readonly List<string> Lines = new List<string>();
        /// <summary>True when at least one config file was written.</summary>
        internal bool Changed;
        /// <summary>True when something needed fixing and could not be fixed (a line says why).</summary>
        internal bool Failed;
    }

    /// <summary>
    /// Start-up self-heal of the Claude connection. The Revit add-in runs this on a background thread after Revit has started:
    /// when Claude Desktop is present but its config has no bimradar entry (a Claude update, reset or rewrite dropped it) or the entry
    /// points to a server exe that no longer exists, the entry is added or fixed with the SAME merge code the Setup uses
    /// (<see cref="ClaudeConfig.Register"/>: other servers kept, backup, JSON re-check, atomic replace). It never writes when nothing is wrong,
    /// never touches a file it cannot parse, and never creates files on a PC without Claude.
    /// </summary>
    internal static class ClaudeSelfHeal
    {
        internal const string ServerExeName = "BIMRadar.Mcp.Server.exe";

        /// <summary>The decision for one config file. Pure, so it is unit tested.</summary>
        internal static HealAction Decide(EntryState state)
        {
            switch (state)
            {
                case EntryState.NoEntry:
                case EntryState.BrokenCommand:
                case EntryState.FileMissing: return HealAction.Register;
                case EntryState.Unreadable: return HealAction.LeaveAlone;
                default: return HealAction.Nothing;
            }
        }

        /// <summary>
        /// The installed server exe: the one Setup recorded (when it still exists), else the plain server folder, else the newest versioned folder.
        /// Null when the server is not installed.
        /// </summary>
        internal static string FindServerExe(string dataDir, string recordedExe)
        {
            if (!string.IsNullOrEmpty(recordedExe) && File.Exists(recordedExe)) { return recordedExe; }
            string root = Path.Combine(dataDir, "server");
            string plain = Path.Combine(root, ServerExeName);
            if (File.Exists(plain)) { return plain; }
            string best = null;
            DateTime bestTime = DateTime.MinValue;
            try
            {
                if (Directory.Exists(root))
                {
                    foreach (string dir in Directory.GetDirectories(root, "v*"))
                    {
                        string exe = Path.Combine(dir, ServerExeName);
                        if (!File.Exists(exe)) { continue; }
                        DateTime t = File.GetLastWriteTimeUtc(exe);
                        if (best == null || t > bestTime) { best = exe; bestTime = t; }
                    }
                }
            }
            catch (Exception) { }
            return best;
        }

        internal static HealReport Run(string appData, string localAppData, string dataDir, string recordedExe, DateTime now)
        {
            var report = new HealReport();
            string exe = FindServerExe(dataDir, recordedExe);
            if (exe == null)
            {
                report.Lines.Add("Claude connection check skipped: the BIMRadar server exe is not installed under " + dataDir + ".");
                return report;
            }
            List<string> targets = ClaudeConfig.PresentTargets(appData, localAppData);
            if (targets.Count == 0)
            {
                report.Lines.Add("Claude connection check: Claude Desktop was not found, nothing to do.");
                return report;
            }
            foreach (string path in targets)
            {
                EntryState state = ClaudeConfig.Inspect(path);
                HealAction action = Decide(state);
                if (action == HealAction.Nothing) { report.Lines.Add("Claude connection OK (" + path + ")."); continue; }
                if (action == HealAction.LeaveAlone)
                {
                    report.Lines.Add("Claude config left untouched (cannot be read safely): " + path);
                    continue;
                }
                ConfigChange c = ClaudeConfig.Register(path, exe, now);
                string problem = c.Outcome == ConfigOutcome.Failed ? c.Message : ClaudeConfig.Verify(path, exe);
                if (problem != null)
                {
                    report.Failed = true;
                    report.Lines.Add("Claude connection repair FAILED (" + state + ") in " + path + ": " + problem);
                    continue;
                }
                report.Changed |= c.Outcome == ConfigOutcome.Added || c.Outcome == ConfigOutcome.Updated;
                report.Lines.Add("Claude connection repaired (" + state + " -> " + c.Outcome + "): " + c.Message
                    + ". Restart Claude Desktop to load BIMRadar.");
            }
            return report;
        }
    }
}
