using System;
using System.Collections.Generic;
using System.IO;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The names typed into Assign, kept for the project. Alphabetical, once each ignoring case.</summary>
    public sealed class AssignNameList
    {
        public const int Version = 1;
        public const int MaxName = 200;
        public const int MaxNames = 200;

        private readonly List<string> _names = new List<string>();

        public IList<string> Names { get { return _names; } }

        /// <summary>Trimmed and at most <see cref="MaxName"/> characters; "" for nothing.</summary>
        public static string Clean(string name)
        {
            string s = (name ?? "").Trim();
            return s.Length <= MaxName ? s : s.Substring(0, MaxName).Trim();
        }

        public bool Contains(string name) { return IndexOf(Clean(name)) >= 0; }

        private int IndexOf(string name)
        {
            return _names.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>False when the list is full and the name is new.</summary>
        public bool Add(string name)
        {
            string s = Clean(name);
            if (s.Length == 0 || IndexOf(s) >= 0) { return true; }
            if (_names.Count >= MaxNames) { return false; }
            _names.Add(s);
            _names.Sort(StringComparer.OrdinalIgnoreCase);
            return true;
        }

        public bool Remove(string name)
        {
            int i = IndexOf(Clean(name));
            if (i < 0) { return false; }
            _names.RemoveAt(i);
            return true;
        }

        public Dictionary<string, object> ToDictionary()
        {
            var names = new List<object>();
            foreach (string n in _names) { names.Add(n); }
            return new Dictionary<string, object> { { "version", (long)Version }, { "names", names } };
        }

        /// <summary>Throws <see cref="ClashRulesException"/> when the content is not understood.</summary>
        public static AssignNameList Read(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null) { throw new ClashRulesException("the file must be a { } object"); }
            object version, names;
            if (root.TryGetValue("version", out version) && !(version is long && (long)version == Version))
            {
                throw new ClashRulesException("'version' is " + version + "; this BIMRadar reads version " + Version + " only");
            }
            var list = new AssignNameList();
            if (!root.TryGetValue("names", out names) || names == null) { return list; }
            var entries = names as List<object>;
            if (entries == null || entries.Count > MaxNames) { throw new ClashRulesException("'names' must be a list of at most " + MaxNames + " names"); }
            foreach (object o in entries)
            {
                var s = o as string;
                if (s == null) { throw new ClashRulesException("every name must be a text"); }
                list.Add(s);
            }
            return list;
        }
    }

    public sealed class AssignNamesFile
    {
        public string Path;
        public bool Exists;
        /// <summary>With a problem the list is empty.</summary>
        public string Problem;
        public AssignNameList List = new AssignNameList();
        internal string Stamp;
    }

    /// <summary>bimradar-clash-names.json: same places, atomic write and backup as the clash rules.</summary>
    public sealed class AssignNamesStore
    {
        public const string FileName = "bimradar-clash-names.json";
        private const long MaxBytes = 1024 * 1024;

        private readonly ClashRulesPlaces _places;

        public AssignNamesStore(ClashRulesPlaces places) { _places = places; }

        /// <summary>Never throws.</summary>
        public AssignNamesFile Load()
        {
            var result = new AssignNamesFile();
            try
            {
                ProjectFile found = ProjectFile.Find(_places, FileName);
                result.Path = found.Path;
                result.Exists = found.Exists;
                if (found.Exists)
                {
                    result.Stamp = ProjectFile.Read(found.Path, MaxBytes);
                    if (result.Stamp == null) { throw new ClashRulesException("the file is larger than 1 MB"); }
                    result.List = AssignNameList.Read(Json.Parse(result.Stamp));
                }
                else if (result.Path == null) { result.Problem = "There is no place for the names yet: save the Navisworks file first."; }
            }
            catch (Exception ex)
            {
                result.List = new AssignNameList();
                result.Problem = "The names file cannot be used: "
                    + (ex is ClashRulesException || ex is JsonParseException ? ex.Message : ex.GetType().Name + ": " + ex.Message)
                    + ". File: " + result.Path;
            }
            return result;
        }

        /// <summary>A damaged file is never replaced, and neither is one changed since it was read.</summary>
        public void Save(AssignNamesFile read)
        {
            if (read.Problem != null) { throw new ClashRulesException(read.Problem + " Fix or remove it first; nothing was saved."); }
            string text = BIMRadar.Mcp.Shared.Routines.RoutineJson.WriteIndented(read.List.ToDictionary());
            try
            {
                if (!ProjectFile.Write(read.Path, text, read.Exists, read.Stamp))
                {
                    throw new ClashRulesException("The names file was changed by someone else meanwhile; nothing was saved.");
                }
                read.Exists = true;
                read.Stamp = text;
            }
            catch (IOException ex) { throw new ClashRulesException("The names file could not be written (" + ex.Message + "): " + read.Path); }
            catch (UnauthorizedAccessException ex) { throw new ClashRulesException("The names file could not be written (" + ex.Message + "): " + read.Path); }
        }
    }

    /// <summary>Who a clash can be assigned to: the project's departments, then the saved names. Nothing here throws.</summary>
    public static class AssignNames
    {
        /// <summary>Disciplines of the Disciplines window, then of the clash matrix, then the saved names; each once.</summary>
        public static List<string> Offered(ClashRulesPlaces places)
        {
            var list = Departments(places);
            var seen = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            foreach (string name in new AssignNamesStore(places).Load().List.Names)
            {
                if (seen.Add(name)) { list.Add(name); }
            }
            return list;
        }

        private static List<string> Departments(ClashRulesPlaces places)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sources = new List<string>(new DisciplineStore(places).Load().Map.Names());
            sources.AddRange(MatrixMemory.Load(places).Disciplines);
            foreach (string source in sources)
            {
                string name = AssignNameList.Clean(source);
                if (name.Length > 0 && seen.Add(name)) { list.Add(name); }
            }
            return list;
        }

        /// <summary>The offered names that can be taken off the list: saved ones that are not a department.</summary>
        public static List<string> Removable(ClashRulesPlaces places)
        {
            var departments = new HashSet<string>(Departments(places), StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (string name in new AssignNamesStore(places).Load().List.Names)
            {
                if (!departments.Contains(name)) { list.Add(name); }
            }
            return list;
        }

        /// <summary>Null when the name is on the list now (or needs no saving), else why not.</summary>
        public static string Remember(ClashRulesPlaces places, string name)
        {
            try
            {
                string clean = AssignNameList.Clean(name);
                if (clean.Length == 0 || Offered(places).Exists(n => string.Equals(n, clean, StringComparison.OrdinalIgnoreCase))) { return null; }
                var store = new AssignNamesStore(places);
                AssignNamesFile file = store.Load();
                if (file.Problem == null && !file.List.Add(clean))
                {
                    return "The list of names is full (" + AssignNameList.MaxNames + "). Remove one in Assign first.";
                }
                store.Save(file);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Null when the name is off the list, else why not.</summary>
        public static string Forget(ClashRulesPlaces places, string name)
        {
            try
            {
                var store = new AssignNamesStore(places);
                AssignNamesFile file = store.Load();
                if (file.Problem == null && !file.List.Remove(name)) { return null; }
                store.Save(file);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
