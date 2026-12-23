using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Where the rules of the open document may live.</summary>
    public sealed class ClashRulesPlaces
    {
        /// <summary>Full path of the open NWF / NWD / NWC, or null / "" when it was never saved.</summary>
        public string DocumentFile;
        public string DocumentTitle;
        /// <summary>The team folder of the settings, or null.</summary>
        public string TeamFolder;
        /// <summary>The personal BIMRadar folder for rules.</summary>
        public string PersonalFolder;
        /// <summary>Files under this folder are temporary exports: nothing is kept next to them.</summary>
        public string TempFolder;
        /// <summary>BIMRadar's own export folder. Every export gets a new dated folder in it, so nothing is kept there either.</summary>
        public string ExportsFolder;
    }

    /// <summary>What was found. With a problem, <see cref="Rules"/> is empty: a damaged file counts as no rules.</summary>
    public sealed class ClashRulesFile
    {
        /// <summary>The file in use, or where a save would create it; null when there is nowhere.</summary>
        public string Path;
        /// <summary>"next to the model", "team folder" or "personal folder".</summary>
        public string Place;
        public bool Exists;
        public string Problem;
        public ClashRuleSet Rules = new ClashRuleSet();
        /// <summary>The text as read, to notice that somebody else changed it.</summary>
        internal string Stamp;
    }

    /// <summary>
    /// bimradar-clash-rules.json. The first existing file of: next to the open model; the team folder
    /// (clash-rules\&lt;project&gt;); the personal folder (&lt;project&gt;). When none exists, a save creates it in the first of
    /// those that can be written. &lt;project&gt; is the model's file name without extension.
    /// </summary>
    public sealed class ClashRulesStore
    {
        public const string FileName = "bimradar-clash-rules.json";
        private const long MaxBytes = 2 * 1024 * 1024;

        /// <summary>Rises on every save in this process, so that the panel can notice.</summary>
        public static int Changes { get; private set; }

        private readonly ClashRulesPlaces _places;

        public ClashRulesStore(ClashRulesPlaces places) { _places = places; }

        private struct Candidate
        {
            internal string Path;
            internal string Place;
        }

        private List<Candidate> Candidates()
        {
            var list = new List<Candidate>();
            string file = _places.DocumentFile;
            string folder = null;
            if (!string.IsNullOrEmpty(file) && System.IO.Path.IsPathRooted(file)) { folder = System.IO.Path.GetDirectoryName(file); }
            if (!string.IsNullOrEmpty(folder) && !IsTemporary(folder))
            {
                list.Add(new Candidate { Path = System.IO.Path.Combine(folder, FileName), Place = "next to the model" });
            }
            string project = Project(file, _places.DocumentTitle);
            if (project == null) { return list; }
            if (!string.IsNullOrEmpty(_places.TeamFolder))
            {
                list.Add(new Candidate { Path = System.IO.Path.Combine(_places.TeamFolder, "clash-rules", project, FileName), Place = "team folder" });
            }
            if (!string.IsNullOrEmpty(_places.PersonalFolder))
            {
                list.Add(new Candidate { Path = System.IO.Path.Combine(_places.PersonalFolder, project, FileName), Place = "personal folder" });
            }
            return list;
        }

        private bool IsTemporary(string folder)
        {
            return IsUnder(folder, _places.TempFolder) || IsUnder(folder, _places.ExportsFolder);
        }

        private static bool IsUnder(string folder, string parent)
        {
            if (string.IsNullOrEmpty(parent)) { return false; }
            string root = parent.TrimEnd('\\', '/');
            return folder.Equals(root, StringComparison.OrdinalIgnoreCase)
                || (folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (folder[root.Length] == '\\' || folder[root.Length] == '/'));
        }

        /// <summary>A folder name for this document, or null.</summary>
        public static string Project(string documentFile, string title)
        {
            string name = string.IsNullOrEmpty(documentFile) ? title : documentFile;
            if (string.IsNullOrEmpty(name)) { return null; }
            int slash = name.LastIndexOfAny(new[] { '\\', '/' });
            name = name.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            if (dot > 0 && name.Length - dot <= 4) { name = name.Substring(0, dot); }
            var clean = new StringBuilder();
            foreach (char c in name) { clean.Append(c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0 ? '_' : c); }
            string s = clean.ToString().Trim(' ', '.');
            if (s.Length > 80) { s = s.Substring(0, 80).Trim(' ', '.'); }
            return s.Length == 0 ? null : s;
        }

        /// <summary>Never throws.</summary>
        public ClashRulesFile Load()
        {
            var result = new ClashRulesFile();
            try
            {
                List<Candidate> candidates = Candidates();
                foreach (Candidate c in candidates)
                {
                    if (!File.Exists(c.Path)) { continue; }
                    result.Path = c.Path;
                    result.Place = c.Place;
                    result.Exists = true;
                    if (new FileInfo(c.Path).Length > MaxBytes) { throw new ClashRulesException("the file is larger than 2 MB"); }
                    result.Stamp = File.ReadAllText(c.Path, Encoding.UTF8);
                    result.Rules = ClashRuleSet.Read(Json.Parse(result.Stamp));
                    return result;
                }
                foreach (Candidate c in candidates)
                {
                    // The last one is the fallback: if even that fails, saving reports why.
                    if (!c.Path.Equals(candidates[candidates.Count - 1].Path) && !CanWrite(System.IO.Path.GetDirectoryName(c.Path), c.Place)) { continue; }
                    result.Path = c.Path;
                    result.Place = c.Place;
                    break;
                }
                if (result.Path == null) { result.Problem = "There is no place for a rules file yet: save the Navisworks file first."; }
            }
            catch (Exception ex)
            {
                result.Rules = new ClashRuleSet();
                result.Problem = "The rules file cannot be used, so no rules are applied: "
                    + (ex is ClashRulesException || ex is JsonParseException ? ex.Message : ex.GetType().Name + ": " + ex.Message)
                    + ". File: " + result.Path;
            }
            return result;
        }

        /// <summary>Only next to the model and in the team folder is the answer in doubt; those folders must already exist.</summary>
        private bool CanWrite(string folder, string place)
        {
            try
            {
                if (place == "team folder")
                {
                    if (!Directory.Exists(_places.TeamFolder)) { return false; }
                    folder = _places.TeamFolder;
                }
                if (!Directory.Exists(folder)) { return false; }
                string probe = System.IO.Path.Combine(folder, ".bimradar-" + Guid.NewGuid().ToString("N"));
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Writes the whole file atomically, keeping the previous one as .bak. <paramref name="read"/> is what
        /// <see cref="Load"/> returned: a damaged file is never replaced, and neither is one changed since then.
        /// </summary>
        public void Save(ClashRulesFile read, ClashRuleSet rules)
        {
            if (read.Problem != null) { throw new ClashRulesException(read.Problem + " Fix or remove it first; nothing was saved."); }
            string path = read.Path;
            string text = BIMRadar.Mcp.Shared.Routines.RoutineJson.WriteIndented(rules.Copy().ToDictionary());
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                bool exists = File.Exists(path);
                if (exists != read.Exists || (exists && File.ReadAllText(path, Encoding.UTF8) != read.Stamp))
                {
                    throw new ClashRulesException("The rules file was changed by someone else meanwhile; nothing was saved. Read it again: " + path);
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (exists) { File.Replace(temp, path, path + ".bak"); }
                else { File.Move(temp, path); }
                Changes++;
                read.Exists = true;
                read.Stamp = text;
                read.Rules = rules;
            }
            catch (IOException ex) { throw new ClashRulesException("The rules file could not be written (" + ex.Message + "): " + path); }
            catch (UnauthorizedAccessException ex) { throw new ClashRulesException("The rules file could not be written (" + ex.Message + "): " + path); }
            finally
            {
                try { if (File.Exists(temp)) { File.Delete(temp); } } catch (Exception) { }
            }
        }
    }
}
