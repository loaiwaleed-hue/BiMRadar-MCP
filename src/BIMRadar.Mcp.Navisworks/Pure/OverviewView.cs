using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The numbers as the Overview writes them.</summary>
    public static class OverviewText
    {
        /// <summary>950, 4.9k, 12k, 1.2M. Cut, never rounded up: a cell must not claim more than there is.</summary>
        public static string Compact(int n)
        {
            if (n < 1000) { return n.ToString(CultureInfo.InvariantCulture); }
            return n < 1000000 ? Short(n / 100, "k") : Short(n / 100000, "M");
        }

        private static string Short(int tenths, string unit)
        {
            int whole = tenths / 10, rest = tenths % 10;
            string text = whole.ToString(CultureInfo.InvariantCulture);
            if (whole < 100 && rest != 0) { text += "." + rest.ToString(CultureInfo.InvariantCulture); }
            return text + unit;
        }

        public static string Exact(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }

        public static string Clashes(int n) { return Exact(n) + (n == 1 ? " clash" : " clashes"); }

        /// <summary>Whole percent; "&lt;1%" and "&gt;99%" instead of a false 0 or 100.</summary>
        public static string Percent(int part, int total)
        {
            if (total <= 0) { return ""; }
            if (part > 0 && part * 200L < total) { return "<1%"; }
            if (part < total && (total - part) * 200L <= total) { return ">99%"; }
            return ((part * 200L + total) / (2L * total)).ToString(CultureInfo.InvariantCulture) + "%";
        }
    }

    /// <summary>One line of the totals: all clashes, or those of one priority.</summary>
    public sealed class OverviewTotal
    {
        public string Name;
        /// <summary>"#RRGGBB" or null.</summary>
        public string Color;
        public int Total;
        public int Open;
        public int Closed { get { return Total - Open; } }
    }

    /// <summary>One line of the test list.</summary>
    public sealed class OverviewRow
    {
        public OverviewTest Test;
        public int Outstanding;
        public int Total;
        /// <summary>Null = no badge.</summary>
        public ClashPriority Badge;
    }

    /// <summary>
    /// What the Overview shows of the cached counts, with the filters. Nothing is read here, so every click is
    /// instant. Call <see cref="Update"/> after changing anything.
    /// </summary>
    public sealed class OverviewView
    {
        public OverviewData Data = new OverviewData();
        public DisciplineMap Disciplines = new DisciplineMap();
        public bool OutstandingOnly;
        public string Text = "";
        /// <summary>The clicked matrix cell or heading, or null.</summary>
        public DisciplinePick Pick;
        /// <summary>Priority chips that are pressed (indexes).</summary>
        public readonly HashSet<int> Chips = new HashSet<int>();

        public List<DisciplineColumn> Columns = new List<DisciplineColumn>();
        /// <summary>Symmetric: [a, b] == [b, a]; a clash within one discipline is counted once, on the diagonal.</summary>
        public int[,] Matrix = new int[0, 0];
        public int MatrixMax;
        public OverviewTotal All = new OverviewTotal();
        /// <summary>One per priority, then "No priority" when there are such clashes; empty without priorities.</summary>
        public readonly List<OverviewTotal> ByPriority = new List<OverviewTotal>();
        public readonly List<OverviewRow> Rows = new List<OverviewRow>();

        private int[] _columnOfModel = new int[0];
        private int _unknown = -1;

        public bool Filtered { get { return Pick != null || Chips.Count > 0 || Text.Trim().Length > 0; } }

        public void Clear()
        {
            Pick = null;
            Chips.Clear();
            Text = "";
        }

        /// <summary>True when a loaded model has no discipline yet.</summary>
        public bool DisciplinesMissing
        {
            get
            {
                foreach (string file in Data.Models) { if (Disciplines.Of(file) == null) { return true; } }
                return false;
            }
        }

        private int Column(int model) { return model < 0 || model >= _columnOfModel.Length ? _unknown : _columnOfModel[model]; }

        public void Update()
        {
            bool unknown = false;
            foreach (OverviewTest t in Data.Tests) { foreach (OverviewCell c in t.Cells) { unknown |= c.A < 0 || c.B < 0; } }
            Columns = DisciplineColumn.Build(Data.Models, Disciplines, unknown, out _columnOfModel);
            _unknown = Columns.FindIndex(c => c.Key == DisciplineColumn.UnknownKey);
            if (Pick != null && (Find(Pick.A) < 0 || (Pick.B != null && Find(Pick.B) < 0))) { Pick = null; }
            Chips.RemoveWhere(i => i >= Data.Priorities.Count);
            CountTotals();
            CountMatrix();
            ListTests();
        }

        private int Find(string key) { return Columns.FindIndex(c => c.Key == key); }

        private void CountTotals()
        {
            All = new OverviewTotal { Name = "All" };
            var byPriority = new OverviewTotal[Data.Priorities.Count + 1];
            for (int i = 0; i < byPriority.Length; i++)
            {
                byPriority[i] = i < Data.Priorities.Count
                    ? new OverviewTotal { Name = Data.Priorities[i].Name, Color = Data.Priorities[i].Color }
                    : new OverviewTotal { Name = "No priority" };
            }
            foreach (OverviewTest t in Data.Tests)
            {
                All.Total += t.Total;
                All.Open += t.Open;
                foreach (OverviewCell c in t.Cells)
                {
                    OverviewTotal line = byPriority[c.Priority < 0 || c.Priority >= Data.Priorities.Count ? Data.Priorities.Count : c.Priority];
                    line.Total += c.Total;
                    line.Open += c.Open;
                }
            }
            ByPriority.Clear();
            if (Data.Priorities.Count == 0) { return; }
            ByPriority.AddRange(byPriority);
            if (byPriority[Data.Priorities.Count].Total == 0) { ByPriority.RemoveAt(Data.Priorities.Count); }
        }

        private void CountMatrix()
        {
            int n = Columns.Count;
            Matrix = new int[n, n];
            MatrixMax = 0;
            foreach (OverviewTest t in Data.Tests)
            {
                foreach (OverviewCell c in t.Cells)
                {
                    int value = OutstandingOnly ? c.Open : c.Total;
                    int a = Column(c.A), b = Column(c.B);
                    if (value == 0 || a < 0 || b < 0) { continue; }
                    Matrix[a, b] += value;
                    if (a != b) { Matrix[b, a] += value; }
                    MatrixMax = Math.Max(MatrixMax, Matrix[a, b]);
                }
            }
        }

        private void ListTests()
        {
            Rows.Clear();
            string text = Text.Trim();
            foreach (OverviewTest t in Data.Tests)
            {
                if (text.Length > 0 && (t.Name ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) { continue; }
                var row = new OverviewRow { Test = t };
                int best = int.MaxValue;
                bool chip = Chips.Count == 0;
                foreach (OverviewCell c in t.Cells)
                {
                    if (Pick != null && !Matches(c)) { continue; }
                    row.Total += c.Total;
                    row.Outstanding += c.Open;
                    if (c.Open > 0 && c.Priority >= 0) { best = Math.Min(best, c.Priority); }
                    if (!chip && Chips.Contains(c.Priority) && (OutstandingOnly ? c.Open : c.Total) > 0) { chip = true; }
                }
                if (Pick != null && (OutstandingOnly ? row.Outstanding : row.Total) == 0) { continue; }
                // A test that was not run or is out of date has to be seen even with nothing outstanding.
                if (OutstandingOnly && row.Outstanding == 0 && t.Note == null) { continue; }
                if (t.SetPriority >= 0) { best = t.SetPriority; }
                if (!chip && !(t.Total == 0 && Chips.Contains(t.SetPriority))) { continue; }
                if (best < Data.Priorities.Count) { row.Badge = Data.Priorities[best]; }
                Rows.Add(row);
            }
            Rows.Sort((a, b) =>
            {
                int c = b.Outstanding.CompareTo(a.Outstanding);
                if (c == 0) { c = b.Total.CompareTo(a.Total); }
                return c != 0 ? c : string.Compare(a.Test.Name, b.Test.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        private bool Matches(OverviewCell c)
        {
            int a = Column(c.A), b = Column(c.B);
            return a >= 0 && b >= 0 && Pick.Matches(Columns[a].Key, Columns[b].Key);
        }

        /// <summary>A click in the matrix; row or column -1 is a heading. The same place again takes the filter off.</summary>
        public void Click(int row, int column)
        {
            if (row >= Columns.Count || column >= Columns.Count || (row < 0 && column < 0)) { return; }
            DisciplinePick next;
            if (row < 0) { next = new DisciplinePick(Columns[column].Key); }
            else if (column < 0) { next = new DisciplinePick(Columns[row].Key); }
            else if (Matrix[row, column] == 0) { return; }
            else { next = new DisciplinePick(Columns[Math.Min(row, column)].Key, Columns[Math.Max(row, column)].Key); }
            Pick = Pick != null && Pick.A == next.A && Pick.B == next.B ? null : next;
        }

        /// <summary>"Showing: STR × MEP", or null without a discipline filter.</summary>
        public string PickText
        {
            get
            {
                if (Pick == null) { return null; }
                string a = Label(Pick.A);
                return Pick.B == null ? a : a + " \u00D7 " + Label(Pick.B);
            }
        }

        private string Label(string key)
        {
            int i = Find(key);
            return i < 0 ? "?" : Columns[i].Label;
        }
    }

    /// <summary>
    /// Where the matrix cells are. The headings stay; the cells scroll when they do not fit. Cells grow to fill a wide
    /// panel and never get smaller than readable, so nothing overlaps.
    /// </summary>
    public sealed class MatrixLayout
    {
        public readonly int Count, CellWidth, CellHeight, HeadingWidth, HeadingHeight, ViewWidth, ViewHeight;

        public MatrixLayout(int count, int viewWidth, int viewHeight, float scale)
        {
            Count = count;
            ViewWidth = viewWidth;
            ViewHeight = viewHeight;
            HeadingWidth = (int)Math.Round(72 * scale);
            HeadingHeight = (int)Math.Round(22 * scale);
            CellHeight = (int)Math.Round(24 * scale);
            int min = (int)Math.Round(44 * scale), max = (int)Math.Round(72 * scale);
            CellWidth = count == 0 ? min : Math.Max(min, Math.Min(max, (viewWidth - HeadingWidth) / count));
        }

        public int Width { get { return HeadingWidth + Count * CellWidth; } }
        public int Height { get { return HeadingHeight + Count * CellHeight; } }
        /// <summary>How far the cells can scroll.</summary>
        public int MaxScrollX { get { return Math.Max(0, Width - ViewWidth); } }
        public int MaxScrollY { get { return Math.Max(0, Height - ViewHeight); } }

        public int Left(int column, int scrollX) { return HeadingWidth + column * CellWidth - scrollX; }
        public int Top(int row, int scrollY) { return HeadingHeight + row * CellHeight - scrollY; }

        /// <summary>The cell or heading (-1) at a point; false outside.</summary>
        public bool Hit(int x, int y, int scrollX, int scrollY, out int row, out int column)
        {
            row = column = -1;
            if (x < 0 || y < 0 || x >= ViewWidth || y >= ViewHeight) { return false; }
            if (x >= HeadingWidth) { column = (x - HeadingWidth + scrollX) / CellWidth; }
            if (y >= HeadingHeight) { row = (y - HeadingHeight + scrollY) / CellHeight; }
            return row < Count && column < Count && (row >= 0 || column >= 0);
        }

        /// <summary>0 (lightest) to 1 (darkest). A square root, so that small numbers still differ beside a huge one.</summary>
        public static double Shade(int value, int max) { return max <= 0 || value <= 0 ? 0 : Math.Sqrt((double)value / max); }
    }
}
