using System;
using System.Collections.Generic;
using System.Globalization;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>A row of the list: a card, or (Group null) the "N lower priority groups" line.</summary>
    public struct PanelRow<T> where T : class
    {
        public PanelGroup<T> Group;
    }

    /// <summary>What the list shows and which card is open. No drawing here.</summary>
    public sealed class PanelList<T> where T : class
    {
        private IList<PanelGroup<T>> _groups = new List<PanelGroup<T>>();

        public readonly List<PanelRow<T>> Rows = new List<PanelRow<T>>();
        public bool LowExpanded { get; private set; }
        /// <summary>Key of the open card, or null.</summary>
        public string OpenKey { get; private set; }

        public int LowCount { get; private set; }
        public int HighCount { get; private set; }

        public PanelGroup<T> Open
        {
            get
            {
                foreach (PanelGroup<T> g in _groups) { if (g.Key == OpenKey) { return g; } }
                return null;
            }
        }

        public int OpenRow
        {
            get
            {
                for (int i = 0; i < Rows.Count; i++) { if (Rows[i].Group != null && Rows[i].Group.Key == OpenKey) { return i; } }
                return -1;
            }
        }

        public void Set(IList<PanelGroup<T>> groups)
        {
            _groups = groups;
            LowCount = 0;
            HighCount = 0;
            foreach (PanelGroup<T> g in groups)
            {
                if (g.Priority == PanelPriority.Low) { LowCount++; }
                if (g.Priority == PanelPriority.High) { HighCount++; }
            }
            if (Open == null) { OpenKey = null; }
            else if (Open.Priority == PanelPriority.Low) { LowExpanded = true; }
            Layout();
        }

        public void Clear()
        {
            OpenKey = null;
            LowExpanded = false;
            Set(new List<PanelGroup<T>>());
        }

        public void ToggleLow()
        {
            LowExpanded = !LowExpanded;
            if (!LowExpanded && Open != null && Open.Priority == PanelPriority.Low) { OpenKey = null; }
            Layout();
        }

        public void Select(string key) { OpenKey = key; }

        public void Close() { OpenKey = null; }

        /// <summary>Previous / Next: the neighbouring card (+1 or -1), opening the lower priority ones when reached.</summary>
        public PanelGroup<T> Step(int direction)
        {
            if (_groups.Count == 0) { return null; }
            int at = -1;
            for (int i = 0; i < _groups.Count; i++) { if (_groups[i].Key == OpenKey) { at = i; break; } }
            int next = at < 0 ? 0 : Math.Max(0, Math.Min(_groups.Count - 1, at + direction));
            PanelGroup<T> group = _groups[next];
            OpenKey = group.Key;
            if (group.Priority == PanelPriority.Low && !LowExpanded)
            {
                LowExpanded = true;
                Layout();
            }
            return group;
        }

        private void Layout()
        {
            Rows.Clear();
            bool lowHeader = false;
            foreach (PanelGroup<T> g in _groups)
            {
                if (g.Priority == PanelPriority.Low)
                {
                    if (!lowHeader) { Rows.Add(new PanelRow<T>()); lowHeader = true; }
                    if (!LowExpanded) { break; }
                }
                Rows.Add(new PanelRow<T> { Group = g });
            }
        }

        public string LowText
        {
            get
            {
                return (LowExpanded ? "Hide " : "Show ") + LowCount.ToString("N0", CultureInfo.InvariantCulture)
                    + (LowCount == 1 ? " lower priority group" : " lower priority groups");
            }
        }

        /// <summary>"122 groups, 3 need attention".</summary>
        public string Summary
        {
            get
            {
                if (_groups.Count == 0) { return "No open clashes in this test."; }
                string groups = _groups.Count.ToString("N0", CultureInfo.InvariantCulture) + (_groups.Count == 1 ? " group" : " groups");
                return groups + (HighCount == 0 ? ", none urgent" : ", " + HighCount.ToString("N0", CultureInfo.InvariantCulture)
                    + (HighCount == 1 ? " needs attention" : " need attention"));
            }
        }
    }

    /// <summary>Positions of rows of different heights, so that only the visible ones are drawn.</summary>
    public sealed class RowStack
    {
        private int[] _tops = new int[1];

        public void Set(IList<int> heights)
        {
            _tops = new int[heights.Count + 1];
            for (int i = 0; i < heights.Count; i++) { _tops[i + 1] = _tops[i] + heights[i]; }
        }

        public int Count { get { return _tops.Length - 1; } }
        public int Height { get { return _tops[_tops.Length - 1]; } }
        public int Top(int row) { return _tops[row]; }
        public int HeightOf(int row) { return _tops[row + 1] - _tops[row]; }

        /// <summary>The row at a position in the whole list, or -1.</summary>
        public int RowAt(int y)
        {
            if (y < 0 || y >= Height) { return -1; }
            int low = 0, high = Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_tops[middle] <= y) { low = middle; }
                else { high = middle - 1; }
            }
            return low;
        }

        /// <summary>The scroll position, changed as little as needed, that shows the row (its top when too tall).</summary>
        public int ScrollToShow(int row, int scroll, int viewport)
        {
            if (row < 0 || row >= Count) { return Clamp(scroll, viewport); }
            if (Top(row) < scroll || HeightOf(row) > viewport) { return Clamp(Top(row), viewport); }
            if (_tops[row + 1] > scroll + viewport) { return Clamp(_tops[row + 1] - viewport, viewport); }
            return Clamp(scroll, viewport);
        }

        public int Clamp(int scroll, int viewport) { return Math.Max(0, Math.Min(scroll, Height - viewport)); }
    }
}
