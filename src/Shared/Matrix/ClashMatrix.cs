using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>One row / column of a matrix: "SX-11 Footbridges", "Structure-Columns".</summary>
    public sealed class MatrixElement
    {
        /// <summary>As the matrix writes it.</summary>
        public string Label;
        /// <summary>The label without its code and discipline.</summary>
        public string Name;
        /// <summary>Null when the matrix has none.</summary>
        public string Code;
        public string Discipline;
        /// <summary>The matrix's own search set rule for it, or null.</summary>
        public MatrixSetRule Rule;
        /// <summary>Its other names in the same row, such as a clash group.</summary>
        internal readonly List<string> Aliases = new List<string>();

        /// <summary>What a parameter holds for this element: the code, else the label.</summary>
        public string Value { get { return string.IsNullOrEmpty(Code) ? Label : Code; } }
    }

    /// <summary>One line of a search set table inside the matrix file.</summary>
    public sealed class MatrixSetRule
    {
        public string Category;
        public string Property;
        public bool Contains;
        public string Value;
    }

    public enum MatrixTestType { Unknown, Hard, HardConservative, Clearance, Duplicates }

    public sealed class MatrixTest
    {
        public string Name;
        /// <summary>Positions in <see cref="ClashMatrix.Elements"/>.</summary>
        public int A;
        public int B;
        public MatrixTestType Type;
        /// <summary>Tolerance of a hard test, distance of a clearance test; null when the matrix has none.</summary>
        public double? Mm;
        public string Priority;
    }

    /// <summary>One table found in a matrix file.</summary>
    public sealed class ClashMatrix
    {
        public string Sheet;
        public bool IsGrid;
        public readonly List<MatrixElement> Elements = new List<MatrixElement>();
        public readonly List<MatrixTest> Tests = new List<MatrixTest>();
        /// <summary>Priority name to colour (null without one), in the order of the matrix.</summary>
        public readonly List<KeyValuePair<string, string>> Priorities = new List<KeyValuePair<string, string>>();
        /// <summary>Parameter names the file speaks of, best first.</summary>
        public readonly List<string> Parameters = new List<string>();
        /// <summary>What the user should know: doubtful cells, codes used twice.</summary>
        public readonly List<string> Notes = new List<string>();

        public string Title
        {
            get
            {
                return Sheet + (IsGrid ? " (grid, " : " (list, ") + Elements.Count.ToString(CultureInfo.InvariantCulture) + " elements, "
                    + Tests.Count.ToString(CultureInfo.InvariantCulture) + " tests)";
            }
        }

        public IList<string> Disciplines
        {
            get { return Elements.Select(e => e.Discipline).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        }

        /// <summary>The same value on two elements cannot tell them apart in a model.</summary>
        public IList<string> SharedValues
        {
            get { return Elements.GroupBy(e => e.Value, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList(); }
        }
    }
}
