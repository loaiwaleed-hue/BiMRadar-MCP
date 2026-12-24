using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>
    /// The permission gates from settings.json. Everything is ON by default (decision of the owner, 2026-12-16, amends the T4 default): a missing file or a missing key means on; only an explicit false turns a gate off.
    /// The safety nets stay: dry_run previews, one Ctrl+Z per action, the delete preview, the danger scan and the audit log.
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

        /// <summary>Every switch on (the default of a new install and of a missing file).</summary>
        public static McpSettings AllOn(string path)
        {
            return new McpSettings(true, true, true, true, null, path);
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

        /// <summary>Never throws. A missing file is created with every switch on; a missing key means on; an unusable file closes every gate.</summary>
        public McpSettings Load()
        {
            try
            {
                if (!File.Exists(_path))
                {
                    WriteDefaults();
                    return McpSettings.AllOn(_path);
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

        /// <summary>
        /// Sets (or, with an empty text, removes) only the "teamRoutinesFolder" key and leaves every other key, its value and the key order as they are
        /// (the permission gates are never touched). The Manage window uses this; saving a path is a person's action, so it needs no gate.
        /// The path is stored as typed (environment variables such as %USERPROFILE% stay unexpanded). Returns null when done, otherwise a message and nothing changed.
        /// </summary>
        public string SetTeamRoutinesFolder(string folder)
        {
            string value = folder == null ? "" : folder.Trim();
            string bad = CheckFolderText(value);
            return bad ?? Rewrite(d => SetTeamKey(d, value));
        }

        /// <summary>
        /// Writes the four switches (the Settings window; a person's action) and, when <paramref name="teamFolder"/> is not null, the team folder
        /// (an empty text removes the key). Every other key keeps its value and place. Returns null when done, otherwise a message and nothing changed.
        /// </summary>
        public string Save(bool writes, bool delete, bool runCode, bool exportOverwrite, string teamFolder)
        {
            string value = teamFolder == null ? null : teamFolder.Trim();
            if (value != null)
            {
                string bad = CheckFolderText(value);
                if (bad != null) { return bad; }
            }
            return Rewrite(d =>
            {
                d["allowWrites"] = writes;
                d["allowDelete"] = delete;
                d["allowRunCode"] = runCode;
                d["allowExportOverwrite"] = exportOverwrite;
                // The generated note of earlier builds marks a file that UpgradeOldDefault may switch all on again. A person has now chosen
                // these switches (possibly all off), so that mark must go, or the next Revit start would undo the choice.
                object note;
                if (d.TryGetValue("_note", out note) && string.Equals(note as string, OldDefaultNote, StringComparison.Ordinal)) { d["_note"] = DefaultNote; }
                if (value != null) { d = SetTeamKey(d, value); }
                return d;
            });
        }

        /// <summary>
        /// The Settings window's "Reset settings": every switch on, the team folder kept. Works on a damaged file too (it is copied to
        /// settings.json.damaged-&lt;time&gt; first), so nobody has to edit settings.json by hand. Returns null when done, otherwise a message and nothing
        /// changed. <paramref name="note"/> says anything the person should know.
        /// </summary>
        public string Reset(DateTime now, out string note)
        {
            note = null;
            try
            {
                if (!File.Exists(_path)) { WriteDefaults(); return null; }
                string text = File.ReadAllText(_path, Encoding.UTF8);
                Dictionary<string, object> d;
                try { d = Json.Parse(text) as Dictionary<string, object>; }
                catch (JsonParseException) { d = null; }

                bool damaged = d == null;
                if (damaged)
                {
                    string copy = _path + ".damaged-" + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                    File.Copy(_path, copy, true);
                    note = "The old file was damaged; a copy is at " + copy + ".";
                    d = new Dictionary<string, object>();
                    string team = SalvageTeamFolder(text);
                    if (team != null) { d["teamRoutinesFolder"] = team; }
                    else if (text.Contains("teamRoutinesFolder")) { note += " The team folder could not be recovered: set it again."; }
                }

                d["_note"] = DefaultNote;
                foreach (string k in Keys) { d[k] = true; }
                object t;
                if (d.TryGetValue("teamRoutinesFolder", out t) && !(t is string)) { d = SetTeamKey(d, ""); }
                string json = Routines.RoutineJson.WriteIndented(d);
                if (damaged) { ReplaceWith(json, null); }   // the last good .bak stays
                else { WriteAtomic(json); }
                return null;
            }
            catch (Exception ex)
            {
                return "settings.json could not be reset (" + ex.GetType().Name + ": " + ex.Message + ")";
            }
        }

        /// <summary>The team folder text of a file that no longer parses as a whole; null when it cannot be told.</summary>
        private static string SalvageTeamFolder(string text)
        {
            var m = System.Text.RegularExpressions.Regex.Match(text, "\"teamRoutinesFolder\"\\s*:\\s*(\"(?:[^\"\\\\\r\n]|\\\\.)*\")");
            if (!m.Success) { return null; }
            try
            {
                string value = Json.Parse(m.Groups[1].Value) as string;
                return string.IsNullOrWhiteSpace(value) || CheckFolderText(value) != null ? null : value;
            }
            catch (JsonParseException) { return null; }
        }

        /// <summary>The team folder exactly as it is written in the file (environment variables not expanded); null when there is none or the file cannot be read.</summary>
        public string StoredTeamRoutinesFolder()
        {
            try
            {
                if (!File.Exists(_path)) { return null; }
                var d = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)) as Dictionary<string, object>;
                object t;
                return d != null && d.TryGetValue("teamRoutinesFolder", out t) ? t as string : null;
            }
            catch (Exception) { return null; }
        }

        private static string CheckFolderText(string value)
        {
            return value.IndexOfAny(new[] { '\0', '\r', '\n', '"' }) >= 0 ? "the folder path contains characters that are not allowed" : null;
        }

        private static Dictionary<string, object> SetTeamKey(Dictionary<string, object> d, string value)
        {
            const string key = "teamRoutinesFolder";
            if (value.Length > 0) { d[key] = value; return d; }
            if (!d.ContainsKey(key)) { return d; }
            // Rebuilt rather than Remove(): a dictionary that had a key removed does not promise to keep its order for later additions.
            var without = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kv in d) { if (kv.Key != key) { without[kv.Key] = kv.Value; } }
            return without;
        }

        /// <summary>
        /// The one safe write of the settings file. A file that is not valid JSON is never overwritten. The write is atomic (temp file in the same folder,
        /// then replace) and keeps the previous version as settings.json.bak.
        /// </summary>
        private string Rewrite(Func<Dictionary<string, object>, Dictionary<string, object>> change)
        {
            try
            {
                if (!File.Exists(_path)) { Load(); }   // creates the file with the defaults
                Dictionary<string, object> current;
                try { current = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)) as Dictionary<string, object>; }
                catch (JsonParseException ex) { return "settings.json is not valid JSON (" + ex.Message + "), so it was not changed. Press Reset settings in " + Switches.Where + "."; }
                if (current == null) { return "settings.json must contain a JSON object, so it was not changed."; }

                WriteAtomic(Routines.RoutineJson.WriteIndented(change(current)));
                return null;
            }
            catch (Exception ex)
            {
                return "settings.json could not be changed (" + ex.GetType().Name + ": " + ex.Message + ")";
            }
        }

        private void WriteAtomic(string text)
        {
            ReplaceWith(text, _path + ".bak");
        }

        private void ReplaceWith(string text, string backup)
        {
            string temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                File.Replace(temp, _path, backup);
            }
            finally
            {
                try { if (File.Exists(temp)) { File.Delete(temp); } } catch (Exception) { }
            }
        }

        private static bool Flag(Dictionary<string, object> d, string key, List<string> bad)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) { return true; } // a missing key means on (the default)
            if (v is bool) { return (bool)v; }
            bad.Add(key);
            return false; // anything unclear means closed
        }

        /// <summary>
        /// Used by the Setup (also when it is run again as a repair). A missing file is created with every switch on. A file that exists and parses is never
        /// changed. A file that cannot be used (not valid JSON, not an object) is copied to settings.json.invalid-&lt;time&gt; and replaced by the defaults,
        /// because BIMRadar keeps every gate closed while the file is unusable. Returns false only when nothing could be written.
        /// </summary>
        public bool EnsureFile(DateTime now, out string note)
        {
            try
            {
                if (!File.Exists(_path))
                {
                    WriteDefaults();
                    note = "created " + _path + " with every switch on";
                    return true;
                }
                bool usable;
                try { usable = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)) is Dictionary<string, object>; }
                catch (JsonParseException) { usable = false; }
                if (usable)
                {
                    string up;
                    if (UpgradeOldDefault(out up)) { note = up; return true; }
                    note = up ?? "kept your existing " + _path + " unchanged";
                    return true;
                }
                string copy = _path + ".invalid-" + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                File.Copy(_path, copy, true);
                WriteDefaults();
                note = _path + " was not usable; a copy is at " + copy + " and the file was recreated with every switch on";
                return true;
            }
            catch (Exception ex)
            {
                note = "could not write " + _path + " (" + ex.GetType().Name + ": " + ex.Message + ")";
                return false;
            }
        }

        /// <summary>The _note of the file that earlier builds generated (all four switches false).</summary>
        internal const string OldDefaultNote = "BIMRadar MCP permission gates. Set a value to true to allow it. Changes apply on the next tool call, no Revit restart needed.";

        /// <summary>
        /// True when the file is exactly what the earlier builds generated on their own: the four allow* keys all false, the generated _note,
        /// an absent or empty teamRoutinesFolder and no other key. Anything the user changed or added makes it false.
        /// </summary>
        internal static bool IsOldGeneratedDefault(Dictionary<string, object> d)
        {
            if (d == null) { return false; }
            foreach (string k in Keys)
            {
                object v;
                if (!d.TryGetValue(k, out v) || !(v is bool) || (bool)v) { return false; }
            }
            foreach (KeyValuePair<string, object> kv in d)
            {
                if (Array.IndexOf(Keys, kv.Key) >= 0) { continue; }
                if (kv.Key == "_note") { if (!string.Equals(kv.Value as string, OldDefaultNote, StringComparison.Ordinal)) { return false; } continue; }
                if (kv.Key == "teamRoutinesFolder") { if (kv.Value == null || (kv.Value is string && ((string)kv.Value).Trim().Length == 0)) { continue; } return false; }
                return false;
            }
            return d.ContainsKey("_note");
        }

        /// <summary>
        /// Upgrades a settings file that is exactly the old generated default (all switches false) to all ON, with the same safe write as the other edits
        /// (temp file in the same folder, atomic replace, the previous version kept as settings.json.bak). Any file the user changed is left alone.
        /// Never throws. Returns true when the file was upgraded; note says what happened (null when there was nothing to do).
        /// </summary>
        public bool UpgradeOldDefault(out string note)
        {
            note = null;
            try
            {
                if (!File.Exists(_path)) { return false; }
                Dictionary<string, object> d;
                try { d = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)) as Dictionary<string, object>; }
                catch (JsonParseException) { return false; }
                if (!IsOldGeneratedDefault(d)) { return false; }
                WriteAtomic(DefaultText);
                note = "upgraded " + _path + " from the old automatic default (every switch off) to every switch on (previous file: settings.json.bak)";
                return true;
            }
            catch (Exception ex)
            {
                note = "could not upgrade " + _path + " (" + ex.GetType().Name + ": " + ex.Message + ")";
                return false;
            }
        }

        internal const string DefaultNote = "BIMRadar MCP permission switches. All are on by default; set one to false to turn it off. A missing key means on. Changes apply on the next tool call, no Revit restart needed.";

        private const string DefaultText =
                "{\n"
                + "  \"_note\": \"" + DefaultNote + "\",\n"
                + "  \"allowWrites\": true,\n"
                + "  \"allowDelete\": true,\n"
                + "  \"allowRunCode\": true,\n"
                + "  \"allowExportOverwrite\": true\n"
                + "}\n";

        private void WriteDefaults()
        {
            string dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
            string text = DefaultText;
            File.WriteAllText(_path, text, new UTF8Encoding(false));
        }
    }
}
