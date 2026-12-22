using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Shapes the get_document_info result from plain values (no Navisworks types, so it is unit-tested).</summary>
    public static class DocumentSummary
    {
        /// <summary>Navisworks assembly major 19 = 2022, ... 24 = 2027.</summary>
        public static int YearFromMajorVersion(int major) { return major + 2003; }

        /// <param name="modelFiles">One entry per loaded model; null when its path is unknown.</param>
        public static Dictionary<string, object> Build(string filePath, string title, string units,
            IList<string> modelFiles, int year, string apiVersion, bool isManage)
        {
            var models = new List<object>();
            foreach (string f in modelFiles)
            {
                models.Add(new Dictionary<string, object> { { "fileName", FileNameOf(f) }, { "path", f ?? "" } });
            }
            var d = new Dictionary<string, object>();
            d["fileName"] = FileNameOf(filePath);
            d["path"] = filePath ?? "";
            d["title"] = title ?? "";
            d["units"] = units ?? "";
            d["modelCount"] = modelFiles.Count;
            d["models"] = models;
            d["navisworksYear"] = year;
            d["apiVersion"] = apiVersion ?? "";
            d["isManage"] = isManage;
            return d;
        }

        /// <summary>Last segment of a Windows path or URL (independent of the OS running the tests).</summary>
        public static string FileNameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) { return ""; }
            return path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        }
    }
}
