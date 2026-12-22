using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>The span of one cell of a schedule's first heading row, counted in cells from that cell (1 = not merged).</summary>
    public struct CellSpan
    {
        public int Rows;
        public int Columns;

        public CellSpan(int rows, int columns) { Rows = rows; Columns = columns; }
    }

    /// <summary>Where a schedule's column headings end. Revit-free so it can be tested.</summary>
    public static class ScheduleHeadings
    {
        /// <summary>
        /// How many of the body's first rows are column headings. One, unless headings are grouped: then the columns outside a group are merged downwards
        /// over the heading rows, and a group heading is merged across its columns (at least one more row follows it). Never more than <paramref name="bodyRows"/>.
        /// </summary>
        public static int HeaderRows(IList<CellSpan> firstRow, int bodyRows)
        {
            if (bodyRows <= 0) { return 0; }
            int depth = 1;
            foreach (CellSpan s in firstRow)
            {
                depth = Math.Max(depth, s.Rows);
                if (s.Columns > 1) { depth = Math.Max(depth, s.Rows + 1); }
            }
            return Math.Min(depth, bodyRows);
        }
    }
}
