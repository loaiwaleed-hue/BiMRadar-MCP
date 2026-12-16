using System;
using System.Collections.Generic;
using System.IO;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>
    /// The command line used by the Setup wizard and install.ps1:
    /// --register-claude (merge + read-back verification), --unregister-claude, --verify-claude, --ensure-settings.
    /// </summary>
    internal static class ClaudeCli
    {
        internal const string RegisterFlag = "--register-claude";
        internal const string UnregisterFlag = "--unregister-claude";
        internal const string VerifyFlag = "--verify-claude";
        internal const string SettingsFlag = "--ensure-settings";

        internal static bool IsCliCall(string[] args)
        {
            return args != null && args.Length > 0
                && (args[0] == RegisterFlag || args[0] == UnregisterFlag || args[0] == VerifyFlag || args[0] == SettingsFlag);
        }

        /// <summary>Value of "--out &lt;file&gt;" (where Setup wants the report), or null.</summary>
        internal static string OutFile(string[] args)
        {
            for (int i = 1; i + 1 < args.Length; i++) { if (args[i] == "--out") { return args[i + 1]; } }
            return null;
        }

        internal static bool Quiet(string[] args)
        {
            for (int i = 1; i < args.Length; i++) { if (args[i] == "--quiet") { return true; } }
            return false;
        }

        /// <summary>
        /// Exit codes: 0 done (including "already connected" / "nothing to remove"), 1 bad arguments or exe missing,
        /// 2 a config file could not be handled safely, or the read-back check failed (the text says why).
        /// Hidden options for tests and CI: --appdata and --localappdata replace the real folders.
        /// </summary>
        internal static int Run(string[] args, string selfExe, string appData, string localAppData, DateTime now, TextWriter output)
        {
            string mode = args[0];
            bool register = mode == RegisterFlag;
            string exe = selfExe;
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                bool hasValue = i + 1 < args.Length;
                if (a == "--exe" && hasValue) { exe = args[++i]; }
                else if (a == "--appdata" && hasValue) { appData = args[++i]; }
                else if (a == "--localappdata" && hasValue) { localAppData = args[++i]; }
                else if (a == "--out" && hasValue) { i++; }
                else if (a == "--quiet") { }
                else
                {
                    output.WriteLine("Unknown or incomplete option: " + a);
                    output.WriteLine("Usage: BIMRadar.Mcp.Server.exe " + mode + (register || mode == VerifyFlag ? " [--exe <path>]" : "") + " [--out <file>] [--quiet]");
                    return 1;
                }
            }

            if (mode == SettingsFlag) { return EnsureSettings(appData, now, output); }

            int rc = 0;
            if (register || mode == VerifyFlag)
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                {
                    output.WriteLine("Server exe not found: " + exe);
                    return 1;
                }
                exe = Path.GetFullPath(exe);
                List<string> targets = ClaudeConfig.RegisterTargets(appData, localAppData);
                output.WriteLine("Claude config locations checked: " + string.Join("; ", targets.ToArray()));
                foreach (string path in targets)
                {
                    if (register)
                    {
                        ConfigChange c = ClaudeConfig.Register(path, exe, now);
                        output.WriteLine(Describe(c));
                        if (c.Outcome == ConfigOutcome.Failed) { rc = 2; continue; }
                    }
                    // read the file back from disk: never finish silently with a connection that is not there
                    string problem = ClaudeConfig.Verify(path, exe);
                    if (problem == null) { output.WriteLine("VERIFIED " + path + " (bimradar -> " + exe + ")"); }
                    else { output.WriteLine("FAILED to verify " + path + ": " + problem); rc = 2; }
                }
                if (rc == 0)
                {
                    output.WriteLine("Start (or restart) Claude Desktop to load BIMRadar. Closing its window is not enough: quit it from the tray icon.");
                    output.WriteLine("Other MCP clients, for example Claude Code: claude mcp add bimradar -- \"" + exe + "\"");
                }
            }
            else
            {
                List<string> files = ClaudeConfig.ExistingFiles(appData, localAppData);
                if (files.Count == 0) { output.WriteLine("No Claude Desktop config file found; nothing to remove."); }
                foreach (string path in files)
                {
                    ConfigChange c = ClaudeConfig.Unregister(path, now);
                    output.WriteLine(Describe(c));
                    if (c.Outcome == ConfigOutcome.Failed) { rc = 2; }
                }
            }
            return rc;
        }

        /// <summary>Repair of settings.json: created with every switch on when missing; an unusable file is kept as a copy and replaced.</summary>
        private static int EnsureSettings(string appData, DateTime now, TextWriter output)
        {
            string path = Path.Combine(appData, "BIMRadar", "Mcp", "settings.json");
            string note;
            bool ok = new SettingsStore(path).EnsureFile(now, out note);
            output.WriteLine((ok ? "settings: " : "FAILED settings: ") + note);
            return ok ? 0 : 2;
        }

        private static string Describe(ConfigChange c)
        {
            switch (c.Outcome)
            {
                case ConfigOutcome.Failed: return "FAILED " + c.Path + ": " + c.Message;
                default: return c.Message;
            }
        }
    }
}
