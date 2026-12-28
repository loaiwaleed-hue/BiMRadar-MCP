using System;
using System.Collections.Generic;
using System.IO;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Which discipline the user gave each model file. A model is known by its file name without extension, ignoring
    /// case. There is no naming standard here: what the user did not set stays unset.
    /// </summary>
    public sealed class DisciplineMap
    {
        public const int Version = 1;
        public const int MaxName = 24;
        public const int MaxModels = 2000;

        private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>"C:\x\Tower-A.nwc" to "Tower-A".</summary>
        public static string ModelName(string file)
        {
            string name = DocumentSummary.FileNameOf(file);
            int dot = name.LastIndexOf('.');
            return dot > 0 && name.Length - dot <= 4 ? name.Substring(0, dot) : name;
        }

        /// <summary>The discipline of a model (path or name), or null.</summary>
        public string Of(string file)
        {
            string value;
            return _names.TryGetValue(ModelName(file), out value) ? value : null;
        }

        /// <summary>An empty discipline removes the entry.</summary>
        public void Set(string file, string discipline)
        {
            string model = ModelName(file);
            if (model.Length == 0) { return; }
            string value = (discipline ?? "").Trim();
            if (value.Length > MaxName) { value = value.Substring(0, MaxName).Trim(); }
            if (value.Length == 0) { _names.Remove(model); }
            else { _names[model] = value; }
        }

        /// <summary>The names in use, once each, for picking instead of typing.</summary>
        public List<string> Names()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string value in _names.Values) { if (seen.Add(value)) { list.Add(value); } }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public DisciplineMap Copy()
        {
            var copy = new DisciplineMap();
            foreach (var kv in _names) { copy._names[kv.Key] = kv.Value; }
            return copy;
        }

        public Dictionary<string, object> ToDictionary()
        {
            var models = new Dictionary<string, object>();
            foreach (var kv in _names) { models[kv.Key] = kv.Value; }
            return new Dictionary<string, object> { { "version", (long)Version }, { "models", models } };
        }

        /// <summary>Throws <see cref="ClashRulesException"/> when the content is not understood.</summary>
        public static DisciplineMap Read(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null) { throw new ClashRulesException("the file must be a { } object"); }
            object version, models;
            if (root.TryGetValue("version", out version) && !(version is long && (long)version == Version))
            {
                throw new ClashRulesException("'version' is " + version + "; this BIMRadar reads version " + Version + " only");
            }
            var map = new DisciplineMap();
            if (!root.TryGetValue("models", out models) || models == null) { return map; }
            var entries = models as Dictionary<string, object>;
            if (entries == null || entries.Count > MaxModels) { throw new ClashRulesException("'models' must be a { } object"); }
            foreach (var kv in entries)
            {
                var value = kv.Value as string;
                if (value == null) { throw new ClashRulesException("the discipline of '" + TextLimit.Cap(kv.Key, 60) + "' must be a text"); }
                map.Set(kv.Key, value);
            }
            return map;
        }
    }

    /// <summary>What was found. With a problem the map is empty.</summary>
    public sealed class DisciplineFile
    {
        public string Path;
        public string Place;
        public bool Exists;
        public string Problem;
        public DisciplineMap Map = new DisciplineMap();
        internal string Stamp;
    }

    /// <summary>
    /// bimradar-disciplines.json: a file of its own, so that a rules file stays readable for older versions (they
    /// refuse unknown keys). Same places, atomic write and backup as the clash rules.
    /// </summary>
    public sealed class DisciplineStore
    {
        public const string FileName = "bimradar-disciplines.json";
        private const long MaxBytes = 1024 * 1024;

        private readonly ClashRulesPlaces _places;

        public DisciplineStore(ClashRulesPlaces places) { _places = places; }

        /// <summary>Never throws.</summary>
        public DisciplineFile Load()
        {
            var result = new DisciplineFile();
            try
            {
                ProjectFile found = ProjectFile.Find(_places, FileName);
                result.Path = found.Path;
                result.Place = found.Place;
                result.Exists = found.Exists;
                if (found.Exists)
                {
                    result.Stamp = ProjectFile.Read(found.Path, MaxBytes);
                    if (result.Stamp == null) { throw new ClashRulesException("the file is larger than 1 MB"); }
                    result.Map = DisciplineMap.Read(Json.Parse(result.Stamp));
                }
                else if (result.Path == null) { result.Problem = "There is no place for the disciplines yet: save the Navisworks file first."; }
            }
            catch (Exception ex)
            {
                result.Map = new DisciplineMap();
                result.Problem = "The disciplines file cannot be used: "
                    + (ex is ClashRulesException || ex is JsonParseException ? ex.Message : ex.GetType().Name + ": " + ex.Message)
                    + ". File: " + result.Path;
            }
            return result;
        }

        /// <summary>A damaged file is never replaced, and neither is one changed since it was read.</summary>
        public void Save(DisciplineFile read, DisciplineMap map)
        {
            if (read.Problem != null) { throw new ClashRulesException(read.Problem + " Fix or remove it first; nothing was saved."); }
            string text = BIMRadar.Mcp.Shared.Routines.RoutineJson.WriteIndented(map.ToDictionary());
            try
            {
                if (!ProjectFile.Write(read.Path, text, read.Exists, read.Stamp))
                {
                    throw new ClashRulesException("The disciplines file was changed by someone else meanwhile; nothing was saved. Open Disciplines again.");
                }
                read.Exists = true;
                read.Stamp = text;
                read.Map = map;
            }
            catch (IOException ex) { throw new ClashRulesException("The disciplines file could not be written (" + ex.Message + "): " + read.Path); }
            catch (UnauthorizedAccessException ex) { throw new ClashRulesException("The disciplines file could not be written (" + ex.Message + "): " + read.Path); }
        }
    }

    /// <summary>One row and column of the matrix: a discipline, a model that has none yet, or "not known".</summary>
    public sealed class DisciplineColumn
    {
        public const string UnknownKey = "?";

        public string Key;
        public string Label;
        /// <summary>For the tooltip: the discipline with its models, or the whole file name.</summary>
        public string Full;
        public bool Assigned;

        public static string KeyOf(string file, DisciplineMap map)
        {
            if (string.IsNullOrEmpty(file)) { return UnknownKey; }
            string discipline = map.Of(file);
            return discipline != null ? "d:" + discipline.ToUpperInvariant() : "f:" + DisciplineMap.ModelName(file).ToUpperInvariant();
        }

        /// <summary>A long name keeps its beginning and end.</summary>
        public static string Shorten(string name)
        {
            return name.Length <= 10 ? name : name.Substring(0, 5) + "\u2026" + name.Substring(name.Length - 4);
        }

        private static readonly char[] Separators = { '-', '_', ' ', '.' };

        /// <summary>
        /// File names without the whole parts that all loaded files share at the start and at the end: in a narrow
        /// heading only what differs can be read. No naming standard is assumed; a single file keeps its name.
        /// </summary>
        public static string[] Distinct(IList<string> names)
        {
            var result = new string[names.Count];
            names.CopyTo(result, 0);
            if (names.Count < 2) { return result; }
            string first = names[0];
            int start = first.Length, end = first.Length;
            foreach (string name in names)
            {
                int n = 0;
                while (n < start && n < name.Length && char.ToUpperInvariant(name[n]) == char.ToUpperInvariant(first[n])) { n++; }
                start = n;
                n = 0;
                while (n < end && n < name.Length
                    && char.ToUpperInvariant(name[name.Length - 1 - n]) == char.ToUpperInvariant(first[first.Length - 1 - n])) { n++; }
                end = n;
            }
            start = start == 0 ? 0 : first.LastIndexOfAny(Separators, start - 1) + 1;
            int tail = end == 0 ? -1 : first.IndexOfAny(Separators, first.Length - end);
            end = tail < 0 ? 0 : first.Length - tail;
            for (int i = 0; i < result.Length; i++)
            {
                int length = names[i].Length - start - end;
                if (length > 0) { result[i] = names[i].Substring(start, length).Trim(Separators); }
                if (result[i].Length == 0) { result[i] = names[i]; }
            }
            return result;
        }

        /// <summary>
        /// The columns of the loaded models: disciplines by name, then the models without one, then "Unknown" when
        /// asked for. <paramref name="columnOfModel"/> gets the column of each model.
        /// </summary>
        public static List<DisciplineColumn> Build(IList<string> files, DisciplineMap map, bool unknown, out int[] columnOfModel)
        {
            var byKey = new Dictionary<string, DisciplineColumn>(StringComparer.Ordinal);
            var keys = new string[files.Count];
            var models = new List<string>(files.Count);
            foreach (string file in files) { models.Add(DisciplineMap.ModelName(file)); }
            string[] shown = Distinct(models);
            for (int i = 0; i < files.Count; i++)
            {
                string key = KeyOf(files[i], map);
                keys[i] = key;
                string model = models[i];
                DisciplineColumn column;
                if (byKey.TryGetValue(key, out column))
                {
                    if (column.Assigned) { column.Full += ", " + model; }
                    continue;
                }
                string discipline = key == UnknownKey ? null : map.Of(files[i]);
                byKey[key] = column = discipline != null
                    ? new DisciplineColumn { Key = key, Label = discipline, Full = discipline + ": " + model, Assigned = true }
                    : new DisciplineColumn { Key = key, Label = Shorten(shown[i]), Full = DocumentSummary.FileNameOf(files[i]) };
                if (key == UnknownKey) { column.Label = "Missing"; column.Full = "The element is no longer in the file, usually because it was deleted in the model"; }
            }
            if (unknown && !byKey.ContainsKey(UnknownKey))
            {
                byKey[UnknownKey] = new DisciplineColumn { Key = UnknownKey, Label = "Missing", Full = "The element is no longer in the file, usually because it was deleted in the model" };
            }

            var list = new List<DisciplineColumn>(byKey.Values);
            list.Sort((a, b) =>
            {
                int c = Group(a).CompareTo(Group(b));
                if (c == 0) { c = string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase); }
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            // Two files may shorten to the same text; they are different models and must look different.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DisciplineColumn column in list)
            {
                string label = column.Label;
                for (int n = 2; !used.Add(label); n++) { label = column.Label + " (" + n + ")"; }
                column.Label = label;
            }
            columnOfModel = new int[files.Count];
            for (int i = 0; i < files.Count; i++) { columnOfModel[i] = list.IndexOf(byKey[keys[i]]); }
            return list;
        }

        private static int Group(DisciplineColumn c) { return c.Assigned ? 0 : c.Key == UnknownKey ? 2 : 1; }
    }

    /// <summary>A clicked cell (two disciplines) or heading (one; <see cref="B"/> is null).</summary>
    public sealed class DisciplinePick
    {
        public readonly string A;
        public readonly string B;

        public DisciplinePick(string a, string b = null)
        {
            A = a;
            B = b;
        }

        /// <summary>Does a clash between these two disciplines belong to the pick? In either order.</summary>
        public bool Matches(string first, string second)
        {
            if (B == null) { return first == A || second == A; }
            return (first == A && second == B) || (first == B && second == A);
        }
    }
}
