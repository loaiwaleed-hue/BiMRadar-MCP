using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    public sealed class ReportRow
    {
        public string Test, Group, Name, Status, DistanceMm, X, Y, Z;
        public string Item1, Item1ElementId, Item1UniqueId, Item2, Item2ElementId, Item2UniqueId;
        public string AssignedTo, Comments;
    }

    public sealed class Report
    {
        public string Title = "";
        public string Created = "";
        public readonly List<ReportRow> Rows = new List<ReportRow>();
        /// <summary>Set when not every result is in the report.</summary>
        public string Truncation;
    }

    /// <summary>Our own HTML / XML clash report (the Clash .NET API has no report export we know of).</summary>
    public static class ClashReport
    {
        private static readonly string[] Headers =
        {
            "Test", "Group", "Clash", "Status", "Distance (mm)", "X (mm)", "Y (mm)", "Z (mm)", "Item 1", "Item 1 Element ID",
            "Item 1 UniqueId", "Item 2", "Item 2 Element ID", "Item 2 UniqueId", "Assigned to", "Comments"
        };

        private static readonly string[] Tags =
        {
            "test", "group", "name", "status", "distanceMm", "xMm", "yMm", "zMm", "item1", "item1ElementId", "item1UniqueId",
            "item2", "item2ElementId", "item2UniqueId", "assignedTo", "comments"
        };

        private static string[] Cells(ReportRow r)
        {
            return new[]
            {
                r.Test, r.Group, r.Name, r.Status, r.DistanceMm, r.X, r.Y, r.Z, r.Item1, r.Item1ElementId, r.Item1UniqueId,
                r.Item2, r.Item2ElementId, r.Item2UniqueId, r.AssignedTo, r.Comments
            };
        }

        public static string Html(Report report)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>").Append(Escape(report.Title)).Append("</title>\n")
              .Append("<style>body{font-family:sans-serif;font-size:13px}table{border-collapse:collapse}")
              .Append("th,td{border:1px solid #999;padding:3px 6px;vertical-align:top}th{background:#eee}</style></head><body>\n")
              .Append("<h1>").Append(Escape(report.Title)).Append("</h1>\n<p>Created ").Append(Escape(report.Created))
              .Append(", ").Append(report.Rows.Count.ToString(CultureInfo.InvariantCulture)).Append(" clash(es).</p>\n");
            if (report.Truncation != null) { sb.Append("<p><strong>").Append(Escape(report.Truncation)).Append("</strong></p>\n"); }
            sb.Append("<table>\n<tr>");
            foreach (string h in Headers) { sb.Append("<th>").Append(Escape(h)).Append("</th>"); }
            sb.Append("</tr>\n");
            foreach (ReportRow row in report.Rows)
            {
                sb.Append("<tr>");
                foreach (string cell in Cells(row)) { sb.Append("<td>").Append(Escape(cell)).Append("</td>"); }
                sb.Append("</tr>\n");
            }
            sb.Append("</table>\n</body></html>\n");
            return sb.ToString();
        }

        public static string Xml(Report report)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<clashReport title=\"").Append(Escape(report.Title))
              .Append("\" created=\"").Append(Escape(report.Created))
              .Append("\" count=\"").Append(report.Rows.Count.ToString(CultureInfo.InvariantCulture)).Append('"');
            if (report.Truncation != null) { sb.Append(" truncated=\"").Append(Escape(report.Truncation)).Append('"'); }
            sb.Append(">\n");
            foreach (ReportRow row in report.Rows)
            {
                sb.Append("  <clash>");
                string[] cells = Cells(row);
                for (int i = 0; i < cells.Length; i++)
                {
                    sb.Append('<').Append(Tags[i]).Append('>').Append(Escape(cells[i])).Append("</").Append(Tags[i]).Append('>');
                }
                sb.Append("</clash>\n");
            }
            sb.Append("</clashReport>\n");
            return sb.ToString();
        }

        /// <summary>Escapes markup and drops characters XML does not allow (they also have no place in HTML).</summary>
        public static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) { return ""; }
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '&') { sb.Append("&amp;"); }
                else if (c == '<') { sb.Append("&lt;"); }
                else if (c == '>') { sb.Append("&gt;"); }
                else if (c == '"') { sb.Append("&quot;"); }
                else if (c == '\'') { sb.Append("&#39;"); }
                else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[++i]); }
                else if (c == '\t' || c == '\n' || c == '\r' || (c >= ' ' && !char.IsSurrogate(c) && c < '\uFFFE')) { sb.Append(c); }
            }
            return sb.ToString();
        }
    }

    /// <summary>export_clash_report: read-level; writes one new file, and replaces one only with flag and setting.</summary>
    public static class ClashExport<T> where T : class
    {
        public const int MaxRows = 5000;

        public static Dictionary<string, object> Run(IClashStore<T> store, INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget, McpSettings settings, string folder, DateTime now, string documentTitle)
        {
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            string format = (ReadArgs.Text(args, "format", false) ?? "html").ToLowerInvariant();
            if (format != "html" && format != "xml") { throw ClashArgs.Bad("'format' must be html or xml."); }
            object v;
            bool overwrite = args != null && args.TryGetValue("overwrite", out v) && v is bool && (bool)v;

            IList<ClashTestEntry> tests = store.Tests();
            string only = ReadArgs.Text(args, "test", false);
            if (only != null) { tests = new[] { ClashArgs.FindTest(tests, only) }; }
            ClashFilter filter = ClashFilter.Parse(args);

            string fallback = "clash-report-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string name = ExportPlanner.SanitizeFileName(ReadArgs.Text(args, "file_name", false), fallback);
            if (name.EndsWith("." + format, StringComparison.OrdinalIgnoreCase)) { name = name.Substring(0, name.Length - format.Length - 1); }
            ExportFilePlan plan = ExportPlanner.Plan(folder, new[] { name + "." + format }, File.Exists);
            string path = plan.Files[0].Path;

            string refusal;
            ExportPlanner.OverwriteDecision decision = ExportPlanner.Decide(plan, overwrite, settings.AllowExportOverwrite, null, out refusal);
            var result = new Dictionary<string, object>
            {
                { "dryRun", dryRun }, { "path", path }, { "format", format }, { "exists", plan.Files[0].Exists }
            };
            var matching = new List<KeyValuePair<ClashTestEntry, ClashResultEntry>>();
            foreach (ClashTestEntry test in tests)
            {
                foreach (ClashResultEntry r in store.Results(test))
                {
                    if (filter.Matches(r)) { matching.Add(new KeyValuePair<ClashTestEntry, ClashResultEntry>(test, r)); }
                }
            }
            result["matching"] = matching.Count;
            if (dryRun)
            {
                result["note"] = refusal ?? "Preview only: nothing was written. Call again with dry_run=false to write the report.";
                return result;
            }
            if (decision != ExportPlanner.OverwriteDecision.Allowed) { throw new RpcException(ErrorCodes.Disabled, refusal); }

            var report = new Report { Title = "Clash report: " + documentTitle, Created = ClashQueries<T>.Time(now) };
            double mm = LengthUnits.RequireMillimetres(store.Units);
            var locator = new ItemLocator<T>(model, cache);
            foreach (var hit in matching)
            {
                if (report.Rows.Count >= MaxRows || !budget.Take()) { break; }
                report.Rows.Add(Row(store, model, locator, hit.Key, hit.Value, mm));
            }
            if (report.Rows.Count < matching.Count)
            {
                report.Truncation = "Only " + report.Rows.Count + " of " + matching.Count
                    + " clashes are listed (size or time limit). Export one test or one status at a time.";
                result["note"] = report.Truncation;
            }

            Write(path, format == "xml" ? ClashReport.Xml(report) : ClashReport.Html(report), plan.Files[0].Exists);
            result["written"] = report.Rows.Count;
            return result;
        }

        /// <summary>Written beside the target first, so that a failure never leaves half a report. Without
        /// <paramref name="replace"/> the move fails if the file appeared in the meantime.</summary>
        private static void Write(string path, string text, bool replace)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (replace && File.Exists(path)) { File.Replace(temp, path, null); }
                else { File.Move(temp, path); }
            }
            finally
            {
                if (File.Exists(temp)) { File.Delete(temp); }
            }
        }

        private static ReportRow Row(IClashStore<T> store, INavisModel<T> model, ItemLocator<T> locator,
            ClashTestEntry test, ClashResultEntry r, double mm)
        {
            ClashDetails<T> d = store.Details(r);
            var row = new ReportRow { Test = test.Name, Group = r.GroupName, Name = r.Name, Status = r.Status, AssignedTo = d.AssignedTo };
            if (d.Distance.HasValue) { row.DistanceMm = LengthUnits.Text(d.Distance.Value * mm); }
            if (d.Center != null)
            {
                row.X = LengthUnits.Text(d.Center[0] * mm);
                row.Y = LengthUnits.Text(d.Center[1] * mm);
                row.Z = LengthUnits.Text(d.Center[2] * mm);
            }
            if (d.Item1 != null) { Item(model, locator, d.Item1, out row.Item1, out row.Item1ElementId, out row.Item1UniqueId); }
            if (d.Item2 != null) { Item(model, locator, d.Item2, out row.Item2, out row.Item2ElementId, out row.Item2UniqueId); }
            var comments = new List<string>();
            try
            {
                foreach (ClashComment c in store.Comments(r)) { comments.Add((c.Author ?? "") + ": " + TextLimit.Cap(c.Body ?? "", 500)); }
            }
            catch (CommentsUnavailableException ex) { comments.Add("(" + ex.Message + ")"); }
            row.Comments = string.Join("\n", comments);
            return row;
        }

        private static void Item(INavisModel<T> model, ItemLocator<T> locator, T item, out string name, out string elementId, out string uniqueId)
        {
            Dictionary<string, object> d = ReadTools<T>.DescribeWithRevit(model, locator, item);
            name = (string)d["name"];
            elementId = null;
            uniqueId = null;
            object o;
            if (!d.TryGetValue("revit", out o)) { return; }
            var revit = (Dictionary<string, object>)o;
            if (revit.TryGetValue("elementId", out o)) { elementId = Convert.ToString(o, CultureInfo.InvariantCulture); }
            if (revit.TryGetValue("uniqueId", out o)) { uniqueId = (string)o; }
        }
    }
}
