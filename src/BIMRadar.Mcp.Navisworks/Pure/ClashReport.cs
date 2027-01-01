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
        public string Priority, Discipline1, Discipline2, Level, Grid;
        /// <summary>Of the test and the result, to match with the history. Equal element keys share a picture.</summary>
        public string TestId, Id, Key1, Key2;
        /// <summary>"new", "solved" or "reopened" since the last report; else null.</summary>
        public string Change;
        /// <summary>Index in <see cref="Report.Pictures"/>, -1 = none.</summary>
        public int Picture = -1;
        /// <summary>Items 1 and 2 in <see cref="Report.Model"/>, -1 = none.</summary>
        public int Part1 = -1, Part2 = -1;
        /// <summary>When the clash was first found ("yyyy-MM-dd HH:mm"), and the selection-tree paths of the items.</summary>
        public string Found, Path1, Path2;
        /// <summary>True when that side has no item any more: the element was deleted from the model.</summary>
        public bool Deleted1, Deleted2;
        /// <summary>The elements as the history remembers them; null when there is none.</summary>
        public HistoryElement Element1, Element2;
        /// <summary>Oldest first.</summary>
        public readonly List<ReportComment> Notes = new List<ReportComment>();
    }

    public sealed class ReportComment
    {
        /// <summary>Date is "yyyy-MM-dd HH:mm" or "".</summary>
        public string Author, Date, Body;
    }

    /// <summary>A priority of the project's rules; Color is "#RRGGBB" or null.</summary>
    public sealed class ReportPriority
    {
        public string Name, Color;
    }

    /// <summary>A test of the report, for its heading. The counts come from <see cref="Report.State"/>.</summary>
    public sealed class ReportTest
    {
        /// <summary>Type is the host's name; Status the host's test status. Tolerance can be null.</summary>
        public string Id, Name, Type, ToleranceMm, Status;
    }

    public sealed class Report
    {
        /// <summary>Every test asked for, also those without a listed clash, in their order.</summary>
        public readonly List<ReportTest> Tests = new List<ReportTest>();
        public string Title = "";
        public string Created = "";
        public readonly List<ReportRow> Rows = new List<ReportRow>();
        /// <summary>Set when not every result is in the report.</summary>
        public string Truncation;
        /// <summary>What the report could not say, shown in the page.</summary>
        public readonly List<string> Notes = new List<string>();
        /// <summary>JPEG files taken by <see cref="ReportPictureRun{T}"/>.</summary>
        public readonly List<byte[]> Pictures = new List<byte[]>();
        /// <summary>How many clashes have a picture; null when pictures were not asked for.</summary>
        public string PictureNote;
        /// <summary>The 3D model, made by <see cref="ReportModelRun{T}"/>; null without one.</summary>
        public ReportModel Model;
        /// <summary>Its file, packed for the page.</summary>
        public byte[] ModelBytes;
        /// <summary>What the 3D model holds and what is missing; null when it was not asked for.</summary>
        public string ModelNote;
        /// <summary>All clashes of the tests in the report, whatever the filter; null when not counted.</summary>
        public HistoryState State;
        /// <summary>Every clash of the tests in the report, listed or not, by the Monday of the week it was found.</summary>
        public readonly Dictionary<DateTime, int> FoundByWeek = new Dictionary<DateTime, int>();
        /// <summary>Clashes without a date found.</summary>
        public int Undated;

        public void AddFound(DateTime? found)
        {
            if (!found.HasValue) { Undated++; return; }
            DateTime monday = ReportWeeks.Monday(found.Value);
            int n;
            FoundByWeek.TryGetValue(monday, out n);
            FoundByWeek[monday] = n + 1;
        }

        /// <summary>Null when there is no history.</summary>
        public ReportChanges Changes;
        /// <summary>In the order of the rules, the most important first.</summary>
        public readonly List<ReportPriority> Priorities = new List<ReportPriority>();
    }

    /// <summary>Where priorities and disciplines come from. Any member can be null: the report then leaves them out.</summary>
    public sealed class ReportSources<T> where T : class
    {
        public ClashRuleSet Rules;
        /// <summary>Set when the rules file cannot be used.</summary>
        public bool RulesBroken;
        public DisciplineMap Disciplines;
        public ISetContents<T> Sets;
    }

    /// <summary>Our own HTML / XML clash report (the Clash .NET API has no report export we know of).</summary>
    public static class ClashReport
    {
        private static readonly string[] Tags =
        {
            "test", "group", "name", "status", "distanceMm", "xMm", "yMm", "zMm", "item1", "item1ElementId", "item1UniqueId",
            "item2", "item2ElementId", "item2UniqueId", "assignedTo", "comments", "priority", "discipline1", "discipline2", "level"
        };

        private static string[] Cells(ReportRow r)
        {
            return new[]
            {
                r.Test, r.Group, r.Name, r.Status, r.DistanceMm, r.X, r.Y, r.Z, r.Item1, r.Item1ElementId, r.Item1UniqueId,
                r.Item2, r.Item2ElementId, r.Item2UniqueId, r.AssignedTo, r.Comments, r.Priority, r.Discipline1, r.Discipline2, r.Level
            };
        }

        /// <summary>One self-contained page to sort and filter; see <see cref="ClashReportPage"/>.</summary>
        public static string Html(Report report) { return ClashReportPage.Html(report); }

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
        /// <summary>Pictures in a report made by a tool call.</summary>
        public const int ToolPictures = 60;

        public static Dictionary<string, object> Run(IClashStore<T> store, INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget, McpSettings settings, string folder, DateTime now, string documentTitle,
            ReportSources<T> sources = null, ReportExtras<T> extras = null)
        {
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            string format = (ReadArgs.Text(args, "format", false) ?? "html").ToLowerInvariant();
            if (format != "html" && format != "xml") { throw ClashArgs.Bad("'format' must be html or xml."); }
            object v;
            bool overwrite = args != null && args.TryGetValue("overwrite", out v) && v is bool && (bool)v;
            bool pictures = args != null && args.TryGetValue("pictures", out v) && v is bool && (bool)v;
            bool shapes = args != null && args.TryGetValue("model_3d", out v) && v is bool && (bool)v;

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
            var builder = new ClashReportBuilder<T>(store, model, cache, tests, filter, sources, documentTitle, now, budget, MaxRows);
            result["matching"] = builder.Total;
            if (dryRun)
            {
                result["note"] = refusal ?? "Preview only: nothing was written. Call again with dry_run=false to write the report.";
                return result;
            }
            if (decision != ExportPlanner.OverwriteDecision.Allowed) { throw new RpcException(ErrorCodes.Disabled, refusal); }

            builder.Read(() => true);
            Report report = builder.Report;
            if (report.Truncation != null) { result["note"] = report.Truncation; }
            if (extras != null && format == "html")
            {
                if (pictures) { TakePictures(builder, extras); }
                if (shapes) { TakeModel(builder, model, store.Units, extras); }
                ReportHistory.Apply(report, extras.History, extras.Document, only == null, new TreeElementLook<T>(model));
                if (report.PictureNote != null) { result["pictures"] = report.PictureNote; }
                if (report.ModelNote != null) { result["model3d"] = report.ModelNote; }
            }

            ReportFile.Write(path, format == "xml" ? ClashReport.Xml(report) : ClashReport.Html(report), plan.Files[0].Exists);
            result["written"] = report.Rows.Count;
            return result;
        }

        private static void TakeModel(ClashReportBuilder<T> builder, INavisModel<T> model, string units, ReportExtras<T> extras)
        {
            double? mm = LengthUnits.ToMillimetres(units);
            if (extras.Shapes == null || !mm.HasValue)
            {
                builder.Report.ModelNote = "No 3D model: shapes cannot be read here.";
                return;
            }
            var run = new ReportModelRun<T>(builder, model, extras.Shapes, mm.Value);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!run.Finished)
            {
                if (watch.ElapsedMilliseconds > extras.ModelMs) { run.StopEarly("The time limit was reached; the Report button in Navisworks has none."); }
                run.Step(() => false);
            }
        }

        /// <summary>Navisworks' main thread is held during a tool call: only a few, and not for long.</summary>
        private static void TakePictures(ClashReportBuilder<T> builder, ReportExtras<T> extras)
        {
            if (extras.Camera == null)
            {
                builder.Report.PictureNote = "No pictures: they cannot be taken here.";
                return;
            }
            using (var run = new ReportPictureRun<T>(builder, extras.Camera, ToolPictures))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!run.Finished)
                {
                    if (watch.ElapsedMilliseconds > extras.PictureMs) { run.StopEarly("The time limit for pictures was reached."); }
                    run.Step(() => false);
                }
            }
            if (builder.Report.Pictures.Count > 0)
            {
                builder.Report.PictureNote += " A report made this way has at most " + ToolPictures.ToString(CultureInfo.InvariantCulture)
                    + "; the Report button in Navisworks takes up to " + ReportPictureRun<T>.MaxPictures.ToString(CultureInfo.InvariantCulture) + ".";
            }
        }
    }

    /// <summary>What only the plugin can give a report: its history, and the camera for pictures.</summary>
    public sealed class ReportExtras<T> where T : class
    {
        public ClashHistory History;
        /// <summary>The name the history of the document is kept under.</summary>
        public string Document;
        public IPictureCamera<T> Camera;
        public int PictureMs = 30000;
        public IShapeSource<T> Shapes;
        public int ModelMs = 40000;
    }

    public static class ReportHistory
    {
        /// <summary>Adds the changes and the trend, and puts "new", "solved" or "reopened" on the rows.</summary>
        public static void Apply(Report report, ClashHistory history, string document, bool allTests, IElementLook look = null, HistoryState compareWith = null)
        {
            if (history == null || report.State == null) { return; }
            foreach (ReportRow row in report.Rows)
            {
                HistoryTest test = report.State.Tests.Find(t => t.Id == row.TestId);
                if (test == null || row.Id == null) { continue; }
                test.Info[row.Id] = new HistoryClash { Name = row.Name, One = row.Element1, Two = row.Element2 };
                int missing = (row.Deleted1 ? 1 : 0) | (row.Deleted2 ? 2 : 0);
                if (missing != 0) { test.Missing[row.Id] = missing; }
            }
            report.Changes = history.Report(document, report.State, allTests, look, compareWith);
            foreach (ReportRow row in report.Rows)
            {
                string change;
                if (report.Changes.Clashes.TryGetValue(ReportChanges.Key(row.TestId, row.Id), out change)) { row.Change = change; }
            }
        }
    }

    public static class ReportFile
    {
        /// <summary>Written beside the target first, so that a failure never leaves half a report. Without
        /// <paramref name="replace"/> the move fails if the file appeared in the meantime.</summary>
        public static void Write(string path, string text, bool replace)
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

        /// <summary>Writes a new dated file in the folder and returns its path; nothing is ever replaced.</summary>
        public static string WriteNew(string folder, DateTime now, string html)
        {
            string stem = "clash-report-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string path = Path.Combine(folder, stem + ".html");
            for (int n = 2; File.Exists(path); n++) { path = Path.Combine(folder, stem + "-" + n.ToString(CultureInfo.InvariantCulture) + ".html"); }
            Write(path, html, false);
            return path;
        }
    }
}
