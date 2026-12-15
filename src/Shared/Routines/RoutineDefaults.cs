using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>
    /// The values a person typed last time into a routine's parameter dialog, kept per routine in <c>%APPDATA%\BIMRadar\Mcp\routine-defaults.json</c>:
    /// <code>{ "format_version": 1, "routines": { "personal/renumber-doors": { "saved": "...", "values": { "prefix": "X-", "dry": true } } } }</code>
    /// Values are the text as typed (strings) or a bool. Element ids are never remembered: an id only means something in one model, and a stale id could
    /// point at the wrong element. Reading never throws (a missing or damaged file is just "nothing saved"); writing is atomic and merges with what is
    /// already in the file, so two Revit sessions do not wipe each other's entries.
    /// </summary>
    public sealed class RoutineDefaults
    {
        public const int MaxRoutines = 200;
        private const int MaxValueChars = 2000;
        private const long MaxFileBytes = 2 * 1024 * 1024;

        private readonly string _path;
        private readonly Func<DateTime> _utcNow;

        public RoutineDefaults(string path) : this(path, null) { }

        public RoutineDefaults(string path, Func<DateTime> utcNow)
        {
            _path = path;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public string Path { get { return _path; } }

        /// <summary>%APPDATA%\BIMRadar\Mcp\routine-defaults.json</summary>
        public static string DefaultPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(appData, "BIMRadar", "Mcp", "routine-defaults.json");
        }

        /// <summary>Whether a parameter type is remembered between runs.</summary>
        public static bool IsRemembered(RoutineParamType type)
        {
            return type != RoutineParamType.ElementId && type != RoutineParamType.ElementIds;
        }

        /// <summary>
        /// The saved values for a routine, only for parameters that still exist and whose saved value still passes the definition (a changed type, choice list or range
        /// quietly drops the old value). Empty when nothing is saved. Never throws.
        /// </summary>
        public Dictionary<string, object> Load(string key, IList<RoutineParameter> defs)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (defs == null) { return result; }
            Dictionary<string, object> routines = ReadRoutines();
            object entry;
            if (!routines.TryGetValue(key, out entry)) { return result; }
            var e = entry as Dictionary<string, object>;
            object valuesObj;
            if (e == null || !e.TryGetValue("values", out valuesObj)) { return result; }
            var values = valuesObj as Dictionary<string, object>;
            if (values == null) { return result; }

            foreach (RoutineParameter p in defs)
            {
                object v;
                if (!IsRemembered(p.Type) || !values.TryGetValue(p.Name, out v) || v == null) { continue; }
                if (!(v is string) && !(v is bool)) { continue; }
                object given; string err;
                if (!ParameterInput.TryRead(p, v, out given, out err)) { continue; }
                result[p.Name] = v;
            }
            return result;
        }

        /// <summary>
        /// Remembers the values of one routine (fields as the dialog holds them: text, or bool). Returns null when saved, otherwise a short problem text
        /// (the run goes on; remembering is a convenience).
        /// </summary>
        public string Save(string key, IList<RoutineParameter> defs, IDictionary<string, object> fields)
        {
            try
            {
                var values = new Dictionary<string, object>();
                if (defs != null && fields != null)
                {
                    foreach (RoutineParameter p in defs)
                    {
                        object v;
                        if (!IsRemembered(p.Type) || !fields.TryGetValue(p.Name, out v) || v == null) { continue; }
                        if (v is bool) { values[p.Name] = v; continue; }
                        string s = v as string;
                        if (s == null || s.Length > MaxValueChars) { continue; }
                        values[p.Name] = s;
                    }
                }

                Dictionary<string, object> routines = ReadRoutines();
                if (values.Count == 0) { routines.Remove(key); }
                else
                {
                    var entry = new Dictionary<string, object>();
                    entry["saved"] = RoutineValidation.Timestamp(_utcNow());
                    entry["values"] = values;
                    routines.Remove(key);
                    routines[key] = entry;
                }
                Prune(routines);

                var root = new Dictionary<string, object>();
                root["format_version"] = 1;
                root["routines"] = routines;
                WriteAtomic(RoutineJson.WriteIndented(root));
                return null;
            }
            catch (Exception ex)
            {
                return "could not remember the values (" + ex.GetType().Name + ": " + ex.Message + ")";
            }
        }

        /// <summary>Drops the saved values of one routine ("reset to defaults").</summary>
        public string Forget(string key)
        {
            return Save(key, null, null);
        }

        // ---------------------------------------------------------------- file

        private Dictionary<string, object> ReadRoutines()
        {
            var empty = new Dictionary<string, object>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(_path)) { return empty; }
                if (new FileInfo(_path).Length > MaxFileBytes) { return empty; }
                object parsed = Json.Parse(File.ReadAllText(_path, Encoding.UTF8));
                var root = parsed as Dictionary<string, object>;
                object r;
                if (root == null || !root.TryGetValue("routines", out r)) { return empty; }
                var src = r as Dictionary<string, object>;
                if (src == null) { return empty; }
                var copy = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, object> kv in src) { if (kv.Value is Dictionary<string, object>) { copy[kv.Key] = kv.Value; } }
                return copy;
            }
            catch (Exception)
            {
                return empty;   // damaged file: treated as empty, replaced by the next save
            }
        }

        /// <summary>Keeps the newest <see cref="MaxRoutines"/> entries (by "saved"), so the file cannot grow forever.</summary>
        private static void Prune(Dictionary<string, object> routines)
        {
            while (routines.Count > MaxRoutines)
            {
                string oldestKey = null;
                string oldest = null;
                foreach (KeyValuePair<string, object> kv in routines)
                {
                    var e = kv.Value as Dictionary<string, object>;
                    object s;
                    string saved = e != null && e.TryGetValue("saved", out s) ? s as string ?? "" : "";
                    if (oldest == null || string.CompareOrdinal(saved, oldest) < 0) { oldest = saved; oldestKey = kv.Key; }
                }
                routines.Remove(oldestKey);
            }
        }

        private void WriteAtomic(string text)
        {
            string dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
            string temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(_path)) { File.Replace(temp, _path, null); }
                else { File.Move(temp, _path); }
            }
            finally
            {
                try { if (File.Exists(temp)) { File.Delete(temp); } } catch (Exception) { }
            }
        }
    }
}
