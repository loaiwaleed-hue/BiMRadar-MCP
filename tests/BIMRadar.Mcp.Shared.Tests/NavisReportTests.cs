using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static ClashReportBuilder<Node> ReportBuilder(FakeClashStore store, FakeModel m, ReportSources<Node> sources,
            Dictionary<string, object> filter, int max)
        {
            return new ClashReportBuilder<Node>(store, m, new PathCache(), store.Tests(), ClashFilter.Parse(filter), sources, "doc",
                new DateTime(2026, 1, 2, 3, 4, 5), ScanBudget.Default(), max);
        }

        /// <summary>The JSON inside the data element of a report page.</summary>
        private static Dictionary<string, object> PageData(string html)
        {
            const string open = "<script type=\"application/json\" id=\"data\">";
            int from = html.IndexOf(open, StringComparison.Ordinal) + open.Length;
            return (Dictionary<string, object>)Json.Parse(html.Substring(from, html.IndexOf("</script>", from, StringComparison.Ordinal) - from));
        }

        private static void RegisterClashReport()
        {
            Add("clash report: rows with priority, disciplines, level, comments and ids", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                store.Clashes["t1"][0].Comments.Add(new ClashComment { Author = "b", Body = "newer", Created = new DateTime(2026, 2, 1) });
                store.Clashes["t1"][0].Comments.Add(new ClashComment { Author = "a", Body = "older", Created = new DateTime(2026, 1, 1, 9, 30, 0) });
                var rules = new ClashRuleSet();
                rules.Priorities.Add(new ClashPriority { Name = "Top", Color = "#FF0000" });
                rules.Priorities.Add(new ClashPriority { Name = "Low", Color = "red;x" });
                rules.Tests.Add(new ClashTestOverride { Test = "Walls vs Pipes", Priority = "Low" });
                var map = new DisciplineMap();
                foreach (ModelEntry<Node> entry in m.Models) { map.Set(entry.FileName, "D-" + DisciplineMap.ModelName(entry.FileName)); }
                var builder = ReportBuilder(store, m, new ReportSources<Node> { Rules = rules, Disciplines = map, Sets = new FakeContents() }, CA(), 100);
                Equal(3, builder.Total, "total");
                int pieces = 0;
                while (!builder.Finished) { builder.Read(() => false); pieces++; }
                True(pieces >= 3, "in pieces");

                ReportRow row = builder.Report.Rows[0];
                Equal("Low", row.Priority, "priority from the rules");
                Equal("-152.4", row.DistanceMm, "signed distance in mm");
                Equal("316065", row.Item1ElementId, "Revit id");
                Equal("Level 1", row.Level, "level");
                Equal("A-1", row.Grid, "grid");
                True(row.Discipline1 != null && row.Discipline2 != null && row.Discipline1 != row.Discipline2, "disciplines");
                Equal("older,newer", string.Join(",", row.Notes.Select(n => n.Body)), "oldest first");
                Equal("2026-01-01 09:30", row.Notes[0].Date, "date");
                Equal("#FF0000", builder.Report.Priorities[0].Color, "color");
                Equal(null, builder.Report.Priorities[1].Color, "a color that is not #RRGGBB is left out");
                Equal(null, builder.Report.Truncation, "all there");
            });

            Add("clash report: open only and the row limit", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                var open = ReportBuilder(store, m, null, ReportChoice.Arguments(true), 100);
                open.Read(() => true);
                Equal(2, open.Report.Rows.Count, "resolved left out");
                Equal(null, ReportChoice.Limit(open.Report, open.Total), "no limit hit");

                var cut = ReportBuilder(store, m, null, ReportChoice.Arguments(false), 2);
                cut.Read(() => true);
                True(cut.Finished && cut.Report.Truncation.Contains("2 of 3"), "said");
                True(ReportChoice.Limit(cut.Report, cut.Total).Contains("one test at a time"), "one test offered");
            });

            Add("clash report: untrusted text cannot leave the data element or become markup", () =>
            {
                const string nasty = "</script><img src=x onerror=alert(1)><!-- \u2028\u2029 & \"q\" 'a' \\ ";
                var report = new Report { Title = nasty, Created = "now", Truncation = nasty };
                var row = new ReportRow { Test = nasty, Name = nasty, AssignedTo = nasty, Item1 = nasty, Item1ElementId = "7", DistanceMm = "-3.5" };
                row.Notes.Add(new ReportComment { Author = nasty, Date = "", Body = nasty });
                report.Rows.Add(row);
                report.Notes.Add(nasty);
                string html = ClashReport.Html(report);

                string data = ClashReportPage.Data(report);
                True(data.IndexOfAny(new[] { '<', '>', '&', '\u2028', '\u2029' }) < 0, "escaped");
                Equal(2, html.Split(new[] { "</script>" }, StringSplitOptions.None).Length - 1, "only the two script ends of the page");
                True(!html.Contains("<img") && !html.Contains("<!--"), "no markup from data");
                True(!html.Contains("innerHTML") && !html.Contains("insertAdjacentHTML") && !html.Contains("document.write"), "text only");
                True(!html.Contains("http://") && !html.Contains("https://") && !html.Contains(" src=\""), "nothing is loaded");

                var parsed = (Dictionary<string, object>)((List<object>)PageData(html)["rows"])[0];
                Equal(nasty, parsed["n"], "read back unchanged");
                Equal(-3.5, parsed["d"], "a number");
            });

            Add("clash report: a new file never replaces one", () =>
            {
                string dir = TempDir();
                try
                {
                    var now = new DateTime(2026, 1, 2, 3, 4, 5);
                    string first = ReportFile.WriteNew(dir, now, "one");
                    string second = ReportFile.WriteNew(dir, now, "two");
                    True(first != second && File.ReadAllText(first) == "one", "both kept");
                    Equal(2, Directory.GetFiles(dir).Length, "no temp left");
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
