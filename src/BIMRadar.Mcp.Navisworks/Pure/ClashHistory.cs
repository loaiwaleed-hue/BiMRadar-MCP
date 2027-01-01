using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One test as it is now: how many clashes have each status, and which ids are open and closed.</summary>
    public sealed class HistoryTest
    {
        public string Id, Name;
        /// <summary>In the order of <see cref="ClashStatus.All"/>; a status nobody knows counts as Active (still open).</summary>
        public readonly int[] Counts = new int[ClashStatus.All.Length];
        public readonly HashSet<string> Open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Closed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>By clash id: what is known about clashes a report listed.</summary>
        public readonly Dictionary<string, HistoryClash> Info = new Dictionary<string, HistoryClash>(StringComparer.OrdinalIgnoreCase);
        /// <summary>By clash id: which sides have no item now (1, 2 or 3 for both).</summary>
        public readonly Dictionary<string, int> Missing = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public void Add(string id, string status)
        {
            int at = Array.FindIndex(ClashStatus.All, s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase));
            Counts[at < 0 ? 1 : at]++;
            if (!string.IsNullOrEmpty(id)) { (ClashSplit.IsOpen(status) ? Open : Closed).Add(id); }
        }

        public int Total { get { int n = 0; foreach (int c in Counts) { n += c; } return n; } }
        public int OpenCount { get { return Counts[0] + Counts[1] + Counts[2]; } }
    }

    /// <summary>The tests of a report, or of the whole document, at one time.</summary>
    public sealed class HistoryState
    {
        public DateTime Time;
        public readonly List<HistoryTest> Tests = new List<HistoryTest>();

        public HistoryTest Add(ClashTestEntry test, IEnumerable<ClashResultEntry> results)
        {
            var t = new HistoryTest { Id = test.Id, Name = test.Name };
            foreach (ClashResultEntry r in results) { t.Add(r.Id, r.Status); }
            Tests.Add(t);
            return t;
        }

        public static HistoryState Read<T>(IClashStore<T> store, DateTime now) where T : class
        {
            var state = new HistoryState { Time = now };
            foreach (ClashTestEntry test in store.Tests()) { state.Add(test, store.Results(test)); }
            return state;
        }
    }

    public sealed class TrendPoint
    {
        public DateTime Time;
        public int Open, Closed;
    }

    /// <summary>What is different from the last report of all tests. All numbers come from statuses Navisworks set.</summary>
    public sealed class ReportChanges
    {
        /// <summary>When the report compared with was made; null when there is nothing to compare with.</summary>
        public DateTime? Since;
        /// <summary>Compared with a report the user picked, not with the last one.</summary>
        public bool Chosen;
        /// <summary>Tests the picked report did not have; they are left out of the comparison.</summary>
        public int LeftOut;
        /// <summary>Why there is nothing to compare with.</summary>
        public string Note;
        public int New, Solved, Reopened, Gone;
        /// <summary>By <see cref="Key"/>: "new", "solved" or "reopened".</summary>
        public readonly Dictionary<string, string> Clashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>One per day, oldest first.</summary>
        public readonly List<TrendPoint> Trend = new List<TrendPoint>();
        /// <summary>Clashes ended since the history began, newest first; and how many wait for their file to be loaded.</summary>
        public readonly List<HistoryEvent> Events = new List<HistoryEvent>();
        public int Waiting;

        public const string FirstReport = "First report: changes show from the next one on.";

        public static string Key(string testId, string clashId) { return testId + "|" + clashId; }

        /// <summary>Only the tests in <paramref name="now"/> are compared, and with <paramref name="allTests"/> also the
        /// clashes of tests that are gone.</summary>
        public static void Compare(HistoryState before, HistoryState now, bool allTests, ReportChanges into)
        {
            var used = new HashSet<HistoryTest>();
            foreach (HistoryTest test in now.Tests)
            {
                HistoryTest old = before.Tests.Find(t => t.Id == test.Id && !used.Contains(t))
                    // A test that was made again has a new id.
                    ?? before.Tests.Find(t => string.Equals(t.Name, test.Name, StringComparison.Ordinal) && !used.Contains(t)
                        && !now.Tests.Exists(n => n.Id == t.Id));
                if (old != null) { used.Add(old); }
                foreach (string id in test.Open)
                {
                    if (old != null && old.Open.Contains(id)) { continue; }
                    if (old != null && old.Closed.Contains(id)) { into.Reopened++; into.Clashes[Key(test.Id, id)] = "reopened"; }
                    else { into.New++; into.Clashes[Key(test.Id, id)] = "new"; }
                }
                foreach (string id in test.Closed)
                {
                    if (old != null && old.Closed.Contains(id)) { continue; }
                    if (old != null && old.Open.Contains(id)) { into.Solved++; into.Clashes[Key(test.Id, id)] = "solved"; }
                    else { into.New++; into.Clashes[Key(test.Id, id)] = "new"; }
                }
                if (old == null) { continue; }
                foreach (string id in old.Open) { if (!test.Open.Contains(id) && !test.Closed.Contains(id)) { into.Gone++; } }
                foreach (string id in old.Closed) { if (!test.Open.Contains(id) && !test.Closed.Contains(id)) { into.Gone++; } }
            }
            if (!allTests) { return; }
            foreach (HistoryTest old in before.Tests)
            {
                if (!used.Contains(old)) { into.Gone += old.Open.Count + old.Closed.Count; }
            }
        }
    }

    /// <summary>
    /// A small history per Navisworks document, in one file: the status counts of each test, one entry per day, and the
    /// clash ids of the last two reports of all tests. A file that cannot be read is put aside and a new one started:
    /// it never stops a report.
    /// </summary>
    public sealed class ClashHistory
    {
        public const int MaxDays = 200, MaxEvents = 2000;
        private const int Version = 1;
        private const long MaxFileBytes = 100L * 1024 * 1024;
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";

        private sealed class Day
        {
            internal DateTime Time;
            internal readonly Dictionary<string, int[]> Tests = new Dictionary<string, int[]>(StringComparer.Ordinal);
        }

        private sealed class Data
        {
            internal readonly List<Day> Days = new List<Day>();
            /// <summary>Oldest first, at most two.</summary>
            internal readonly List<HistoryState> Reports = new List<HistoryState>();
            internal readonly List<HistoryEvent> Events = new List<HistoryEvent>();
            /// <summary>Gone, but an element's file was not loaded: asked again at the next report.</summary>
            internal readonly List<HistoryEvent> Waiting = new List<HistoryEvent>();
        }

        private readonly string _root;
        private readonly Action<string> _log;

        public ClashHistory(string root, Action<string> log = null)
        {
            _root = root;
            _log = log ?? (s => { });
        }

        public static string DefaultRoot()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMRadar", "Mcp", "clash-history");
        }

        public string PathOf(string document) { return Path.Combine(_root, BIMRadar.Mcp.Shared.Clashes.ClashFeedStore.Hash(document) + ".json"); }

        /// <summary>
        /// The changes since the last report of all tests, and the trend. A report of all tests
        /// (<paramref name="allTests"/>) is then remembered; a report of one test changes nothing, so that it cannot
        /// make the next report count wrongly. How the rows are filtered plays no part.
        /// </summary>
        public ReportChanges Report(string document, HistoryState now, bool allTests, IElementLook look = null, HistoryState compareWith = null)
        {
            var changes = new ReportChanges();
            if (string.IsNullOrEmpty(document))
            {
                changes.Note = "No changes shown: save the Navisworks file first.";
                return changes;
            }
            Data data = Load(document);
            HistoryState last = data.Reports.Count == 0 ? null : data.Reports[data.Reports.Count - 1];
            // The same report written again the same day (say, now with pictures) is compared like the first time.
            bool again = last != null && last.Time.Date == now.Time.Date && Same(last, now, allTests);
            HistoryState before = again ? (data.Reports.Count > 1 ? data.Reports[0] : null) : last;
            if (before == null) { changes.Note = ReportChanges.FirstReport; }
            else
            {
                changes.Since = before.Time;
                ReportChanges.Compare(before, now, allTests, changes);
            }

            if (allTests)
            {
                Remember(data, last, again ? null : last, now, look);
                if (!again)
                {
                    if (last != null && last.Time.Date == now.Time.Date) { data.Reports.RemoveAt(data.Reports.Count - 1); }
                    data.Reports.Add(now);
                    while (data.Reports.Count > 2) { data.Reports.RemoveAt(0); }
                }
                AddDay(data, now);
                Save(document, data);
            }
            Trend(data, now, allTests, changes);
            if (compareWith != null) { Against(compareWith, now, look, changes); }
            else { changes.Events.AddRange(data.Events); }
            changes.Events.Sort((a, b) => b.Time.CompareTo(a.Time));
            changes.Waiting = data.Waiting.Count;
            return changes;
        }

        /// <summary>The changes since a picked report instead; the history itself is not touched by it.</summary>
        private void Against(HistoryState before, HistoryState now, IElementLook look, ReportChanges into)
        {
            // A test only one of the two reports has says nothing about changes.
            var both = new HistoryState { Time = now.Time };
            var old = new HistoryState { Time = before.Time };
            into.LeftOut = 0;
            foreach (HistoryTest t in now.Tests)
            {
                HistoryTest o = before.Tests.Find(x => x.Id == t.Id) ?? before.Tests.Find(x => string.Equals(x.Name, t.Name, StringComparison.Ordinal));
                if (o == null || old.Tests.Contains(o)) { into.LeftOut++; continue; }
                both.Tests.Add(t);
                old.Tests.Add(o);
            }
            if (both.Tests.Count == 0) { throw new InvalidDataException("The picked report has none of these tests. Pick a report of the same Navisworks file."); }
            into.Clashes.Clear();
            into.New = into.Solved = into.Reopened = into.Gone = 0;
            into.Note = null;
            into.Chosen = true;
            into.Since = before.Time;
            ReportChanges.Compare(old, both, false, into);
            var picked = new Data();
            Remember(picked, old, old, both, look);
            into.Events.AddRange(picked.Events);
            into.Waiting = picked.Waiting.Count;
        }

        /// <summary>The state a report carries, so that a later one can be compared with it.</summary>
        public static string SnapshotJson(HistoryState state)
        {
            return Json.Serialize(StateJson(state)).Replace("<", "\\u003c").Replace(">", "\\u003e").Replace("&", "\\u0026");
        }

        public const string SnapshotStart = "<script type=\"application/json\" id=\"snapshot\">";

        /// <summary>The state inside an HTML report; says why when there is none.</summary>
        public static HistoryState FromReport(string html)
        {
            int at = html.IndexOf(SnapshotStart, StringComparison.Ordinal);
            int end = at < 0 ? -1 : html.IndexOf("</script>", at, StringComparison.Ordinal);
            if (end < 0) { throw new InvalidDataException("This report was made by an older BIMRadar and holds nothing to compare with."); }
            at += SnapshotStart.Length;
            try { return State((Dictionary<string, object>)Json.Parse(html.Substring(at, end - at))); }
            catch (Exception ex) { throw new InvalidDataException("The report could not be read: " + ex.Message); }
        }

        private static Dictionary<string, object> StateJson(HistoryState r)
        {
            var tests = new List<object>();
            foreach (HistoryTest t in r.Tests)
            {
                var open = new List<object>();
                var closed = new List<object>();
                foreach (string id in t.Open) { open.Add(id); }
                foreach (string id in t.Closed) { closed.Add(id); }
                var info = new Dictionary<string, object>();
                foreach (var clash in t.Info) { info[clash.Key] = new List<object> { clash.Value.Name, Json1(clash.Value.One), Json1(clash.Value.Two) }; }
                tests.Add(new Dictionary<string, object> { { "id", t.Id }, { "name", t.Name }, { "open", open }, { "closed", closed }, { "info", info } });
            }
            return new Dictionary<string, object> { { "t", Time(r.Time) }, { "tests", tests } };
        }

        private static HistoryState State(Dictionary<string, object> r)
        {
            var state = new HistoryState { Time = Time(r["t"]) };
            foreach (Dictionary<string, object> t in (List<object>)r["tests"])
            {
                var test = new HistoryTest { Id = (string)t["id"], Name = (string)t["name"] };
                foreach (string id in (List<object>)t["open"]) { test.Open.Add(id); }
                foreach (string id in (List<object>)t["closed"]) { test.Closed.Add(id); }
                object info;
                if (t.TryGetValue("info", out info))
                {
                    foreach (var clash in (Dictionary<string, object>)info)
                    {
                        var values = (List<object>)clash.Value;
                        test.Info[clash.Key] = new HistoryClash { Name = values[0] as string, One = Element(values[1]), Two = Element(values[2]) };
                    }
                }
                state.Tests.Add(test);
            }
            return state;
        }

        /// <summary>What ended: into the log as deleted or solved, or waiting when that cannot be told yet.</summary>
        private void Remember(Data data, HistoryState last, HistoryState compare, HistoryState now, IElementLook look)
        {
            // What an earlier report knew and this one did not list is kept.
            if (last != null)
            {
                foreach (HistoryTest t in now.Tests)
                {
                    HistoryTest old = last.Tests.Find(o => o.Id == t.Id);
                    if (old == null) { continue; }
                    foreach (var info in old.Info)
                    {
                        HistoryClash mine;
                        if (!t.Info.TryGetValue(info.Key, out mine)) { if (t.Open.Contains(info.Key) || t.Closed.Contains(info.Key)) { t.Info[info.Key] = info.Value; } }
                        else
                        {
                            mine.One = mine.One ?? info.Value.One;
                            mine.Two = mine.Two ?? info.Value.Two;
                        }
                    }
                }
            }

            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (HistoryTest t in now.Tests)
            {
                foreach (string id in t.Open) { if (!t.Missing.ContainsKey(id)) { open.Add(ReportChanges.Key(t.Id, id)); } }
                // Still listed, but an element has no item any more.
                foreach (var missing in t.Missing) { Log(data, Event(now.Time, t, missing.Key, (missing.Value & 1) != 0, (missing.Value & 2) != 0)); }
            }

            var gone = new List<HistoryEvent>(data.Waiting);
            data.Waiting.Clear();
            if (compare != null)
            {
                foreach (HistoryTest old in compare.Tests)
                {
                    HistoryTest test = now.Tests.Find(t => t.Id == old.Id) ?? now.Tests.Find(t => string.Equals(t.Name, old.Name, StringComparison.Ordinal));
                    foreach (string id in old.Open)
                    {
                        if (test != null && test.Open.Contains(id)) { continue; }
                        if (test != null && test.Closed.Contains(id))
                        {
                            if (!test.Missing.ContainsKey(id)) { Log(data, Event(now.Time, test, id, false, false)); }
                        }
                        else { gone.Add(Event(now.Time, old, id, false, false)); }
                    }
                }
            }
            gone.RemoveAll(e => open.Contains(ReportChanges.Key(e.TestId, e.ClashId)));

            var ask = new List<HistoryElement>();
            foreach (HistoryEvent e in gone)
            {
                if (e.One != null) { ask.Add(e.One); }
                if (e.Two != null) { ask.Add(e.Two); }
            }
            Dictionary<HistoryElement, Presence> found = look == null || ask.Count == 0 ? null : look.Look(ask);
            foreach (HistoryEvent e in gone)
            {
                Presence one, two;
                if (found == null || e.One == null || e.Two == null || !found.TryGetValue(e.One, out one) || !found.TryGetValue(e.Two, out two)) { continue; } // cannot be told: only counted
                e.Deleted1 = one == Presence.Deleted;
                e.Deleted2 = two == Presence.Deleted;
                if (!e.Deleted && (one == Presence.FileNotLoaded || two == Presence.FileNotLoaded))
                {
                    if (data.Waiting.Count < MaxEvents) { data.Waiting.Add(e); }
                    continue;
                }
                // A test that was removed solves nothing.
                if (!e.Deleted && !now.Tests.Exists(t => t.Id == e.TestId || string.Equals(t.Name, e.Test, StringComparison.Ordinal))) { continue; }
                e.Time = now.Time;
                Log(data, e);
            }

            // Open again: it did not end after all.
            data.Events.RemoveAll(e => open.Contains(ReportChanges.Key(e.TestId, e.ClashId)));
            while (data.Events.Count > MaxEvents) { data.Events.RemoveAt(0); }
        }

        private static HistoryEvent Event(DateTime time, HistoryTest test, string id, bool deleted1, bool deleted2)
        {
            HistoryClash info;
            test.Info.TryGetValue(id, out info);
            return new HistoryEvent
            {
                Time = time, TestId = test.Id, ClashId = id, Test = test.Name, Name = info == null ? null : info.Name,
                One = info == null ? null : info.One, Two = info == null ? null : info.Two, Deleted1 = deleted1, Deleted2 = deleted2
            };
        }

        /// <summary>Once per clash; the first date stays, unless it turns from solved into deleted.</summary>
        private static void Log(Data data, HistoryEvent e)
        {
            int at = data.Events.FindIndex(o => o.TestId == e.TestId && string.Equals(o.ClashId, e.ClashId, StringComparison.OrdinalIgnoreCase));
            if (at < 0) { data.Events.Add(e); }
            else if (e.Deleted && !data.Events[at].Deleted)
            {
                e.One = e.One ?? data.Events[at].One;
                e.Two = e.Two ?? data.Events[at].Two;
                data.Events[at] = e;
            }
        }

        private static object Json1(HistoryElement e)
        {
            return e == null ? null : new List<object> { e.Id, e.Name, e.File, e.Guid, e.Path };
        }

        private static HistoryElement Element(object json)
        {
            var list = json as List<object>;
            return list == null || list.Count < 5 ? null
                : new HistoryElement { Id = list[0] as string, Name = list[1] as string, File = list[2] as string, Guid = list[3] as string, Path = list[4] as string };
        }

        private static List<object> EventsJson(List<HistoryEvent> events)
        {
            var list = new List<object>();
            foreach (HistoryEvent e in events)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "t", Time(e.Time) }, { "test", e.TestId }, { "clash", e.ClashId }, { "tn", e.Test }, { "n", e.Name },
                    { "one", Json1(e.One) }, { "two", Json1(e.Two) }, { "d1", e.Deleted1 }, { "d2", e.Deleted2 }
                });
            }
            return list;
        }

        private static void ReadEvents(Dictionary<string, object> root, string key, List<HistoryEvent> into)
        {
            object list;
            if (!root.TryGetValue(key, out list)) { return; }
            foreach (Dictionary<string, object> e in (List<object>)list)
            {
                into.Add(new HistoryEvent
                {
                    Time = Time(e["t"]), TestId = (string)e["test"], ClashId = (string)e["clash"], Test = e["tn"] as string, Name = e["n"] as string,
                    One = Element(e["one"]), Two = Element(e["two"]), Deleted1 = true.Equals(e["d1"]), Deleted2 = true.Equals(e["d2"])
                });
            }
        }

        /// <summary>The clashes that ended, newest first, as the last report left them. Changes nothing.</summary>
        public List<HistoryEvent> Ended(string document)
        {
            if (string.IsNullOrEmpty(document) || !File.Exists(PathOf(document))) { return new List<HistoryEvent>(); }
            List<HistoryEvent> events = Load(document).Events;
            events.Sort((a, b) => b.Time.CompareTo(a.Time));
            return events;
        }

        /// <summary>Counts for the trend only, for example after tests were run.</summary>
        public void RecordCounts(string document, HistoryState now)
        {
            if (string.IsNullOrEmpty(document)) { return; }
            Data data = Load(document);
            AddDay(data, now);
            Save(document, data);
        }

        private static bool Same(HistoryState last, HistoryState now, bool allTests)
        {
            if (allTests && last.Tests.Count != now.Tests.Count) { return false; }
            foreach (HistoryTest t in now.Tests)
            {
                HistoryTest old = last.Tests.Find(o => o.Id == t.Id);
                if (old == null || !old.Open.SetEquals(t.Open) || !old.Closed.SetEquals(t.Closed)) { return false; }
            }
            return true;
        }

        private static void AddDay(Data data, HistoryState now)
        {
            var day = new Day { Time = now.Time };
            foreach (HistoryTest t in now.Tests) { day.Tests[t.Id] = t.Counts; }
            data.Days.RemoveAll(d => d.Time.Date == now.Time.Date);
            data.Days.Add(day);
            data.Days.Sort((a, b) => a.Time.CompareTo(b.Time));
            while (data.Days.Count > MaxDays) { data.Days.RemoveAt(0); }
        }

        private static void Trend(Data data, HistoryState now, bool allTests, ReportChanges into)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (HistoryTest t in now.Tests) { ids.Add(t.Id); }
            foreach (Day day in data.Days)
            {
                if (day.Time.Date >= now.Time.Date) { continue; }
                var point = new TrendPoint { Time = day.Time };
                bool any = false;
                foreach (var test in day.Tests)
                {
                    if (!allTests && !ids.Contains(test.Key)) { continue; }
                    any = true;
                    int[] c = test.Value;
                    point.Open += c[0] + c[1] + c[2];
                    point.Closed += c[3] + c[4];
                }
                if (any) { into.Trend.Add(point); }
            }
            var today = new TrendPoint { Time = now.Time };
            foreach (HistoryTest t in now.Tests)
            {
                today.Open += t.OpenCount;
                today.Closed += t.Total - t.OpenCount;
            }
            into.Trend.Add(today);
        }

        private Data Load(string document)
        {
            string path = PathOf(document);
            var data = new Data();
            try
            {
                if (!File.Exists(path)) { return data; }
                if (new FileInfo(path).Length > MaxFileBytes) { throw new InvalidDataException("the file is too large"); }
                var root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path, Encoding.UTF8));
                if ((long)root["version"] != Version) { throw new InvalidDataException("unknown version"); }
                foreach (Dictionary<string, object> d in (List<object>)root["days"])
                {
                    var day = new Day { Time = Time(d["t"]) };
                    foreach (var test in (Dictionary<string, object>)d["tests"])
                    {
                        var list = (List<object>)test.Value;
                        var counts = new int[ClashStatus.All.Length];
                        for (int i = 0; i < counts.Length; i++) { counts[i] = checked((int)(long)list[i]); }
                        day.Tests[test.Key] = counts;
                    }
                    data.Days.Add(day);
                }
                foreach (Dictionary<string, object> r in (List<object>)root["reports"]) { data.Reports.Add(State(r)); }
                ReadEvents(root, "log", data.Events);
                ReadEvents(root, "waiting", data.Waiting);
                return data;
            }
            catch (Exception ex)
            {
                _log("Clash history " + path + " cannot be read and is not used: " + ex.Message);
                try
                {
                    File.Delete(path + ".damaged");
                    File.Move(path, path + ".damaged");
                }
                catch (Exception move) { _log("Clash history: " + move.Message); }
                return new Data();
            }
        }

        private static DateTime Time(object text)
        {
            return DateTime.ParseExact((string)text, TimeFormat, CultureInfo.InvariantCulture);
        }

        private static string Time(DateTime time) { return time.ToString(TimeFormat, CultureInfo.InvariantCulture); }

        /// <summary>Written beside the file first, so that it is never half written. A failure is logged only.</summary>
        private void Save(string document, Data data)
        {
            var days = new List<object>();
            foreach (Day d in data.Days)
            {
                var tests = new Dictionary<string, object>();
                foreach (var t in d.Tests)
                {
                    var counts = new List<object>();
                    foreach (int c in t.Value) { counts.Add(c); }
                    tests[t.Key] = counts;
                }
                days.Add(new Dictionary<string, object> { { "t", Time(d.Time) }, { "tests", tests } });
            }
            var reports = new List<object>();
            foreach (HistoryState r in data.Reports) { reports.Add(StateJson(r)); }
            try
            {
                ReportFile.Write(PathOf(document), Json.Serialize(new Dictionary<string, object>
                {
                    { "version", (long)Version }, { "document", document }, { "days", days }, { "reports", reports }, { "log", EventsJson(data.Events) }, { "waiting", EventsJson(data.Waiting) }
                }), true);
            }
            catch (Exception ex) { _log("Clash history could not be saved: " + ex.Message); }
        }
    }
}
