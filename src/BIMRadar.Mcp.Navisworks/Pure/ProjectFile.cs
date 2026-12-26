using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// One small file a project keeps (clash rules, disciplines): where it lives and how it is written. The first
    /// existing file of: next to the open model; the team folder (clash-rules\&lt;project&gt;); the personal folder
    /// (&lt;project&gt;). When none exists, a save creates it in the first of those that can be written.
    /// </summary>
    internal sealed class ProjectFile
    {
        /// <summary>The file in use, or where a save would create it; null when there is nowhere.</summary>
        internal string Path;
        internal string Place;
        internal bool Exists;

        private struct Candidate
        {
            internal string Path;
            internal string Place;
        }

        private static List<Candidate> Candidates(ClashRulesPlaces places, string fileName)
        {
            var list = new List<Candidate>();
            string file = places.DocumentFile;
            string folder = null;
            if (!string.IsNullOrEmpty(file) && System.IO.Path.IsPathRooted(file)) { folder = System.IO.Path.GetDirectoryName(file); }
            if (!string.IsNullOrEmpty(folder) && !IsUnder(folder, places.TempFolder) && !IsUnder(folder, places.ExportsFolder))
            {
                list.Add(new Candidate { Path = System.IO.Path.Combine(folder, fileName), Place = "next to the model" });
            }
            string project = ClashRulesStore.Project(file, places.DocumentTitle);
            if (project == null) { return list; }
            if (!string.IsNullOrEmpty(places.TeamFolder))
            {
                list.Add(new Candidate { Path = System.IO.Path.Combine(places.TeamFolder, "clash-rules", project, fileName), Place = "team folder" });
            }
            if (!string.IsNullOrEmpty(places.PersonalFolder))
            {
                list.Add(new Candidate { Path = System.IO.Path.Combine(places.PersonalFolder, project, fileName), Place = "personal folder" });
            }
            return list;
        }

        private static bool IsUnder(string folder, string parent)
        {
            if (string.IsNullOrEmpty(parent)) { return false; }
            string root = parent.TrimEnd('\\', '/');
            return folder.Equals(root, StringComparison.OrdinalIgnoreCase)
                || (folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (folder[root.Length] == '\\' || folder[root.Length] == '/'));
        }

        internal static ProjectFile Find(ClashRulesPlaces places, string fileName)
        {
            List<Candidate> candidates = Candidates(places, fileName);
            foreach (Candidate c in candidates)
            {
                if (File.Exists(c.Path)) { return new ProjectFile { Path = c.Path, Place = c.Place, Exists = true }; }
            }
            foreach (Candidate c in candidates)
            {
                // The last one is the fallback: if even that fails, saving reports why.
                if (!c.Path.Equals(candidates[candidates.Count - 1].Path)
                    && !CanWrite(places, System.IO.Path.GetDirectoryName(c.Path), c.Place)) { continue; }
                return new ProjectFile { Path = c.Path, Place = c.Place };
            }
            return new ProjectFile();
        }

        /// <summary>The text of the file, or null when it is larger than <paramref name="maxBytes"/>.</summary>
        internal static string Read(string path, long maxBytes)
        {
            return new FileInfo(path).Length > maxBytes ? null : File.ReadAllText(path, Encoding.UTF8);
        }

        /// <summary>Only next to the model and in the team folder is the answer in doubt; those folders must already exist.</summary>
        private static bool CanWrite(ClashRulesPlaces places, string folder, string place)
        {
            try
            {
                if (place == "team folder")
                {
                    if (!Directory.Exists(places.TeamFolder)) { return false; }
                    folder = places.TeamFolder;
                }
                if (!Directory.Exists(folder)) { return false; }
                string probe = System.IO.Path.Combine(folder, ".bimradar-" + Guid.NewGuid().ToString("N"));
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Writes the whole file atomically, keeping the previous one as .bak. False (nothing written) when the file
        /// is no longer what was read. IO errors are thrown.
        /// </summary>
        internal static bool Write(string path, string text, bool existed, string stamp)
        {
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                bool exists = File.Exists(path);
                if (exists != existed || (exists && File.ReadAllText(path, Encoding.UTF8) != stamp)) { return false; }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (exists) { File.Replace(temp, path, path + ".bak"); }
                else { File.Move(temp, path); }
                return true;
            }
            finally
            {
                try { if (File.Exists(temp)) { File.Delete(temp); } } catch (Exception) { }
            }
        }
    }
}
