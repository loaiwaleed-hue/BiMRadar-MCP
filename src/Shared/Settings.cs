using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>
    /// The permission gates from settings.json. Everything is off by default (read-only server).
    /// Immutable snapshot: the file is read again at every call, so the user can flip a gate without restarting Revit.
    /// </summary>
    public sealed class McpSettings
    {
        public bool AllowWrites { get; private set; }
        public bool AllowDelete { get; private set; }
        public bool AllowRunCode { get; private set; }
        public bool AllowExportOverwrite { get; private set; }

        /// <summary>Non-null when the file could not be used (bad JSON, wrong value type). All affected gates stay closed.</summary>
        public string Problem { get; private set; }

        public string Path { get; private set; }

        /// <summary>
        /// Optional team routines folder (settings key "teamRoutinesFolder", environment variables such as %USERPROFILE% are expanded).
        /// Null or empty = no team store. Not a gate: it never opens or closes a permission.
        /// </summary>
        public string TeamRoutinesFolder { get; private set; }

        /// <summary>Non-null when "teamRoutinesFolder" was present but unusable (not a string). Only the team store is affected.</summary>
        public string TeamFolderProblem { get; private set; }

        public McpSettings(bool writes, bool delete, bool runCode, bool exportOverwrite, string problem, string path)
            : this(writes, delete, runCode, exportOverwrite, problem, path, null, null)
        {
        }

        public McpSettings(bool writes, bool delete, bool runCode, bool exportOverwrite, string problem, string path,
            string teamRoutinesFolder, string teamFolderProblem)
        {
            TeamRoutinesFolder = string.IsNullOrWhiteSpace(teamRoutinesFolder) ? null : teamRoutinesFolder.Trim();
            TeamFolderProblem = teamFolderProblem;
            AllowWrites = writes;
            AllowDelete = delete;
            AllowRunCode = runCode;
            AllowExportOverwrite = exportOverwrite;
            Problem = problem;
            Path = path;
        }

        public static McpSettings Closed(string problem, string path)
        {
            return new McpSettings(false, false, false, false, problem, path);
        }

        /// <summary>One line per gate for the Status dialog.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("  allowWrites: " + OnOff(AllowWrites));
            sb.AppendLine("  allowDelete: " + OnOff(AllowDelete));
            sb.AppendLine("  allowRunCode: " + OnOff(AllowRunCode));
            sb.AppendLine("  allowExportOverwrite: " + OnOff(AllowExportOverwrite));
            sb.AppendLine("  teamRoutinesFolder: " + (TeamRoutinesFolder ?? "(none)"));
            if (TeamFolderProblem != null) { sb.AppendLine("  PROBLEM: " + TeamFolderProblem); }
            if (Problem != null) { sb.AppendLine("  PROBLEM: " + Problem + " (all gates stay off until fixed)"); }
            return sb.ToString().TrimEnd();
        }

        private static string OnOff(bool b) { return b ? "ON" : "off"; }
    }

    /// <summary>Reads (and, when missing, creates) settings.json.</summary>
    public sealed class SettingsStore
    {
        public static readonly string[] Keys = { "allowWrites", "allowDelete", "allowRunCode", "allowExportOverwrite" };

        private readonly string _path;

        public SettingsStore(string path) { _path = path; }

        public string Path { get { return _path; } }

        /// <summary>%APPDATA%\BIMRadar\Mcp\settings.json</summary>
        public static string DefaultPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(appData, "BIMRadar", "Mcp", "settings.json");
        }

        /// <summary>Never throws. A missing file is created with safe defaults; an unusable file closes every gate.</summary>
        public McpSettings Load()
        {
            try
            {
                if (!File.Exists(_path))
                {
                    WriteDefaults();
                    return McpSettings.Closed(null, _path);
                }

                object parsed;
                try { parsed = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)); }
                catch (JsonParseException ex)
                {
                    return McpSettings.Closed("settings.json is not valid JSON (" + ex.Message + ")", _path);
                }

                var d = parsed as Dictionary<string, object>;
                if (d == null) { return McpSettings.Closed("settings.json must contain a JSON object", _path); }

                var bad = new List<string>();
                bool w = Flag(d, "allowWrites", bad);
                bool del = Flag(d, "allowDelete", bad);
                bool rc = Flag(d, "allowRunCode", bad);
                bool ex2 = Flag(d, "allowExportOverwrite", bad);
                string problem = bad.Count == 0 ? null : "these settings must be true or false: " + string.Join(", ", bad);

                // Optional, backward compatible: a settings file without the key behaves exactly as before.
                string team = null, teamProblem = null;
                object t;
                if (d.TryGetValue("teamRoutinesFolder", out t) && t != null)
                {
                    string ts = t as string;
                    if (ts == null) { teamProblem = "teamRoutinesFolder must be a text (a folder path); the team routines store is ignored"; }
                    else { team = Environment.ExpandEnvironmentVariables(ts); }
                }
                return new McpSettings(w, del, rc, ex2, problem, _path, team, teamProblem);
            }
            catch (Exception ex)
            {
                return McpSettings.Closed("settings.json could not be read (" + ex.GetType().Name + ": " + ex.Message + ")", _path);
            }
        }

        private static bool Flag(Dictionary<string, object> d, string key, List<string> bad)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) { return false; }
            if (v is bool) { return (bool)v; }
            bad.Add(key);
            return false; // anything unclear means closed
        }

        private void WriteDefaults()
        {
            string dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
            const string text =
                "{\n"
                + "  \"_note\": \"BIMRadar MCP permission gates. Set a value to true to allow it. Changes apply on the next tool call, no Revit restart needed.\",\n"
                + "  \"allowWrites\": false,\n"
                + "  \"allowDelete\": false,\n"
                + "  \"allowRunCode\": false,\n"
                + "  \"allowExportOverwrite\": false\n"
                + "}\n";
            File.WriteAllText(_path, text, new UTF8Encoding(false));
        }
    }
}
