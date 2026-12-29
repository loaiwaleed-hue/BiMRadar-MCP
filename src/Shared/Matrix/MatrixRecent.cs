using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>What was chosen for a Revit model the last time, on this PC. The codes themselves are in the model.</summary>
    public sealed class MatrixRecent
    {
        public string File;
        public string Sheet;
        public bool IsGrid;
        public string Parameter;
        public bool OnTypes = true;
        /// <summary>Null for all.</summary>
        public List<string> Disciplines;

        /// <summary>The NWC that 'Update Navisworks' exports over; null before it was chosen.</summary>
        public string NwcFile;
        /// <summary>The UniqueId of the 3D view to export; null for the whole model.</summary>
        public string NwcView;
        public string NwcViewName;
        /// <summary>The file the user allowed to be replaced.</summary>
        public string NwcConfirmed;
        /// <summary>Linked Revit models go into the NWC too.</summary>
        public bool NwcLinks;
        public NwcSettings Nwc = new NwcSettings();

        private const int MaxModels = 200;

        public static string DefaultPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMRadar", "Mcp", "matrix-models.json");
        }

        private static Dictionary<string, object> All(string path)
        {
            try { return Json.Parse(System.IO.File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (Exception) { return new Dictionary<string, object>(); } // not there yet, or damaged: only a convenience
        }

        public static MatrixRecent Load(string path, string model)
        {
            object v;
            var d = All(path).TryGetValue(model, out v) ? v as Dictionary<string, object> : null;
            var r = new MatrixRecent();
            if (d == null) { return r; }
            Func<string, object> get = key => { object x; return d.TryGetValue(key, out x) ? x : null; };
            r.File = get("file") as string;
            r.Sheet = get("sheet") as string;
            r.IsGrid = true.Equals(get("grid"));
            r.Parameter = get("parameter") as string;
            r.OnTypes = !false.Equals(get("types"));
            var list = get("disciplines") as List<object>;
            r.Disciplines = list == null ? null : list.OfType<string>().ToList();
            r.NwcFile = get("nwc") as string;
            r.NwcView = get("nwcView") as string;
            r.NwcViewName = get("nwcViewName") as string;
            r.NwcConfirmed = get("nwcConfirmed") as string;
            r.NwcLinks = true.Equals(get("nwcLinks"));
            r.Nwc = NwcSettings.FromJson(get("nwcSettings"));
            return r;
        }

        /// <summary>Saves the matrix choices; the NWC choices of the model stay as they are in the file.</summary>
        public void Save(string path, string model)
        {
            Write(path, model, new Dictionary<string, object>
            {
                { "file", File }, { "sheet", Sheet }, { "grid", IsGrid }, { "parameter", Parameter }, { "types", OnTypes },
                { "disciplines", Disciplines == null ? null : Disciplines.Cast<object>().ToList() }
            });
        }

        /// <summary>Saves the NWC choices; the matrix choices of the model stay as they are in the file.</summary>
        public void SaveNwc(string path, string model)
        {
            Write(path, model, new Dictionary<string, object>
            {
                { "nwc", NwcFile }, { "nwcView", NwcView }, { "nwcViewName", NwcViewName }, { "nwcConfirmed", NwcConfirmed }, { "nwcLinks", NwcLinks }, { "nwcSettings", Nwc.ToJson() }
            });
        }

        private static void Write(string path, string model, Dictionary<string, object> values)
        {
            Dictionary<string, object> all = All(path);
            if (all.Count >= MaxModels && !all.ContainsKey(model)) { all.Clear(); }
            object v;
            var entry = (all.TryGetValue(model, out v) ? v as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> value in values) { entry[value.Key] = value.Value; }
            all[model] = entry;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            System.IO.File.WriteAllText(path, Json.Serialize(all), new UTF8Encoding(false));
        }
    }
}
