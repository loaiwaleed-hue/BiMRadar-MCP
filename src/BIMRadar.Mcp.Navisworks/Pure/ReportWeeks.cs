using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One week of the report's week chart.</summary>
    public sealed class ReportWeek
    {
        public DateTime Monday;
        /// <summary>Clashes found in the week, of every clash of the tests in the report.</summary>
        public int Found;
        /// <summary>Open clashes in the last saved history of the week; null when there is none.</summary>
        public int? Open;
    }

    /// <summary>ISO weeks (Monday first). The classes of the BCL for this do not exist on .NET Framework.</summary>
    public static class ReportWeeks
    {
        /// <summary>A longer span (a date far off) lists only the weeks that hold something.</summary>
        private const int MaxSpan = 260;

        public static DateTime Monday(DateTime time) { return time.Date.AddDays(-(((int)time.DayOfWeek + 6) % 7)); }

        /// <summary>The week of the year that holds the week's Thursday.</summary>
        public static int Number(DateTime time) { return (Monday(time).AddDays(3).DayOfYear - 1) / 7 + 1; }

        public static string Key(DateTime time) { return Monday(time).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        public static string Label(DateTime time)
        {
            return "Week " + Number(time).ToString(CultureInfo.InvariantCulture) + ", " + Monday(time).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Oldest first: found counts from every clash, open totals from the trend (the last point of each week). A week
        /// without a saved history has no open total: none is worked out.
        /// </summary>
        public static List<ReportWeek> List(Report report)
        {
            var weeks = new SortedDictionary<DateTime, ReportWeek>();
            Func<DateTime, ReportWeek> at = monday =>
            {
                ReportWeek week;
                if (!weeks.TryGetValue(monday, out week)) { weeks[monday] = week = new ReportWeek { Monday = monday }; }
                return week;
            };
            foreach (var found in report.FoundByWeek) { at(found.Key).Found = found.Value; }
            if (report.Changes != null)
            {
                // Oldest first, so that the last point of a week stays.
                foreach (TrendPoint point in report.Changes.Trend) { at(Monday(point.Time)).Open = point.Open; }
            }
            var list = new List<ReportWeek>(weeks.Values);
            if (list.Count < 2) { return list; }
            DateTime first = list[0].Monday, last = list[list.Count - 1].Monday;
            if ((last - first).TotalDays / 7 >= MaxSpan) { return list; }
            for (DateTime monday = first.AddDays(7); monday < last; monday = monday.AddDays(7)) { at(monday); }
            return new List<ReportWeek>(weeks.Values);
        }
    }
}
