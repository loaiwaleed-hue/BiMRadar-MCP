using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>Elements of one row that hold the same value of the parameter.</summary>
    public sealed class CheckPart
    {
        /// <summary>What the parameter holds now; null when it is not there or empty.</summary>
        public string Value;
        public readonly List<long> Elements = new List<long>();
    }

    /// <summary>One type of the model (for instance values: one type in one system).</summary>
    public sealed class CheckRow
    {
        public string Category;
        public string Type;
        public string System;
        public bool NoType;
        /// <summary>The chosen position in <see cref="ClashMatrix.Elements"/>; -1 for none.</summary>
        public int Element = -1;
        public readonly List<CheckPart> Parts = new List<CheckPart>();
    }

    /// <summary>The parameter as the model has it.</summary>
    public enum CheckParameter { Fine, Missing, NotText, SeveralOfOneName }

    public enum CheckKind { Parameter, NoCode, UnknownCode, SeveralValues, Unused, NoElement }

    public sealed class CheckLine
    {
        public string Text;
        /// <summary>What a click selects; empty when there is nothing to select.</summary>
        public readonly List<long> Elements = new List<long>();
    }

    public sealed class CheckGroup
    {
        public CheckKind Kind;
        public string Title;
        public readonly List<CheckLine> Lines = new List<CheckLine>();
    }

    public sealed class CheckResult
    {
        public bool Ready;
        public string Headline;
        /// <summary>Only the groups that have something, in the order to read them.</summary>
        public readonly List<CheckGroup> Groups = new List<CheckGroup>();
    }

    /// <summary>
    /// Whether the codes in a model are ready for the search sets of the matrix. Codes are compared exactly, upper and
    /// lower case included, as a search set compares them.
    /// </summary>
    public static class ModelCheck
    {
        /// <param name="onTypes">The parameter is (or will be) on types.</param>
        /// <param name="disciplines">Only elements of these disciplines can be reported as unused; null for all.</param>
        public static CheckResult Run(ClashMatrix matrix, IList<CheckRow> rows, string parameter, CheckParameter state, bool onTypes, ICollection<string> disciplines = null)
        {
            var result = new CheckResult();
            var codes = new HashSet<string>(matrix.Elements.Select(e => e.Value), StringComparer.Ordinal);
            var used = new HashSet<string>(rows.SelectMany(r => r.Parts).Where(p => p.Value != null && p.Elements.Count > 0).Select(p => p.Value), StringComparer.Ordinal);

            var problem = new CheckGroup { Kind = CheckKind.Parameter };
            if (state == CheckParameter.Missing) { problem.Lines.Add(new CheckLine { Text = "'" + parameter + "' is not in this model. Use 'Fill the model' to add it." }); }
            if (state == CheckParameter.NotText) { problem.Lines.Add(new CheckLine { Text = "'" + parameter + "' is not a text parameter, so it cannot hold the codes." }); }
            if (state == CheckParameter.SeveralOfOneName) { problem.Lines.Add(new CheckLine { Text = "The model has several parameters called '" + parameter + "', so it is not clear which one holds the codes." }); }
            Keep(result, problem, "Parameter");

            // Without a readable parameter every code would look missing: only what does not depend on it is listed.
            if (state != CheckParameter.NotText && state != CheckParameter.SeveralOfOneName)
            {
                NoCode(result, matrix, rows, onTypes);
                UnknownCodes(result, matrix, rows, codes);
                SeveralValues(result, rows, onTypes);

                var unused = new CheckGroup { Kind = CheckKind.Unused };
                foreach (MatrixElement e in matrix.Elements)
                {
                    if (disciplines != null && !string.IsNullOrEmpty(e.Discipline) && !disciplines.Contains(e.Discipline, StringComparer.OrdinalIgnoreCase)) { continue; }
                    if (used.Contains(e.Value)) { continue; }
                    unused.Lines.Add(new CheckLine { Text = string.IsNullOrEmpty(e.Code) ? e.Label : e.Code + "   " + e.Label });
                }
                Keep(result, unused, "Matrix elements that nothing in this model uses: " + Number(unused.Lines.Count));
            }

            var open = new CheckGroup { Kind = CheckKind.NoElement };
            List<CheckRow> none = rows.Where(r => r.Element < 0).ToList();
            foreach (CheckRow r in none) { open.Lines.Add(Line(Name(r, onTypes) + " - " + Elements(Count(r)), r.Parts.SelectMany(p => p.Elements))); }
            Keep(result, open, "For information, no matrix element chosen: " + Rows(none, onTypes));

            bool wrong = result.Groups.Any(g => g.Kind != CheckKind.Unused && g.Kind != CheckKind.NoElement);
            bool any = used.Overlaps(codes);
            result.Ready = !wrong && any;
            int missing = result.Groups.Where(g => g.Kind == CheckKind.Unused).Sum(g => g.Lines.Count);
            result.Headline = wrong ? "The model is not ready yet."
                : !any ? "The model is not ready: nothing in it has a code of this matrix table."
                : "The model is ready for the clash matrix."
                    + (missing == 0 ? "" : " Nothing here uses " + Number(missing) + " matrix element(s); check that this is expected.");
            return result;
        }

        private static void NoCode(CheckResult result, ClashMatrix matrix, IList<CheckRow> rows, bool onTypes)
        {
            var group = new CheckGroup { Kind = CheckKind.NoCode };
            var found = new List<CheckRow>();
            foreach (CheckRow r in rows.Where(r => r.Element >= 0))
            {
                List<long> empty = r.Parts.Where(p => p.Value == null).SelectMany(p => p.Elements).ToList();
                if (empty.Count == 0) { continue; }
                found.Add(r);
                group.Lines.Add(Line(Name(r, onTypes) + " - " + Elements(empty.Count) + " (" + matrix.Elements[r.Element].Label + ")"
                    + (onTypes && r.NoType ? ": without a type, so a code on types cannot reach them" : ""), empty));
            }
            Keep(result, group, "No code in the model yet: " + Rows(found, onTypes) + ", " + Elements(group.Lines.Sum(l => l.Elements.Count)));
        }

        private static void UnknownCodes(CheckResult result, ClashMatrix matrix, IList<CheckRow> rows, HashSet<string> codes)
        {
            var group = new CheckGroup { Kind = CheckKind.UnknownCode };
            var unknown = rows.SelectMany(r => r.Parts.Where(p => p.Value != null && !codes.Contains(p.Value)).Select(p => new { Row = r, Part = p }))
                .GroupBy(x => x.Part.Value, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
            foreach (var g in unknown)
            {
                List<long> elements = g.SelectMany(x => x.Part.Elements).ToList();
                string close = matrix.Elements.Select(e => e.Value).FirstOrDefault(v => string.Equals(v, g.Key.Trim(), StringComparison.OrdinalIgnoreCase));
                group.Lines.Add(Line("'" + g.Key + "' - " + Elements(elements.Count) + " (" + string.Join(", ", g.Select(x => x.Row.Category).Distinct().ToArray()) + ")"
                    + (close == null ? "" : ": the matrix writes it '" + close + "'"), elements));
            }
            Keep(result, group, "Codes that are not in this matrix table: " + Number(group.Lines.Count));
        }

        private static void SeveralValues(CheckResult result, IList<CheckRow> rows, bool onTypes)
        {
            var group = new CheckGroup { Kind = CheckKind.SeveralValues };
            var found = new List<CheckRow>();
            foreach (CheckRow r in rows)
            {
                var values = r.Parts.Where(p => p.Value != null).GroupBy(p => p.Value, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
                if (values.Count < 2) { continue; }
                found.Add(r);
                group.Lines.Add(Line(Name(r, onTypes) + " - " + string.Join(", ", values.Select(g => "'" + g.Key + "' on " + Number(g.Sum(p => p.Elements.Count))).ToArray()),
                    values.SelectMany(g => g).SelectMany(p => p.Elements)));
            }
            Keep(result, group, "Several different codes in one row: " + Rows(found, onTypes));
        }

        private static void Keep(CheckResult result, CheckGroup group, string title)
        {
            if (group.Lines.Count == 0) { return; }
            group.Title = title;
            result.Groups.Add(group);
        }

        private static CheckLine Line(string text, IEnumerable<long> elements)
        {
            var line = new CheckLine { Text = text };
            line.Elements.AddRange(elements);
            return line;
        }

        private static string Name(CheckRow r, bool onTypes) { return r.Category + ": " + r.Type + (onTypes || string.IsNullOrEmpty(r.System) ? "" : " (" + r.System + ")"); }

        private static int Count(CheckRow r) { return r.Parts.Sum(p => p.Elements.Count); }

        private static string Rows(ICollection<CheckRow> rows, bool onTypes) { return Number(rows.Count) + (onTypes ? " type(s)" : " row(s)"); }

        private static string Elements(int n) { return Number(n) + (n == 1 ? " element" : " elements"); }

        private static string Number(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
    }
}
