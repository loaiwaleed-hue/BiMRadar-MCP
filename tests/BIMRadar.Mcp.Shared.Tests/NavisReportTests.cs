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
        private sealed class FakeLook : IElementLook
        {
            public readonly HashSet<string> Deleted = new HashSet<string>(), NotLoaded = new HashSet<string>();
            public Dictionary<HistoryElement, Presence> Look(IList<HistoryElement> elements)
            {
                return elements.Distinct().ToDictionary(e => e, e => Deleted.Contains(e.Id) ? Presence.Deleted : NotLoaded.Contains(e.Id) ? Presence.FileNotLoaded : Presence.Present);
            }
        }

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

            Add("clash report: test headings, date found, selection-tree paths and deleted elements", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                store.Clashes["t1"][0].Details.Created = new DateTime(2026, 1, 1, 9, 30, 0);
                var builder = ReportBuilder(store, m, null, CA(), 100);
                builder.Read(() => true);
                Report report = builder.Report;
                Equal("Walls vs Pipes,Other", string.Join(",", report.Tests.Select(t => t.Name)), "also the test without clashes");

                ReportRow first = report.Rows[0], second = report.Rows[1], third = report.Rows[2];
                Equal("2026-01-01 09:30", first.Found, "date found");
                True(first.Path1.Contains(" / ") && !first.Deleted1 && !first.Deleted2, "path");
                True(!second.Deleted1 && second.Deleted2 && second.Path2 == null, "one side gone");
                True(third.Deleted1 && third.Deleted2, "both gone");

                var data = (Dictionary<string, object>)Json.Parse(ClashReportPage.Data(report));
                var heading = (Dictionary<string, object>)((List<object>)data["tests"])[0];
                Equal("2,0,0,0,1".Length, string.Join(",", (List<object>)heading["c"]).Length, "five counts");
                var row = (Dictionary<string, object>)((List<object>)data["rows"])[1];
                True((long)row["ti"] == 0 && row.ContainsKey("g2") && !row.ContainsKey("g1"), "marked in the page");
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
                Equal(4, html.Split(new[] { "</script>" }, StringSplitOptions.None).Length - 1, "only the four script ends of the page");
                True(!html.Contains("<img src") && !html.Contains("onerror=alert(1)>") && !html.Contains("<!--"), "no markup from data");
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

            Add("clash history: deleted elements are listed apart from solved clashes, and a file that is not loaded is neither", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    Func<int, string[], HistoryState> state = (day, results) =>
                    {
                        HistoryState s = State(Day(day), "t1", results);
                        foreach (string id in new[] { "a", "b", "c", "d" })
                        {
                            s.Tests[0].Info[id] = new HistoryClash
                            {
                                Name = "Clash " + id, One = new HistoryElement { Id = "1" + id, Name = "Roof " + id, File = "arc.rvt" },
                                Two = new HistoryElement { Id = "2" + id, Name = "Beam " + id, File = id == "c" ? "str.rvt" : "arc.rvt" }
                            };
                        }
                        return s;
                    };
                    var look = new FakeLook { Deleted = { "1a" }, NotLoaded = { "2c" } };
                    history.Report("a.nwf", state(1, new[] { "a:New", "b:New", "c:New", "d:New" }), true, look);
                    // a: element deleted; b: solved and gone; c: its file is not loaded; d: resolved
                    ReportChanges next = history.Report("a.nwf", State(Day(2), "t1", "d:Resolved"), true, look);
                    Equal("Clash a:True,Clash b:False,Clash d:False", string.Join(",", next.Events.OrderBy(e => e.Name).Select(e => e.Name + ":" + e.Deleted)), "log");
                    Equal(1, next.Waiting, "waiting");
                    HistoryEvent a = next.Events.Single(e => e.Name == "Clash a");
                    True(a.Deleted1 && !a.Deleted2 && a.One.Name == "Roof a", "which side");

                    // The history stays; the file is back and the element is gone.
                    look.NotLoaded.Clear();
                    look.Deleted.Add("2c");
                    ReportChanges later = history.Report("a.nwf", State(Day(3), "t1", "d:Resolved"), true, look);
                    Equal("0 4 2", later.Waiting + " " + later.Events.Count + " " + later.Events.Count(e => e.Deleted), "kept and asked again");
                    Equal(Day(2), later.Events.Single(e => e.Name == "Clash a").Time, "first date");

                    // Open again: taken off the list.
                    ReportChanges back = history.Report("a.nwf", State(Day(4), "t1", "b:New", "d:Resolved"), true, look);
                    True(back.Events.All(e => e.Name != "Clash b"), "reopened");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: an element whose result has no item any more is listed as deleted at once", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    history.Report("a.nwf", State(Day(1), "t1", "a:New"), true);
                    HistoryState now = State(Day(2), "t1", "a:New");
                    now.Tests[0].Missing["a"] = 2;
                    ReportChanges changes = history.Report("a.nwf", now, true);
                    True(changes.Events.Count == 1 && changes.Events[0].Deleted2 && !changes.Events[0].Deleted1, "side 2");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: compare with an older report, whatever the history holds", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    HistoryState old = State(Day(1), "t1", "a:New", "b:New");
                    old.Tests[0].Info["a"] = new HistoryClash { Name = "<x>", One = new HistoryElement { Id = "7", Name = "Roof" } };
                    string page = "<html>" + ClashHistory.SnapshotStart + ClashHistory.SnapshotJson(old) + "</script></html>";
                    HistoryState read = ClashHistory.FromReport(page);
                    Equal("<x>", read.Tests[0].Info["a"].Name, "text survives");
                    history.Report("a.nwf", State(Day(2), "t1", "a:New", "c:New"), true);
                    ReportChanges changes = history.Report("a.nwf", State(Day(3), "t1", "b:Resolved", "c:New"), true, null, read);
                    True(changes.Chosen && changes.Since == old.Time, "picked");
                    Equal("1 1 1", changes.New + " " + changes.Solved + " " + changes.Gone, "c new, b solved, a gone");
                    Throws<InvalidDataException>(() => ClashHistory.FromReport("<html></html>"));
                    HistoryState other = State(Day(4), "t9", "z:New");
                    other.Tests[0].Name = "Another";
                    Throws<InvalidDataException>(() => history.Report("a.nwf", other, true, null, read));
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: deleted elements are read back once each, without changing the history", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    Equal(0, history.Ended("a.nwf").Count, "none yet");
                    Func<int, HistoryState> state = day =>
                    {
                        HistoryState s = State(Day(day), "t1", "a:New", "b:New");
                        foreach (string id in new[] { "a", "b" })
                        {
                            s.Tests[0].Info[id] = new HistoryClash { One = new HistoryElement { Id = "7", Name = "Roof", File = "arc.rvt" }, Two = new HistoryElement { Id = id } };
                            s.Tests[0].Missing[id] = 1;
                        }
                        return s;
                    };
                    history.Report("a.nwf", state(1), true);
                    string saved = File.ReadAllText(history.PathOf("a.nwf"));
                    DeletedElement one = DeletedElement.From(history.Ended("a.nwf")).Single();
                    Equal("Roof 7 2", one.Name + " " + one.Id + " " + one.Clashes, "element");
                    Equal(saved, File.ReadAllText(history.PathOf("a.nwf")), "unchanged");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: first report, then new, solved, reopened and gone, against the last report", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    var first = history.Report("a.nwf", State(Day(1), "t1", "a:New", "b:Active", "c:Resolved", "d:New"), true);
                    True(first.Since == null && first.Note == ReportChanges.FirstReport, "first");
                    Equal(1, first.Trend.Count, "today only");

                    var next = history.Report("a.nwf", State(Day(2), "t1", "a:Approved", "b:Active", "c:Active", "e:New"), true);
                    Equal(Day(1), next.Since, "since");
                    Equal("1,1,1,1", next.New + "," + next.Solved + "," + next.Reopened + "," + next.Gone, "new, solved, reopened, gone");
                    Equal("solved", next.Clashes[ReportChanges.Key("t1", "a")], "a");
                    Equal("reopened", next.Clashes[ReportChanges.Key("t1", "c")], "c");
                    Equal("new", next.Clashes[ReportChanges.Key("t1", "e")], "e");
                    Equal(2, next.Trend.Count, "one per day");
                    Equal("3,1", next.Trend[0].Open + "," + next.Trend[0].Closed, "first day");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: the same report again the same day still shows the same changes", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    history.Report("a.nwf", State(Day(1), "t1", "a:New"), true);
                    history.Report("a.nwf", State(Day(2), "t1", "a:New", "b:New"), true);
                    var again = history.Report("a.nwf", State(Day(2).AddHours(1), "t1", "a:New", "b:New"), true);
                    True(again.Since == Day(1) && again.New == 1, "still against day 1");
                    var changed = history.Report("a.nwf", State(Day(2).AddHours(2), "t1", "a:Resolved", "b:New"), true);
                    True(changed.Since == Day(2) && changed.New == 0 && changed.Solved == 1, "against the report of this morning");
                    var later = history.Report("a.nwf", State(Day(3), "t1", "a:Resolved", "b:New"), true);
                    True(later.Since == Day(2).AddHours(2) && later.New + later.Solved == 0, "another day, nothing changed");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: a report of one test never counts the others as solved or gone, and is not remembered", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    var all = State(Day(1), "t1", "a:New", "b:New");
                    all.Add(new ClashTestEntry { Id = "t2", Name = "Two" }, Results("x:New", "y:Active"));
                    history.Report("a.nwf", all, true);
                    string saved = File.ReadAllText(history.PathOf("a.nwf"));

                    var one = history.Report("a.nwf", State(Day(2), "t1", "a:Resolved", "b:New"), false);
                    Equal("0,1,0,0", one.New + "," + one.Solved + "," + one.Reopened + "," + one.Gone, "only its own test");
                    Equal("2,1", one.Trend[0].Open + "," + one.Trend[1].Open, "trend of this test");
                    Equal(saved, File.ReadAllText(history.PathOf("a.nwf")), "unchanged");

                    var both = State(Day(3), "t1", "a:Resolved", "b:New");
                    both.Add(new ClashTestEntry { Id = "t2", Name = "Two" }, Results("x:New", "y:Active"));
                    var next = history.Report("a.nwf", both, true);
                    Equal("0,1,0,0", next.New + "," + next.Solved + "," + next.Reopened + "," + next.Gone, "against day 1");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: a test made again is matched by name, a removed test is gone, not solved", () =>
            {
                var before = State(Day(1), "old-id", "a:New");
                before.Add(new ClashTestEntry { Id = "t2", Name = "Two" }, Results("x:New", "y:Approved"));
                var changes = new ReportChanges();
                ReportChanges.Compare(before, State(Day(2), "new-id", "a:New"), true, changes);
                Equal("0,0,0,2", changes.New + "," + changes.Solved + "," + changes.Reopened + "," + changes.Gone, "counts");
            });

            Add("clash history: run counts feed the trend only, days are limited, other documents are apart", () =>
            {
                string dir = TempDir();
                try
                {
                    var history = new ClashHistory(dir);
                    for (int i = 0; i < ClashHistory.MaxDays + 5; i++) { history.RecordCounts("a.nwf", State(Day(0).AddDays(i), "t1", "a:New")); }
                    var changes = history.Report("a.nwf", State(Day(0).AddDays(300), "t1", "a:New"), true);
                    True(changes.Since == null, "a run is not a report");
                    Equal(ClashHistory.MaxDays, changes.Trend.Count, "limited");
                    Equal(1, history.Report("b.nwf", State(Day(1), "t1", "a:New"), true).Trend.Count, "apart");
                    True(history.Report(null, State(Day(1), "t1", "a:New"), true).Note.Contains("save"), "never saved");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash history: a damaged file is put aside and logged, never thrown", () =>
            {
                string dir = TempDir();
                try
                {
                    var log = new List<string>();
                    var history = new ClashHistory(dir, log.Add);
                    foreach (string bad in new[] { "{", "[]", "{\"version\":9}", "{\"version\":1,\"days\":[{\"t\":\"x\"}],\"reports\":[]}" })
                    {
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(history.PathOf("a.nwf"), bad);
                        True(history.Report("a.nwf", State(Day(1), "t1", "a:New"), true).Since == null, bad);
                        True(File.Exists(history.PathOf("a.nwf") + ".damaged"), "kept aside");
                        File.Delete(history.PathOf("a.nwf"));
                    }
                    True(log.Count >= 4, "logged");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("clash pictures: most important first, shared by element pair, limits said", () =>
            {
                FakeModel m;
                var store = PictureClashes(out m);
                var rules = new ClashRuleSet();
                rules.Priorities.Add(new ClashPriority { Name = "Top" });
                var builder = ReportBuilder(store, m, new ReportSources<Node> { Rules = rules, Sets = new FakeContents() }, CA(), 100);
                builder.Read(() => true);
                Equal(4, builder.Report.Rows.Count, "rows");
                var camera = new FakeCamera();
                using (var run = new ReportPictureRun<Node>(builder, camera, 1))
                {
                    Equal(1, run.Total, "limit");
                    while (!run.Finished) { run.Step(() => false); }
                }
                // r2 and r4 are one pair; r2 is the deepest open clash.
                Equal("-1,0,-1,0", string.Join(",", builder.Report.Rows.Select(r => r.Picture)), "shared");
                Equal("1,1,1", camera.Begun + "," + camera.Taken + "," + camera.Ended, "once each");
                True(builder.Report.PictureNote.StartsWith("2 of 4 clashes have a picture. A report holds at most 1 different"), builder.Report.PictureNote);
                var data = (Dictionary<string, object>)Json.Parse(ClashReportPage.Data(builder.Report));
                var rows = (List<object>)data["rows"];
                True(!((Dictionary<string, object>)rows[0]).ContainsKey("pi") && (long)((Dictionary<string, object>)rows[1])["pi"] == 0, "index");
                True(ClashReport.Html(builder.Report).Contains("id=\"pics\">[\"" + Convert.ToBase64String(builder.Report.Pictures[0]) + "\"]<"), "base64");
            });

            Add("clash pictures: a failing camera still gives the report, and the view is put back", () =>
            {
                FakeModel m;
                var store = PictureClashes(out m);
                foreach (FakeCamera camera in new[]
                {
                    new FakeCamera { FailBegin = true }, new FakeCamera { Fail = true }, new FakeCamera { Jpeg = new byte[] { 1, 2, 3, 4 } }
                })
                {
                    var builder = ReportBuilder(store, m, null, CA(), 100);
                    builder.Read(() => true);
                    using (var run = new ReportPictureRun<Node>(builder, camera)) { run.Step(() => true); }
                    Equal(0, builder.Report.Pictures.Count, "none");
                    Equal(1, camera.Ended, "put back");
                    True(builder.Report.PictureNote.Contains("could not be taken"), builder.Report.PictureNote);
                    True(camera.Taken <= 1, "not tried for every clash");
                }

                var cancelled = ReportBuilder(store, m, null, CA(), 100);
                cancelled.Read(() => true);
                var seen = new FakeCamera();
                using (var run = new ReportPictureRun<Node>(cancelled, seen)) { run.Step(() => false); }
                Equal(1, seen.Ended, "put back after Cancel");

                var full = ReportBuilder(store, m, null, CA(), 100);
                full.Read(() => true);
                using (var run = new ReportPictureRun<Node>(full, new FakeCamera(), 300, 12)) { while (!run.Finished) { run.Step(() => true); } }
                Equal(1, full.Report.Pictures.Count, "size limit");
                True(full.Report.PictureNote.Contains("size limit"), "said");
            });

            Add("clash export: totals and changes are of all clashes, whatever the filter; pictures only when asked", () =>
            {
                FakeModel m;
                var store = PictureClashes(out m);
                string dir = TempDir();
                try
                {
                    var camera = new FakeCamera();
                    var extras = new ReportExtras<Node> { History = new ClashHistory(Path.Combine(dir, "h")), Document = "a.nwf", Camera = camera };
                    Func<int, Dictionary<string, object>, Dictionary<string, object>> run = (day, args) =>
                    {
                        var result = ClashExport<Node>.Run(store, m, new PathCache(), args, ScanBudget.Default(), McpSettings.Closed(null, null), dir,
                            Day(day), "doc", null, extras);
                        return PageData(File.ReadAllText((string)result["path"]));
                    };
                    run(1, CA("dry_run", false));
                    Equal(0, camera.Begun, "not asked");
                    store.Clashes["t1"][0].Entry.Status = "Resolved";
                    var page = run(2, CA("dry_run", false, "status", L("New", "Active"), "pictures", true));
                    True(((List<object>)page["rows"]).Count == 2 && camera.Taken > 0, "filtered, with pictures");
                    var changes = (Dictionary<string, object>)page["changes"];
                    Equal("1,0", changes["solved"] + "," + changes["gone"], "the filter hides nothing from the history");
                    var totals = (Dictionary<string, object>)page["totals"];
                    Equal("4,2", totals["total"] + "," + totals["open"], "totals");
                }
                finally { Directory.Delete(dir, true); }
            });
        }

        private static void RegisterReportWeeks()
        {
            Add("report weeks: ISO weeks begin on Monday, also across years", () =>
            {
                Equal("2026-12-21", ReportWeeks.Key(new DateTime(2026, 12, 27, 23, 59, 0)), "Sunday belongs to the week before");
                Equal("Week 52, 21 Dec 2026", ReportWeeks.Label(new DateTime(2026, 12, 21)), "label");
                Equal("Week 53, 28 Dec 2026", ReportWeeks.Label(new DateTime(2027, 1, 1)), "53 weeks in 2026");
                Equal("Week 1, 4 Jan 2027", ReportWeeks.Label(new DateTime(2027, 1, 4)), "first of 2027");
                Equal("Week 1, 29 Dec 2025", ReportWeeks.Label(new DateTime(2025, 12, 31)), "the year of the Thursday");
            });

            Add("report weeks: every clash counted, the last saved history of a week, no open total made up", () =>
            {
                var report = new Report { Changes = new ReportChanges() };
                report.AddFound(new DateTime(2026, 12, 1, 9, 0, 0));
                report.AddFound(new DateTime(2026, 12, 3));
                report.AddFound(new DateTime(2026, 12, 22));
                report.AddFound(null);
                report.Changes.Trend.Add(new TrendPoint { Time = new DateTime(2026, 12, 7), Open = 9 });
                report.Changes.Trend.Add(new TrendPoint { Time = new DateTime(2026, 12, 11), Open = 7 });
                report.Changes.Trend.Add(new TrendPoint { Time = new DateTime(2026, 12, 23), Open = 5 });
                Equal("2026-11-30:2:-,2026-12-07:0:7,2026-12-14:0:-,2026-12-21:1:5",
                    string.Join(",", ReportWeeks.List(report).Select(w => ReportWeeks.Key(w.Monday) + ":" + w.Found + ":" + (w.Open.HasValue ? w.Open.ToString() : "-"))), "weeks");
                Equal(1, report.Undated, "no date");

                report.AddFound(new DateTime(1970, 1, 1));
                Equal(4, ReportWeeks.List(report).Count, "a date far off does not fill decades with empty weeks");
                Equal(0, ReportWeeks.List(new Report()).Count, "nothing");
            });

            Add("clash report: weeks count unlisted clashes, rows carry their week, tests without clashes stay", () =>
            {
                FakeModel m;
                var store = SampleClashes(out m);
                foreach (FakeClash c in store.Clashes["t1"]) { c.Entry.Created = c.Details.Created = new DateTime(2026, 12, 22, 8, 0, 0); }
                var builder = ReportBuilder(store, m, null, ReportChoice.Arguments(true), 100);
                builder.Read(() => true);
                var data = (Dictionary<string, object>)Json.Parse(ClashReportPage.Data(builder.Report));
                var week = (Dictionary<string, object>)((List<object>)data["weeks"]).Single();
                Equal("2026-12-21,Week 52, 21 Dec 2026,3", week["k"] + "," + week["l"] + "," + week["f"], "the resolved one too");
                var rows = (List<object>)data["rows"];
                True(rows.Count == 2 && rows.All(r => (string)((Dictionary<string, object>)r)["wk"] == "2026-12-21"), "rows");
                var tests = (List<object>)data["tests"];
                Equal(2, tests.Count, "also the test without clashes");
                Equal("0,0,0,0,0", string.Join(",", (List<object>)((Dictionary<string, object>)tests[1])["c"]), "its counts");
                Equal(0L, data["undated"], "all dated");
            });
        }

        private static void RegisterReportTheme()
        {
            Add("clash report: dark for everyone, light by choice and on paper", () =>
            {
                string html = ClashReport.Html(new Report());
                True(!html.Contains("prefers-color-scheme"), "the system setting plays no part");
                True(html.Contains("@media screen{:root{--page:#101215"), "dark on screen only, so paper stays light");
                True(html.Contains(":root[data-theme=light]{--page:#f5f6f8"), "light by choice");
                True(html.Contains("try { dark = window.localStorage.getItem(KEPT) !== 'light'; } catch (e) { }"), "read safely");
                True(html.Contains("try { window.localStorage.setItem(KEPT"), "kept safely");
            });
        }

        private static DateTime Day(int n) { return new DateTime(2026, 12, 1, 14, 10, 0).AddDays(n); }

        private static List<ClashResultEntry> Results(params string[] idStatus)
        {
            return idStatus.Select(x => new ClashResultEntry { Id = x.Split(':')[0], Status = x.Split(':')[1] }).ToList();
        }

        private static HistoryState State(DateTime time, string testId, params string[] idStatus)
        {
            var state = new HistoryState { Time = time };
            state.Add(new ClashTestEntry { Id = testId, Name = "One" }, Results(idStatus));
            return state;
        }

        /// <summary>r1, r2 and r4 open, r3 resolved; r2 and r4 are the same two elements, r2 deeper.</summary>
        private static FakeClashStore PictureClashes(out FakeModel model)
        {
            var store = SampleClashes(out model);
            Node wall = model.RootList[0].Kids[0].Kids[0], pipe = model.RootList[1].Kids[0];
            var a = store.TestList[0];
            var list = store.Clashes["t1"];
            list[1].Details = new ClashDetails<Node> { Distance = -2, Item1 = pipe, Item2 = wall.Kids[0] };
            list[2].Details = new ClashDetails<Node> { Distance = -3, Item1 = pipe };
            store.Add(a, "r4").Details = new ClashDetails<Node> { Distance = -1, Item1 = pipe, Item2 = wall.Kids[0] };
            return store;
        }

        private sealed class FakeCamera : IPictureCamera<Node>
        {
            internal int Begun, Taken, Ended;
            internal bool FailBegin, Fail;
            internal byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2 };

            public void Begin()
            {
                Begun++;
                if (FailBegin) { throw new MissingMethodException("no"); }
            }

            public byte[] Take(Node first, Node second, double[] point)
            {
                Taken++;
                if (Fail) { throw new InvalidOperationException("no"); }
                return Jpeg;
            }

            public void End() { Ended++; }
        }
    }
}
