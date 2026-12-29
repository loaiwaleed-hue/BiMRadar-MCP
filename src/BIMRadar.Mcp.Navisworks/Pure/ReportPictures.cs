using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The host side of the pictures. Main thread only.</summary>
    public interface IPictureCamera<T> where T : class
    {
        /// <summary>Remembers the user's view and selection, and greys the model.</summary>
        void Begin();
        /// <summary>A JPEG of the two items (one can be null), item 1 red and item 2 green.</summary>
        /// <param name="point">The clash point in metres in the document, or null.</param>
        byte[] Take(T first, T second, double[] point);
        /// <summary>Puts the view, the selection and the colours back. Called even when Begin failed half way.</summary>
        void End();
    }

    /// <summary>
    /// The pictures of a report, one at a time so that the caller can give the main thread back between them. The most
    /// important clashes come first: by priority, then open ones, then the deepest. Clashes of the same two elements
    /// at the same place share a picture. <see cref="Finish"/> (also by Dispose) must be called however it ends.
    /// </summary>
    public sealed class ReportPictureRun<T> : IDisposable where T : class
    {
        public const int MaxPictures = 2000;
        /// <summary>Of the text in the file, that is after base64.</summary>
        public const long MaxBytes = 96L * 1024 * 1024;
        private const int FailuresInARow = 3;
        private const double SamePlaceM = 3;

        private sealed class Job
        {
            internal T First, Second;
            internal double[] Point;
            internal readonly List<ReportRow> Rows = new List<ReportRow>();
        }

        private readonly Report _report;
        private readonly IPictureCamera<T> _camera;
        private readonly List<Job> _jobs = new List<Job>();
        private readonly int _max;
        private readonly long _maxBytes;
        private int _next, _failed, _inARow;
        private long _bytes;
        private bool _begun, _finished, _stopped;
        private string _why;

        public ReportPictureRun(ClashReportBuilder<T> builder, IPictureCamera<T> camera, int max = MaxPictures, long maxBytes = MaxBytes)
        {
            _report = builder.Report;
            _camera = camera;
            _max = Math.Min(max, MaxPictures);
            _maxBytes = maxBytes;

            List<int> order = ReportOrder.Of(_report);
            var jobs = new Dictionary<string, Job>(StringComparer.Ordinal);
            foreach (int i in order)
            {
                ReportRow row = _report.Rows[i];
                T first = builder.ItemOf(i, true), second = builder.ItemOf(i, false);
                if (first == null && second == null) { continue; }
                string pair = (row.Key1 == null && first != null) || (row.Key2 == null && second != null)
                    ? "row " + i.ToString(CultureInfo.InvariantCulture) : row.Key1 + "\n" + row.Key2;
                // Two long elements can clash at several places: each place has its picture.
                double[] point = ReportModelRun<T>.PointM(row);
                if (point != null) { pair += "\n" + Math.Round(point[0] / SamePlaceM) + "|" + Math.Round(point[1] / SamePlaceM) + "|" + Math.Round(point[2] / SamePlaceM); }
                Job job;
                if (!jobs.TryGetValue(pair, out job))
                {
                    jobs[pair] = job = new Job { First = first, Second = second, Point = point };
                    _jobs.Add(job);
                }
                job.Rows.Add(row);
            }
        }

        public int Total { get { return Math.Min(_jobs.Count, _max); } }
        public int Done { get { return _next; } }
        public bool Finished { get { return _finished; } }

        /// <summary>Takes pictures while <paramref name="keepGoing"/> says so, at least one.</summary>
        public void Step(Func<bool> keepGoing)
        {
            while (!_finished)
            {
                if (_stopped || _next >= Total) { Finish(); return; }
                if (!_begun)
                {
                    _begun = true;
                    try { _camera.Begin(); }
                    catch (Exception ex)
                    {
                        Stop("Pictures could not be taken: " + ex.Message);
                        continue;
                    }
                }
                One(_jobs[_next]);
                _next++;
                if (!keepGoing()) { return; }
            }
        }

        private void One(Job job)
        {
            byte[] jpeg;
            try
            {
                jpeg = _camera.Take(job.First, job.Second, job.Point);
                if (jpeg == null || jpeg.Length < 3 || jpeg[0] != 0xFF || jpeg[1] != 0xD8 || jpeg[2] != 0xFF)
                {
                    throw new InvalidOperationException("Navisworks did not give a picture.");
                }
            }
            catch (Exception ex)
            {
                _failed++;
                // Nothing worked so far, or it stopped working: no point in trying the rest.
                if (_report.Pictures.Count == 0 || ++_inARow >= FailuresInARow) { Stop("Pictures could not be taken: " + ex.Message); }
                return;
            }
            _inARow = 0;
            long size = (jpeg.Length + 2L) / 3 * 4;
            if (_bytes + size > _maxBytes)
            {
                Stop("The file size limit for pictures was reached.");
                return;
            }
            _bytes += size;
            foreach (ReportRow row in job.Rows) { row.Picture = _report.Pictures.Count; }
            _report.Pictures.Add(jpeg);
        }

        private void Stop(string why)
        {
            _stopped = true;
            _why = why;
        }

        /// <summary>For a time limit of the caller: no further picture, said in the page.</summary>
        public void StopEarly(string why) { if (!_finished) { Stop(why); } }

        /// <summary>Puts the view back and writes into the report how many clashes have a picture, and why not all.</summary>
        public void Finish()
        {
            if (_finished) { return; }
            _finished = true;
            if (_begun)
            {
                try { _camera.End(); }
                catch (Exception ex) { _report.Notes.Add("The view in Navisworks could not be put back: " + ex.Message); }
            }
            int with = 0;
            foreach (ReportRow row in _report.Rows) { if (row.Picture >= 0) { with++; } }
            string why = _why;
            if (why == null && _jobs.Count > _max)
            {
                why = "A report holds at most " + _max.ToString(CultureInfo.InvariantCulture)
                    + " different pictures (clashes of the same two elements share one); the most important come first.";
            }
            if (why == null && _failed > 0) { why = _failed.ToString(CultureInfo.InvariantCulture) + " pictures could not be taken."; }
            _report.PictureNote = with.ToString(CultureInfo.InvariantCulture) + " of " + _report.Rows.Count.ToString(CultureInfo.InvariantCulture)
                + " clashes have a picture." + (why == null ? "" : " " + why);
        }

        public void Dispose() { Finish(); }
    }

    /// <summary>The most important clashes first: by priority, then open ones, then the deepest.</summary>
    public static class ReportOrder
    {
        public static List<int> Of(Report report)
        {
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < report.Priorities.Count; i++) { rank[report.Priorities[i].Name ?? ""] = i; }
            var order = new List<int>();
            for (int i = 0; i < report.Rows.Count; i++) { order.Add(i); }
            order.Sort((a, b) =>
            {
                ReportRow x = report.Rows[a], y = report.Rows[b];
                int by = Rank(rank, x).CompareTo(Rank(rank, y));
                if (by == 0) { by = ClashSplit.IsOpen(y.Status).CompareTo(ClashSplit.IsOpen(x.Status)); }
                // A hard clash has a negative distance: the lowest is the deepest.
                if (by == 0) { by = Depth(x).CompareTo(Depth(y)); }
                return by != 0 ? by : a.CompareTo(b);
            });
            return order;
        }

        private static int Rank(Dictionary<string, int> rank, ReportRow row)
        {
            int at;
            return row.Priority != null && rank.TryGetValue(row.Priority, out at) ? at : int.MaxValue;
        }

        private static double Depth(ReportRow row)
        {
            double d;
            return double.TryParse(row.DistanceMm, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.MaxValue;
        }
    }
}
