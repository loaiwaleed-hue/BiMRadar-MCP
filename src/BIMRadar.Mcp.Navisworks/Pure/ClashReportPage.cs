using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The HTML report: one file with its data, pictures, style and script, so that it can be mailed and opened offline.
    /// The data is escaped JSON and the script puts it on the page as text only: names and comments are not trusted.
    /// Pictures are our own JPEG bytes, written as base64 here and checked again by the script.
    /// The style and script are in ClashReportAssets.cs.
    /// </summary>
    public static partial class ClashReportPage
    {
        public static string Html(Report report)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n")
              .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'\">\n")
              .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
              .Append("<title>").Append(ClashReport.Escape(report.Title)).Append("</title>\n<style>").Append(Style).Append("</style></head>\n")
              .Append(Body)
              .Append("<script type=\"application/json\" id=\"data\">").Append(Data(report)).Append("</script>\n")
              .Append(report.State == null ? "" : ClashHistory.SnapshotStart + ClashHistory.SnapshotJson(report.State) + "</script>\n")
              .Append("<script type=\"application/json\" id=\"pics\">[");
            for (int i = 0; i < report.Pictures.Count; i++)
            {
                // Base64 has no character that could end the string or the element.
                if (i > 0) { sb.Append(','); }
                sb.Append('"').Append(Convert.ToBase64String(report.Pictures[i])).Append('"');
            }
            sb.Append("]</script>\n<script type=\"text/plain\" id=\"glb\">");
            if (report.ModelBytes != null) { sb.Append(Convert.ToBase64String(report.ModelBytes)); }
            sb.Append("</script>\n<script>").Append(Script).Append("</script>\n</body></html>\n");
            return sb.ToString();
        }

        /// <summary>
        /// JSON that cannot end its script element: '&lt;', '&gt;' and '&amp;' only occur inside strings and are written as
        /// \u escapes. The serializer already does so for U+2028 and U+2029.
        /// </summary>
        public static string Data(Report report)
        {
            var priorities = new List<object>();
            foreach (ReportPriority p in report.Priorities)
            {
                priorities.Add(new Dictionary<string, object> { { "n", p.Name }, { "c", ClashRuleSet.IsColor(p.Color) ? p.Color : null } });
            }
            var rows = new List<object>(report.Rows.Count);
            foreach (ReportRow r in report.Rows)
            {
                var comments = new List<object>();
                foreach (ReportComment c in r.Notes)
                {
                    comments.Add(new Dictionary<string, object> { { "a", c.Author }, { "w", c.Date }, { "b", c.Body } });
                }
                var row = new Dictionary<string, object>
                {
                    { "t", r.Test }, { "n", r.Name }, { "g", r.Group }, { "s", r.Status }, { "p", r.Priority }, { "a", r.AssignedTo },
                    { "d1", r.Discipline1 }, { "d2", r.Discipline2 },
                    { "i1", r.Item1 }, { "e1", r.Item1ElementId }, { "u1", r.Item1UniqueId },
                    { "i2", r.Item2 }, { "e2", r.Item2ElementId }, { "u2", r.Item2UniqueId },
                    { "lv", r.Level }, { "d", Number(r.DistanceMm) }, { "x", r.X }, { "y", r.Y }, { "z", r.Z }, { "gr", r.Grid }, { "cm", comments }
                };
                if (r.Change != null) { row["ch"] = r.Change; }
                int test = report.Tests.FindIndex(t => t.Id == r.TestId);
                if (test >= 0) { row["ti"] = test; }
                if (r.Found != null) { row["df"] = r.Found; }
                DateTime found;
                if (DateTime.TryParseExact(r.Found, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out found))
                {
                    row["wk"] = ReportWeeks.Key(found);
                }
                if (r.Path1 != null) { row["k1"] = r.Path1; }
                if (r.Path2 != null) { row["k2"] = r.Path2; }
                if (r.Deleted1) { row["g1"] = true; }
                if (r.Deleted2) { row["g2"] = true; }
                if (report.Model != null && (r.Part1 >= 0 || r.Part2 >= 0))
                {
                    row["m"] = new List<object> { r.Part1, r.Part2 };
                    double[] at = ReportModelRun<object>.PointM(r);
                    if (at != null) { row["at"] = new List<object> { Math.Round(at[0] - report.Model.Origin[0], 3), Math.Round(at[1] - report.Model.Origin[1], 3), Math.Round(at[2] - report.Model.Origin[2], 3) }; }
                }
                if (r.Picture >= 0 && r.Picture < report.Pictures.Count) { row["pi"] = r.Picture; }
                rows.Add(row);
            }
            var data = new Dictionary<string, object>
            {
                { "title", report.Title }, { "created", report.Created }, { "truncation", report.Truncation },
                { "notes", new List<object>(report.Notes.ToArray()) }, { "statuses", new List<object>(ClashStatus.All) },
                { "priorities", priorities }, { "pictureNote", report.PictureNote }, { "modelNote", report.ModelNote }, { "clashing", report.Model == null ? 0 : report.Model.Clashing }, { "tests", Tests(report) }, { "weeks", Weeks(report) },
                { "undated", report.Undated }, { "rows", rows }
            };
            if (report.State != null) { data["totals"] = Totals(report.State); }
            if (report.Changes != null)
            {
                data["changes"] = Changes(report.Changes);
                data["ended"] = Ended(report.Changes);
                data["waiting"] = report.Changes.Waiting;
            }
            return Json.Serialize(data).Replace("<", "\\u003c").Replace(">", "\\u003e").Replace("&", "\\u0026");
        }

        private static object Tests(Report report)
        {
            var tests = new List<object>();
            foreach (ReportTest t in report.Tests)
            {
                var counts = new List<object>();
                HistoryTest now = report.State == null ? null : report.State.Tests.Find(s => s.Id == t.Id);
                if (now != null) { foreach (int n in now.Counts) { counts.Add(n); } }
                tests.Add(new Dictionary<string, object>
                {
                    { "n", t.Name }, { "ty", t.Type }, { "tol", t.ToleranceMm }, { "st", t.Status }, { "c", counts }
                });
            }
            return tests;
        }

        private static object Weeks(Report report)
        {
            var weeks = new List<object>();
            foreach (ReportWeek w in ReportWeeks.List(report))
            {
                weeks.Add(new Dictionary<string, object>
                {
                    { "k", ReportWeeks.Key(w.Monday) }, { "l", ReportWeeks.Label(w.Monday) }, { "f", w.Found }, { "o", w.Open }
                });
            }
            return weeks;
        }

        private static object Totals(HistoryState state)
        {
            int total = 0, open = 0;
            foreach (HistoryTest t in state.Tests)
            {
                total += t.Total;
                open += t.OpenCount;
            }
            return new Dictionary<string, object> { { "tests", state.Tests.Count }, { "total", total }, { "open", open } };
        }

        private static object Changes(ReportChanges c)
        {
            return new Dictionary<string, object>
            {
                { "since", c.Since.HasValue ? Day(c.Since.Value) + ", " + c.Since.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : null },
                { "note", c.Note }, { "chosen", c.Chosen }, { "leftOut", c.LeftOut }, { "new", c.New }, { "solved", c.Solved }, { "reopened", c.Reopened }, { "gone", c.Gone }
            };
        }

        private static object Ended(ReportChanges changes)
        {
            var list = new List<object>();
            foreach (HistoryEvent e in changes.Events)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "w", Day(e.Time) }, { "t", e.Test }, { "n", e.Name }, { "d1", e.Deleted1 }, { "d2", e.Deleted2 },
                    { "a", Side(e.One) }, { "b", Side(e.Two) }
                });
            }
            return list;
        }

        private static object Side(HistoryElement e)
        {
            return e == null ? null : new Dictionary<string, object> { { "i", e.Id }, { "n", e.Name }, { "f", e.File } };
        }

        private static string Day(DateTime time) { return time.ToString("d MMM yyyy", CultureInfo.InvariantCulture); }

        private static object Number(string text)
        {
            double d;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (object)d : null;
        }
    }
}
