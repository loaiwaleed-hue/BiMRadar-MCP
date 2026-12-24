using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Workflows
{
    /// <summary>
    /// Which names each routine returned the last time it ran, so the workflow builder can offer them for "From step N".
    /// Only names are kept, never values. A convenience: reading and writing never throw.
    /// </summary>
    public sealed class StepOutputs
    {
        private const int MaxRoutines = 300;
        private const int MaxNames = 40;
        private static readonly Regex Name = new Regex(@"^[A-Za-z0-9_\-]{1,64}(\.[A-Za-z0-9_\-]{1,64})?$", RegexOptions.CultureInvariant);

        private readonly string _path;

        public StepOutputs(string path) { _path = path; }

        public static string DefaultPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BIMRadar", "Mcp", "routine-outputs.json");
        }

        /// <summary>The names in a returned value: its keys, and one level below them. Empty for a plain value or a list.</summary>
        public static List<string> NamesOf(object value)
        {
            var names = new List<string>();
            var map = value as Dictionary<string, object>;
            if (map == null) { return names; }
            foreach (var kv in map)
            {
                Add(names, kv.Key);
                var inner = kv.Value as Dictionary<string, object>;
                if (inner != null) { foreach (string k in inner.Keys) { Add(names, kv.Key + "." + k); } }
            }
            return names;
        }

        private static void Add(List<string> names, string name)
        {
            if (names.Count < MaxNames && Name.IsMatch(name)) { names.Add(name); }
        }

        /// <param name="key">store/id of the routine.</param>
        public List<string> Load(string key)
        {
            var names = new List<string>();
            object v;
            if (Read().TryGetValue(key, out v) && v is List<object>)
            {
                foreach (object o in (List<object>)v) { var s = o as string; if (s != null) { Add(names, s); } }
            }
            return names;
        }

        /// <summary>Remembers the names of one run's result data. A run that returned nothing named keeps what is known.</summary>
        public void Remember(string key, Dictionary<string, object> data)
        {
            try
            {
                Dictionary<string, object> lifted = StepData.Lift(data);
                object value;
                if (lifted == null || !lifted.TryGetValue("value", out value) || value == null) { return; }
                List<string> names = NamesOf(Json.Parse(Json.Serialize(value)));
                if (names.Count == 0) { return; }
                Dictionary<string, object> all = Read();
                all.Remove(key);
                if (all.Count >= MaxRoutines) { all.Clear(); }
                all[key] = new List<object>(names.ToArray());
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
                File.WriteAllText(_path, RoutineJson.WriteIndented(all), new UTF8Encoding(false));
            }
            catch (Exception) { /* the builder then offers a plain text box */ }
        }

        private Dictionary<string, object> Read()
        {
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length < 1024 * 1024)
                {
                    var d = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)) as Dictionary<string, object>;
                    if (d != null) { return d; }
                }
            }
            catch (Exception) { }
            return new Dictionary<string, object>();
        }
    }
}
