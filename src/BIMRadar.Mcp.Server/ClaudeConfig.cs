using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    internal enum ConfigOutcome
    {
        /// <summary>The bimradar entry was added (file created or entry new).</summary>
        Added,
        /// <summary>The entry existed with another command; it was updated in place.</summary>
        Updated,
        /// <summary>Nothing to do: the entry is already exactly as wanted. File and backups untouched.</summary>
        Unchanged,
        /// <summary>The bimradar entry was removed (other entries kept).</summary>
        Removed,
        /// <summary>Unregister: no file or no bimradar entry, nothing changed.</summary>
        NotPresent,
        /// <summary>The file was left untouched because it could not be handled safely.</summary>
        Failed
    }

    internal sealed class ConfigChange
    {
        internal string Path;
        internal ConfigOutcome Outcome;
        internal string BackupPath;
        internal string Message;
    }

    /// <summary>
    /// Reads and edits Claude Desktop's claude_desktop_config.json. Only mcpServers.bimradar is ever touched:
    /// every other key, server and unknown field is kept, in the same order. Writes go through a temp file in the
    /// same folder that is replaced atomically, after a timestamped backup and after the new text has been parsed
    /// again and compared with the original.
    /// </summary>
    internal static class ClaudeConfig
    {
        internal const string ServerKey = "bimradar";
        internal const string FileName = "claude_desktop_config.json";

        // ------------------------------------------------------------------ locations

        /// <summary>The classic (installer) location: %APPDATA%\Claude\claude_desktop_config.json.</summary>
        internal static string ClassicPath(string appData)
        {
            return Path.Combine(appData, "Claude", FileName);
        }

        /// <summary>Store (MSIX) locations: %LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\claude_desktop_config.json.</summary>
        internal static List<string> MsixPaths(string localAppData)
        {
            var result = new List<string>();
            string packages = Path.Combine(localAppData, "Packages");
            string[] dirs;
            try { dirs = Directory.Exists(packages) ? Directory.GetDirectories(packages, "Claude_*") : new string[0]; }
            catch (Exception) { dirs = new string[0]; }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string d in dirs)
            {
                result.Add(Path.Combine(d, "LocalCache", "Roaming", "Claude", FileName));
            }
            return result;
        }

        /// <summary>
        /// Config files to write when connecting. Every location where Claude Desktop has a config file or a data folder
        /// (so a Store install that never wrote its file yet is covered too). When Claude Desktop is not found at all,
        /// the classic path is used so the file exists once Claude is installed.
        /// </summary>
        internal static List<string> RegisterTargets(string appData, string localAppData)
        {
            var targets = new List<string>();
            string classic = ClassicPath(appData);
            if (File.Exists(classic) || Directory.Exists(Path.GetDirectoryName(classic))) { targets.Add(classic); }
            foreach (string p in MsixPaths(localAppData))
            {
                string claudeDir = Path.GetDirectoryName(p);
                string packageDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(claudeDir)));
                if (File.Exists(p) || Directory.Exists(claudeDir) || Directory.Exists(packageDir)) { targets.Add(p); }
            }
            if (targets.Count == 0) { targets.Add(classic); }
            return targets;
        }

        /// <summary>Config files that exist (for disconnecting).</summary>
        internal static List<string> ExistingFiles(string appData, string localAppData)
        {
            var found = new List<string>();
            string classic = ClassicPath(appData);
            if (File.Exists(classic)) { found.Add(classic); }
            foreach (string p in MsixPaths(localAppData))
            {
                if (File.Exists(p)) { found.Add(p); }
            }
            return found;
        }

        // ------------------------------------------------------------------ register

        internal static ConfigChange Register(string path, string serverExe, DateTime now)
        {
            var change = new ConfigChange { Path = path };
            try
            {
                Dictionary<string, object> root;
                string original = null;
                bool existed = File.Exists(path);
                if (existed)
                {
                    string text = File.ReadAllText(path, Encoding.UTF8);
                    if (text.Trim().Length == 0)
                    {
                        root = new Dictionary<string, object>(StringComparer.Ordinal);
                    }
                    else
                    {
                        root = ParseRoot(text, change);
                        if (root == null) { return change; }
                    }
                    original = Json.Serialize(root);
                }
                else
                {
                    root = new Dictionary<string, object>(StringComparer.Ordinal);
                }

                var beforeKeys = new List<string>(root.Keys);
                var beforeValues = Snapshot(root);

                object serversObj;
                Dictionary<string, object> servers;
                if (root.TryGetValue("mcpServers", out serversObj) && serversObj != null)
                {
                    servers = serversObj as Dictionary<string, object>;
                    if (servers == null) { return Fail(change, "\"mcpServers\" is not a JSON object, so nothing was changed."); }
                }
                else
                {
                    servers = new Dictionary<string, object>(StringComparer.Ordinal);
                    root["mcpServers"] = servers;
                }

                object entryObj;
                bool hadEntry = servers.TryGetValue(ServerKey, out entryObj) && entryObj != null;
                var entry = entryObj as Dictionary<string, object>;
                if (entry == null)
                {
                    entry = new Dictionary<string, object>(StringComparer.Ordinal);
                }
                entry["command"] = serverExe;
                if (!entry.ContainsKey("args")) { entry["args"] = new List<object>(); }
                servers[ServerKey] = entry;

                if (existed && original != null && Json.Serialize(root) == original)
                {
                    change.Outcome = ConfigOutcome.Unchanged;
                    change.Message = "already connected (" + path + ")";
                    return change;
                }

                string output = PrettyJson.Format(root) + "\n";
                string problem = VerifyRegistered(output, beforeKeys, beforeValues, serverExe);
                if (problem != null) { return Fail(change, "internal check failed (" + problem + "); nothing was changed."); }

                if (existed && new FileInfo(path).Length > 0) { change.BackupPath = Backup(path, now); }
                WriteAtomic(path, output);
                change.Outcome = hadEntry ? ConfigOutcome.Updated : ConfigOutcome.Added;
                change.Message = (hadEntry ? "updated" : "added") + " bimradar in " + path
                    + (change.BackupPath != null ? " (backup: " + change.BackupPath + ")" : "");
                return change;
            }
            catch (Exception ex)
            {
                return Fail(change, ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ unregister

        internal static ConfigChange Unregister(string path, DateTime now)
        {
            var change = new ConfigChange { Path = path };
            try
            {
                if (!File.Exists(path))
                {
                    change.Outcome = ConfigOutcome.NotPresent;
                    change.Message = "no config file at " + path;
                    return change;
                }
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (text.Trim().Length == 0)
                {
                    change.Outcome = ConfigOutcome.NotPresent;
                    change.Message = "empty config file, nothing to remove (" + path + ")";
                    return change;
                }
                Dictionary<string, object> root = ParseRoot(text, change);
                if (root == null) { return change; }

                object serversObj;
                var servers = root.TryGetValue("mcpServers", out serversObj) ? serversObj as Dictionary<string, object> : null;
                if (servers == null || !servers.ContainsKey(ServerKey))
                {
                    change.Outcome = ConfigOutcome.NotPresent;
                    change.Message = "no bimradar entry in " + path;
                    return change;
                }

                var beforeKeys = new List<string>(root.Keys);
                var beforeValues = Snapshot(root);
                servers.Remove(ServerKey);

                string output = PrettyJson.Format(root) + "\n";
                string problem = VerifyRemoved(output, beforeKeys, beforeValues);
                if (problem != null) { return Fail(change, "internal check failed (" + problem + "); nothing was changed."); }

                change.BackupPath = Backup(path, now);
                WriteAtomic(path, output);
                change.Outcome = ConfigOutcome.Removed;
                change.Message = "removed bimradar from " + path + " (backup: " + change.BackupPath + ")";
                return change;
            }
            catch (Exception ex)
            {
                return Fail(change, ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static ConfigChange Fail(ConfigChange change, string message)
        {
            change.Outcome = ConfigOutcome.Failed;
            change.Message = message;
            return change;
        }

        private static Dictionary<string, object> ParseRoot(string text, ConfigChange change)
        {
            object parsed;
            try { parsed = Json.Parse(text); }
            catch (JsonParseException ex)
            {
                Fail(change, "the file is not valid JSON (" + ex.Message + "). It was not changed; fix or rename it and run again.");
                return null;
            }
            var root = parsed as Dictionary<string, object>;
            if (root == null)
            {
                Fail(change, "the file does not contain a JSON object. It was not changed.");
                return null;
            }
            return root;
        }

        /// <summary>Serialized copy of every top-level value and every server, taken before editing.</summary>
        private static Dictionary<string, string> Snapshot(Dictionary<string, object> root)
        {
            var snap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in root)
            {
                if (kv.Key == "mcpServers")
                {
                    var servers = kv.Value as Dictionary<string, object>;
                    if (servers != null)
                    {
                        foreach (var s in servers)
                        {
                            if (s.Key != ServerKey) { snap["mcpServers/" + s.Key] = Json.Serialize(s.Value); }
                        }
                    }
                }
                else
                {
                    snap[kv.Key] = Json.Serialize(kv.Value);
                }
            }
            return snap;
        }

        private static string VerifyRegistered(string output, List<string> beforeKeys, Dictionary<string, string> before, string serverExe)
        {
            var root = TryParse(output);
            if (root == null) { return "result is not valid JSON"; }
            string problem = CheckKept(root, beforeKeys, before);
            if (problem != null) { return problem; }
            object so;
            var servers = root.TryGetValue("mcpServers", out so) ? so as Dictionary<string, object> : null;
            object eo;
            var entry = servers != null && servers.TryGetValue(ServerKey, out eo) ? eo as Dictionary<string, object> : null;
            object cmd;
            if (entry == null || !entry.TryGetValue("command", out cmd) || !string.Equals(cmd as string, serverExe, StringComparison.Ordinal))
            {
                return "bimradar command missing in result";
            }
            return null;
        }

        private static string VerifyRemoved(string output, List<string> beforeKeys, Dictionary<string, string> before)
        {
            var root = TryParse(output);
            if (root == null) { return "result is not valid JSON"; }
            string problem = CheckKept(root, beforeKeys, before);
            if (problem != null) { return problem; }
            object so;
            var servers = root.TryGetValue("mcpServers", out so) ? so as Dictionary<string, object> : null;
            if (servers == null || servers.ContainsKey(ServerKey)) { return "bimradar still present in result"; }
            return null;
        }

        /// <summary>Everything that was there before (except bimradar) is still there, equal, and in the same order.</summary>
        private static string CheckKept(Dictionary<string, object> root, List<string> beforeKeys, Dictionary<string, string> before)
        {
            var after = Snapshot(root);
            foreach (var kv in before)
            {
                string now;
                if (!after.TryGetValue(kv.Key, out now)) { return "lost " + kv.Key; }
                if (now != kv.Value) { return "changed " + kv.Key; }
            }
            int pos = 0;
            foreach (string key in root.Keys)
            {
                if (pos < beforeKeys.Count && key == beforeKeys[pos]) { pos++; }
            }
            if (pos != beforeKeys.Count) { return "top-level order changed"; }
            return null;
        }

        private static Dictionary<string, object> TryParse(string text)
        {
            try { return Json.Parse(text) as Dictionary<string, object>; }
            catch (JsonParseException) { return null; }
        }

        private static string Backup(string path, DateTime now)
        {
            string stamp = now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            string backup = path + ".bak-" + stamp;
            for (int i = 2; File.Exists(backup); i++) { backup = path + ".bak-" + stamp + "-" + i; }
            File.Copy(path, backup, false);
            return backup;
        }

        /// <summary>Temp file in the same folder, then an atomic replace (or move, when the file is new).</summary>
        private static void WriteAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, FileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(path)) { File.Replace(tmp, path, null); }
                else { File.Move(tmp, path); }
            }
            finally
            {
                try { if (File.Exists(tmp)) { File.Delete(tmp); } } catch (Exception) { }
            }
        }
    }

    /// <summary>The --register-claude / --unregister-claude command line (used by the Setup wizard and install.ps1).</summary>
    internal static class ClaudeCli
    {
        internal const string RegisterFlag = "--register-claude";
        internal const string UnregisterFlag = "--unregister-claude";

        internal static bool IsCliCall(string[] args)
        {
            return args != null && args.Length > 0 && (args[0] == RegisterFlag || args[0] == UnregisterFlag);
        }

        /// <summary>
        /// Exit codes: 0 done (including "already connected" / "nothing to remove"), 1 bad arguments or exe missing,
        /// 2 at least one config file could not be handled safely and was left untouched.
        /// Hidden options for tests and CI: --appdata and --localappdata replace the real folders.
        /// </summary>
        internal static int Run(string[] args, string selfExe, string appData, string localAppData, DateTime now, TextWriter output)
        {
            bool register = args[0] == RegisterFlag;
            string exe = selfExe;
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                bool hasValue = i + 1 < args.Length;
                if (a == "--exe" && hasValue) { exe = args[++i]; }
                else if (a == "--appdata" && hasValue) { appData = args[++i]; }
                else if (a == "--localappdata" && hasValue) { localAppData = args[++i]; }
                else
                {
                    output.WriteLine("Unknown or incomplete option: " + a);
                    output.WriteLine("Usage: BIMRadar.Mcp.Server.exe " + (register ? RegisterFlag : UnregisterFlag) + (register ? " [--exe <path>]" : ""));
                    return 1;
                }
            }

            int rc = 0;
            if (register)
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                {
                    output.WriteLine("Server exe not found: " + exe);
                    return 1;
                }
                exe = Path.GetFullPath(exe);
                foreach (string path in ClaudeConfig.RegisterTargets(appData, localAppData))
                {
                    ConfigChange c = ClaudeConfig.Register(path, exe, now);
                    output.WriteLine(Describe(c));
                    if (c.Outcome == ConfigOutcome.Failed) { rc = 2; }
                }
                output.WriteLine("Restart Claude Desktop (quit it fully from the tray, then start it) to load BIMRadar.");
                output.WriteLine("Other MCP clients, for example Claude Code: claude mcp add bimradar -- \"" + exe + "\"");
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
