using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared
{
    public sealed class AuditEntry
    {
        public DateTime TimeUtc;
        public string User;
        public string Model;
        public string Tool;
        public Dictionary<string, object> Arguments;
        public bool DryRun;
        public string Status;        // preview | applied | nothing_to_change | refused | denied | rolled_back | cancelled
        public string Summary;
        public string UndoName;
        public IList<FailureNote> RevitWarnings;   // warnings Revit raised and we dismissed (null/empty when none)

        public Dictionary<string, object> ToDictionary()
        {
            var d = new Dictionary<string, object>();
            d["time"] = TimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            d["user"] = User;
            d["model"] = Model;
            d["tool"] = Tool;
            d["arguments"] = Arguments;
            d["dryRun"] = DryRun;
            d["status"] = Status;
            d["summary"] = Summary;
            d["undoName"] = UndoName;
            if (RevitWarnings != null && RevitWarnings.Count > 0) { d["revitWarnings"] = FailureCollector.ToObjects(RevitWarnings); }
            return d;
        }
    }

    public interface IAuditSink
    {
        /// <summary>Appends one entry. Returns null on success or a short problem text (never throws).</summary>
        string Write(AuditEntry entry);
    }

    /// <summary>One JSON object per line in %LOCALAPPDATA%\BIMRadar\Mcp\audit\yyyy-MM-dd.jsonl (local date).</summary>
    public sealed class JsonlAuditLog : IAuditSink
    {
        private static readonly object Gate = new object();
        private readonly string _dir;
        private readonly Func<DateTime> _localNow;

        public JsonlAuditLog(string dir) : this(dir, () => DateTime.Now) { }

        public JsonlAuditLog(string dir, Func<DateTime> localNow)
        {
            _dir = dir;
            _localNow = localNow;
        }

        public static string DefaultDirectory()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "BIMRadar", "Mcp", "audit");
        }

        public string Write(AuditEntry entry)
        {
            try
            {
                string line = Json.Serialize(entry.ToDictionary());
                string file = Path.Combine(_dir, _localNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".jsonl");
                lock (Gate)
                {
                    Directory.CreateDirectory(_dir);
                    File.AppendAllText(file, line + "\n", new UTF8Encoding(false));
                }
                return null;
            }
            catch (Exception ex)
            {
                return "audit log could not be written (" + ex.GetType().Name + ": " + ex.Message + ")";
            }
        }
    }
}
