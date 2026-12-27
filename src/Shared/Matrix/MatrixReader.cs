using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>
    /// Finds clash matrices in the sheets of an Excel file: grids (the same elements along the top and the side) and
    /// lists of tests. Works from the shape of the tables; no names, codes or priorities of a project are built in.
    /// See docs/decisions/T81-clash-matrix.md.
    /// </summary>
    public static class MatrixReader
    {
        private const int HeaderRows = 40, HeaderColumns = 16, MinElements = 3;
        private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex Spaces = new Regex(@"\s+", Loose);
        private static readonly Regex Versus = new Regex(@"[\s_\-.]+(?:vs|versus)[\s_\-.]+", Loose);
        private static readonly Regex LeadingCode = new Regex(@"^([A-Z]{1,6}[.\-_ ]?\d{1,4}[A-Z]?)(?=$|[\s_\-:.])", RegexOptions.CultureInvariant);
        private static readonly Regex TypeCell = new Regex(@"^(hard|hc|h|clearance|cl|c|soft|s|duplicates?|dup|d)(?:\s*[-_ ]?\s*(\d+(?:[.,]\d+)?)\s*(?:mm)?)?$", Loose);
        private static readonly Regex NoTest = new Regex(@"^(n|n/?\.?a\.?|no|none|nil|not applicable|not required|-+|\u2013|\u2014|0)$", Loose);
        // Matrices spell this word in many ways: Dicipline, Descipline, Discpline.
        private static readonly Regex DisciplineWord = new Regex(@"\bd[ei]s?c[ie]?pl", Loose);
        private static readonly Regex Unit = new Regex(@"\(\s*(mm|cm|m)\s*\)|\b(mm|cm)\b", Loose);

        /// <summary>Every matrix found, the most useful first. Empty when there is none.</summary>
        public static List<ClashMatrix> Find(IList<XlsxSheet> sheets)
        {
            var found = new List<ClashMatrix>();
            foreach (XlsxSheet sheet in sheets)
            {
                ClashMatrix list = List(sheet);
                if (list != null) { found.Add(list); }
                ClashMatrix grid = Grid(sheet, sheets);
                if (grid != null) { found.Add(grid); }
            }
            foreach (ClashMatrix list in found.Where(m => !m.IsGrid)) { Learn(list, found.Where(m => m.IsGrid)); }
            foreach (ClashMatrix m in found)
            {
                Codes(m, sheets);
                SetRules(m, sheets);
                Parameters(m, sheets);
                foreach (string value in m.SharedValues)
                {
                    m.Notes.Add("'" + value + "' stands for " + string.Join(" and ", m.Elements.Where(e => Same(e.Value, value)).Select(e => "'" + e.Label + "'").Distinct().ToArray())
                        + ". Give one of them another code in the Excel.");
                }
            }
            // A list says more about each test than a grid; a list of a few lines is usually an example.
            return found.OrderByDescending(m => m.Tests.Count * (m.IsGrid ? 1.0 : 1.5)).ToList();
        }

        // ------------------------------------------------------------------ list of tests

        private static ClashMatrix List(XlsxSheet s)
        {
            for (int r = 0; r < Math.Min(HeaderRows, s.Rows); r++)
            {
                int name = Header(s, r, @"\btests?\b.*\bnames?\b|\bnames?\b.*\btests?\b|^clash tests?$");
                int priority = Header(s, r, @"priority|severity");
                int type = Header(s, r, @"\btype\b");
                if (name < 0 || (priority < 0 && type < 0)) { continue; }
                int first = Header(s, r, @"^(item|side|element|selection|object|set|discipline)\s*[-_ ]?(1|a|one|left)$");
                int second = Header(s, r, @"^(item|side|element|selection|object|set|discipline)\s*[-_ ]?(2|b|two|right)$");
                int value = Header(s, r, @"toler");
                if (value < 0) { value = Header(s, r, @"clearance|distance|\bvalue\b"); }
                double factor = value < 0 ? 0 : Factor(s.At(r, value));

                var m = new ClashMatrix { Sheet = s.Name };
                var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int unreadable = 0, noSides = 0, twice = 0, empty = 0;
                for (int i = r + 1; i < s.Rows && empty < 20; i++)
                {
                    string test = Clean(s.At(i, name));
                    if (test.Length == 0) { empty++; continue; }
                    empty = 0;
                    string p = priority < 0 ? null : Null(Clean(s.At(i, priority)));
                    string kind = type < 0 ? null : Null(Clean(s.At(i, type)));
                    if (p == null && kind == null) { continue; } // a remark below the table
                    string a = first < 0 ? null : Null(Clean(s.At(i, first))), b = second < 0 ? null : Null(Clean(s.At(i, second)));
                    if ((a == null || b == null) && !Sides(test, p, out a, out b)) { noSides++; continue; }
                    if (!names.Add(test)) { twice++; continue; }
                    var t = new MatrixTest { Name = test, Priority = p, Type = TypeOf(kind), A = Element(m, index, a), B = Element(m, index, b) };
                    if (value >= 0)
                    {
                        string text = s.At(i, value);
                        double d;
                        if (factor > 0 && Number(text, out d)) { t.Mm = Math.Round(d * factor, 3); }
                        else if (text.Length > 0) { unreadable++; }
                    }
                    if (p != null) { AddPriority(m, p, priority < 0 ? null : Colour(s.Fill(i, priority))); }
                    m.Tests.Add(t);
                }
                if (m.Tests.Count == 0) { continue; }
                if (noSides > 0) { m.Notes.Add(noSides + " row(s) were left out: the name does not say 'one VS other'."); }
                if (twice > 0) { m.Notes.Add(twice + " test(s) were left out because the name is used twice."); }
                if (unreadable > 0)
                {
                    m.Notes.Add(factor == 0 ? "The heading '" + Clean(s.At(r, value)) + "' does not say mm or m, so its values were not used."
                        : unreadable + " value(s) under '" + Clean(s.At(r, value)) + "' are not a plain number and were not used.");
                }
                Order(m);
                return m;
            }
            return null;
        }

        private static int Header(XlsxSheet s, int row, string pattern)
        {
            for (int c = 0; c < Math.Min(s.Columns, 60); c++)
            {
                string text = Clean(s.At(row, c));
                if (text.Length > 0 && text.Length < 60 && Regex.IsMatch(text, pattern, Loose)) { return c; }
            }
            return -1;
        }

        /// <summary>Millimetres per unit in the heading; 0 when it names no unit.</summary>
        private static double Factor(string heading)
        {
            Match m = Unit.Match(heading);
            string unit = m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToLowerInvariant() : "";
            return unit == "mm" ? 1 : unit == "cm" ? 10 : unit == "m" ? 1000 : 0;
        }

        /// <summary>"A_ST.01_Walls_VS_ST.02_Doors" with priority A: "ST.01_Walls" and "ST.02_Doors".</summary>
        private static bool Sides(string test, string priority, out string a, out string b)
        {
            a = b = null;
            MatchCollection hits = Versus.Matches(test);
            if (hits.Count != 1) { return false; }
            a = test.Substring(0, hits[0].Index).Trim();
            b = test.Substring(hits[0].Index + hits[0].Length).Trim();
            if (priority != null && a.Length > priority.Length + 1 && a.StartsWith(priority, StringComparison.OrdinalIgnoreCase) && "_-. ".IndexOf(a[priority.Length]) >= 0)
            {
                a = a.Substring(priority.Length + 1).Trim();
            }
            return a.Length > 0 && b.Length > 0;
        }

        private static int Element(ClashMatrix m, Dictionary<string, int> index, string label)
        {
            int i;
            if (index.TryGetValue(label, out i)) { return i; }
            index[label] = m.Elements.Count;
            m.Elements.Add(Describe(label, null));
            return m.Elements.Count - 1;
        }

        // ------------------------------------------------------------------ grid

        private sealed class Frame
        {
            internal int Row, Column, Hits;
        }

        private static ClashMatrix Grid(XlsxSheet s, IList<XlsxSheet> book)
        {
            int rows = Math.Min(s.Rows, 600), columns = Math.Min(s.Columns, 600);
            var sides = new List<HashSet<string>>();
            for (int c = 0; c < Math.Min(HeaderColumns, columns); c++)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int r = 0; r < rows; r++) { if (IsLabel(s.At(r, c))) { set.Add(Key(s.At(r, c))); } }
                sides.Add(set);
            }
            var frames = new List<Frame>();
            for (int r = 0; r < Math.Min(HeaderRows, rows); r++)
            {
                for (int c = 0; c < sides.Count; c++)
                {
                    if (sides[c].Count < MinElements) { continue; }
                    var hits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int k = c + 1; k < columns; k++)
                    {
                        string label = s.At(r, k);
                        if (IsLabel(label) && sides[c].Contains(Key(label)) && Below(s, r, c, Key(label), rows) && !Names(s, k, c, r + 1, rows)) { hits.Add(Key(label)); }
                    }
                    if (hits.Count >= MinElements) { frames.Add(new Frame { Row = r, Column = c, Hits = hits.Count }); }
                }
            }
            if (frames.Count == 0) { return null; }
            // The labels that tell most elements apart; of equals, the ones next to the cells.
            Frame f = frames.OrderByDescending(x => x.Hits).ThenByDescending(x => x.Row + x.Column).First();

            List<int> rowAt, columnAt;
            var m = new ClashMatrix { Sheet = s.Name, IsGrid = true };
            Dictionary<int, int> ofRow, ofColumn;
            Align(s, f, rows, columns, m, out rowAt, out columnAt, out ofRow, out ofColumn);
            Cells(book, s, f, m, rowAt, columnAt, ofRow, ofColumn);
            if (m.Tests.Count == 0) { return null; }

            Disciplines(s, f, m, rowAt, ofRow, columnAt, ofColumn);
            // A second line of labels that is just as unique is the code line.
            foreach (Frame other in frames.Where(x => x != f && x.Hits * 5 >= f.Hits * 4 && x.Row != f.Row && x.Column != f.Column))
            {
                foreach (int r in rowAt)
                {
                    string code = Clean(s.At(r, other.Column));
                    MatrixElement e = m.Elements[ofRow[r]];
                    if (code.Length > 0) { e.Aliases.Add(Key(code)); }
                    if (e.Code == null && code.Length > 0 && code.Length <= 40 && !Same(code, e.Label)) { e.Code = code; }
                }
            }
            return m;
        }

        /// <summary>
        /// A column of names or codes beside the grid, not one of its columns: nearly every text in it is different.
        /// Looks only at rows that have a name in <paramref name="side"/>.
        /// </summary>
        private static bool Names(XlsxSheet s, int column, int side, int from, int rows)
        {
            int n = 0, length = 0, gap = 0;
            var different = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int r = from; r < rows; r++)
            {
                if (!IsLabel(s.At(r, side)))
                {
                    if (++gap > 5 && n > 0) { break; } // something else further down, such as a legend
                    continue;
                }
                gap = 0;
                string text = s.At(r, column);
                if (text.Length == 0) { continue; }
                n++;
                length += text.Length;
                different.Add(text);
            }
            return n >= MinElements && different.Count * 5 > n * 3 && length > n * (n >= 6 ? 3 : 6);
        }

        private static bool Below(XlsxSheet s, int row, int column, string key, int rows)
        {
            for (int r = row + 1; r < rows; r++) { if (Same(Key(s.At(r, column)), key)) { return true; } }
            return false;
        }

        /// <summary>
        /// Pairs the headings with the rows: by text, and between two pairs that fit by position, because one of the
        /// two is often misspelt.
        /// </summary>
        private static void Align(XlsxSheet s, Frame f, int rows, int columns, ClashMatrix m, out List<int> rowAt, out List<int> columnAt,
            out Dictionary<int, int> ofRow, out Dictionary<int, int> ofColumn)
        {
            var across = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = f.Column + 1; c < columns; c++)
            {
                string label = s.At(f.Row, c);
                if (IsLabel(label) && !across.ContainsKey(Key(label)) && !Names(s, c, f.Column, f.Row + 1, rows)) { across[Key(label)] = c; }
            }
            rowAt = new List<int>();
            var texts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int last = f.Row, start = -1;
            for (int r = f.Row + 1; r < rows; r++)
            {
                if (!IsLabel(s.At(r, f.Column))) { continue; }
                if (across.ContainsKey(Key(s.At(r, f.Column)))) { last = r; if (start < 0) { start = r; } }
            }
            int firstColumn = across.Where(kv => HasRow(s, f, kv.Key, last)).Min(kv => kv.Value), lastColumn = across.Where(kv => HasRow(s, f, kv.Key, last)).Max(kv => kv.Value);
            // The first element often has a row but no column, or the other way round: take the label next to the edge too.
            for (int r = f.Row + 1; r <= Math.Min(last + 1, rows - 1); r++)
            {
                string label = s.At(r, f.Column);
                if (!IsLabel(label)) { if (r > last) { break; } continue; }
                if (r > last && !HasCells(s, r, firstColumn, lastColumn, 2)) { break; }
                // The heading of the names is not an element; an element at the edge has a cell of its own.
                if (r < start && !HasCells(s, r, firstColumn, lastColumn, 1)) { continue; }
                rowAt.Add(r);
            }
            columnAt = new List<int>();
            for (int c = Math.Max(f.Column + 1, firstColumn - 1); c <= Math.Min(lastColumn + 1, columns - 1); c++) 
            {
                if (!IsLabel(s.At(f.Row, c))) { continue; }
                bool edge = c < firstColumn || c > lastColumn;
                if (edge && (Names(s, c, f.Column, f.Row + 1, rows) || !rowAt.Any(r => s.At(r, c).Length > 0))) { continue; }
                columnAt.Add(c);
            }

            ofRow = new Dictionary<int, int>();
            ofColumn = new Dictionary<int, int>();
            var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (int r in rowAt)
            {
                string label = Clean(s.At(r, f.Column));
                ofRow[r] = m.Elements.Count;
                if (!byKey.ContainsKey(Key(label))) { byKey[Key(label)] = m.Elements.Count; }
                m.Elements.Add(Describe(label, null));
            }
            var unmatched = new List<int>();
            for (int i = 0; i < columnAt.Count; i++)
            {
                int e;
                if (byKey.TryGetValue(Key(s.At(f.Row, columnAt[i])), out e) && !ofColumn.ContainsValue(e)) { ofColumn[columnAt[i]] = e; }
                else { unmatched.Add(i); }
            }
            foreach (int i in unmatched)
            {
                string label = Clean(s.At(f.Row, columnAt[i]));
                int before = i - 1, e = -1, n;
                if (before >= 0 && ofColumn.TryGetValue(columnAt[before], out n)) { e = n + 1; }
                else if (i + 1 < columnAt.Count && ofColumn.TryGetValue(columnAt[i + 1], out n)) { e = n - 1; }
                if (e >= 0 && e < rowAt.Count && !ofColumn.ContainsValue(e))
                {
                    ofColumn[columnAt[i]] = e;
                    m.Notes.Add("The column says '" + label + "', the row says '" + m.Elements[e].Label + "'. They were taken as the same element, with the name of the row.");
                    continue;
                }
                ofColumn[columnAt[i]] = m.Elements.Count;
                m.Elements.Add(Describe(label, null));
            }
        }

        private static bool HasRow(XlsxSheet s, Frame f, string key, int last)
        {
            for (int r = f.Row + 1; r <= last; r++) { if (Same(Key(s.At(r, f.Column)), key)) { return true; } }
            return false;
        }

        private static bool HasCells(XlsxSheet s, int row, int from, int to, int least)
        {
            int n = 0;
            for (int c = from; c <= to; c++) { if (s.At(row, c).Length > 0) { n++; } }
            return n >= least;
        }

        private static void Cells(IList<XlsxSheet> book, XlsxSheet s, Frame f, ClashMatrix m, List<int> rowAt, List<int> columnAt, Dictionary<int, int> ofRow, Dictionary<int, int> ofColumn)
        {
            var cells = new List<Tuple<int, int, string, string>>(); // a, b, text, colour
            var values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (int r in rowAt)
            {
                foreach (int c in columnAt)
                {
                    string text = Clean(s.At(r, c)).TrimEnd('*').Trim();
                    if (text.Length == 0 || NoTest.IsMatch(text)) { continue; }
                    cells.Add(Tuple.Create(ofRow[r], ofColumn[c], text, Colour(s.Fill(r, c))));
                    int n;
                    values.TryGetValue(text, out n);
                    values[text] = n + 1;
                }
            }
            if (cells.Count == 0 || values.Count > 25) { return; } // not a clash grid but some other table

            // C is "clearance" beside H, and a priority beside A and B: only the cells together say which.
            bool types = values.Keys.All(v => TypeCell.IsMatch(v)) && values.Keys.Any(v => TypeOf(v) == MatrixTestType.Hard);
            bool marks = !types && values.Keys.All(v => Regex.IsMatch(v, @"^(x|\u2713|\u2714|yes|y|1)$", Loose));
            var colours = new HashSet<string>(cells.Select(c => c.Item4).Where(c => c != null));
            Dictionary<int, string> own = types || marks ? ElementPriorities(s, f, rowAt, ofRow) : null;
            bool byColour = (types || marks) && colours.Count > 1 && colours.Count <= 10;
            Dictionary<string, string> names = byColour ? ColourNames(book, s, f, cells, rowAt, columnAt) : null;

            var pairs = new Dictionary<long, string>();
            int differ = 0, noColour = 0;
            foreach (var cell in cells)
            {
                int a = cell.Item1, b = cell.Item2;
                long pair = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                string seen;
                if (pairs.TryGetValue(pair, out seen))
                {
                    if (!Same(seen, cell.Item3)) { differ++; }
                    continue;
                }
                pairs[pair] = cell.Item3;
                var t = new MatrixTest { A = a, B = b };
                if (types)
                {
                    t.Type = TypeOf(cell.Item3);
                    double mm;
                    Match number = TypeCell.Match(cell.Item3);
                    if (number.Groups[2].Success && Number(number.Groups[2].Value, out mm)) { t.Mm = mm; }
                }
                else if (!marks) { t.Priority = cell.Item3; }
                if (byColour)
                {
                    if (cell.Item4 == null) { noColour++; }
                    else { t.Priority = names[cell.Item4]; }
                }
                else if (own != null && own.ContainsKey(a) && own.ContainsKey(b)) { t.Priority = Lower(own[a], own[b]); }
                if (t.Priority != null) { AddPriority(m, t.Priority, byColour || !types && !marks ? cell.Item4 : null); }
                t.Name = m.Elements[a].Label + " VS " + m.Elements[b].Label;
                m.Tests.Add(t);
            }
            if (differ > 0) { m.Notes.Add(differ + " pair(s) are in the matrix twice with different values; the first one was used."); }
            if (byColour)
            {
                m.Notes.Add("The priority was read from the colour of the cells" + (noColour > 0 ? "; " + noColour + " test(s) have no colour, so no priority." : "."));
            }
            else if (own != null && m.Tests.Any(t => t.Priority != null))
            {
                m.Notes.Add("This grid gives a priority per element, not per test. A test got the less important one of its two elements.");
            }
            if (types && m.Tests.Any(t => t.Mm.HasValue)) { m.Notes.Add("A number in a cell, as in 'H-25', was read as millimetres."); }
            Order(m);
        }

        /// <summary>The legend's word for a colour (a cell of that colour with a text in it or right of it), else a plain name.</summary>
        private static Dictionary<string, string> ColourNames(IList<XlsxSheet> book, XlsxSheet s, Frame f, List<Tuple<int, int, string, string>> cells, List<int> rowAt, List<int> columnAt)
        {
            var names = new Dictionary<string, string>();
            foreach (string colour in cells.Where(c => c.Item4 != null).GroupBy(c => c.Item4).OrderBy(g => g.Count()).Select(g => g.Key))
            {
                string name = null;
                // The sheet of the grid first, then the others (a separate legend).
                var fills = book.OrderBy(x => x == s ? 0 : 1).SelectMany(x => x.Fills.Where(y => Colour(y.Value) == colour).OrderBy(y => y.Key).Select(y => new { Sheet = x, y.Key }));
                foreach (var fill in fills)
                {
                    int r = (int)(fill.Key >> 20), c = (int)(fill.Key & 0xFFFFF);
                    if (fill.Sheet == s && r >= f.Row && r <= rowAt[rowAt.Count - 1] && c >= columnAt[0] && c <= columnAt[columnAt.Count - 1]) { continue; }
                    for (int k = c; k <= c + 3 && name == null; k++)
                    {
                        string text = Clean(fill.Sheet.At(r, k));
                        if (text.Length < 3) { continue; }
                        text = text.Split(new[] { " - ", ". ", ": ", "\u2013" }, StringSplitOptions.None)[0].Trim();
                        if (text.Length <= 60 && !names.ContainsValue(text)) { name = text; }
                    }
                    if (name != null) { break; }
                }
                names[colour] = name ?? "Priority " + (names.Count + 1).ToString(CultureInfo.InvariantCulture);
            }
            return names;
        }

        private static Dictionary<int, string> ElementPriorities(XlsxSheet s, Frame f, List<int> rowAt, Dictionary<int, int> ofRow)
        {
            for (int c = 0; c < f.Column + 1; c++)
            {
                bool heading = false;
                for (int r = 0; r <= f.Row + 1; r++) { heading |= Regex.IsMatch(s.At(r, c), "priority", Loose) && r < rowAt[0]; }
                if (!heading) { continue; }
                var result = new Dictionary<int, string>();
                foreach (int r in rowAt)
                {
                    string p = Clean(s.Wide(r, c));
                    if (p.Length > 0 && p.Length <= 20) { result[ofRow[r]] = p; }
                }
                if (result.Count > rowAt.Count / 2 && result.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() <= 10) { return result; }
            }
            return null;
        }

        private static string Lower(string a, string b)
        {
            return Rank(a) >= Rank(b) ? a : b;
        }

        /// <summary>A before B, 1 before 2, high before medium before low; -1 for any other word.</summary>
        private static int Rank(string p)
        {
            string s = p.Trim().ToUpperInvariant();
            // High, medium and low as one letter; other letters in their order.
            if (s.Length == 1) { return s == "H" ? 2 : s == "M" ? 3 : s == "L" ? 4 : s[0]; }
            Match n = Regex.Match(s, @"\d+");
            if (n.Success && n.Length < 6) { return int.Parse(n.Value, CultureInfo.InvariantCulture); }
            string[][] words = { new[] { "CRITICAL", "FIRST" }, new[] { "HIGH", "HP", "MAJOR", "SECOND" }, new[] { "MEDIUM", "MP", "THIRD" }, new[] { "LOW", "LP", "MINOR", "FOURTH" } };
            for (int i = 0; i < words.Length; i++) { if (words[i].Any(w => s.StartsWith(w, StringComparison.Ordinal))) { return i + 1; } }
            return -1;
        }

        private static void Order(ClashMatrix m)
        {
            if (m.Priorities.All(p => Rank(p.Key) >= 0))
            {
                List<KeyValuePair<string, string>> sorted = m.Priorities.OrderBy(p => Rank(p.Key)).ToList();
                m.Priorities.Clear();
                m.Priorities.AddRange(sorted);
            }
        }

        private static void Disciplines(XlsxSheet s, Frame f, ClashMatrix m, List<int> rowAt, Dictionary<int, int> ofRow, List<int> columnAt, Dictionary<int, int> ofColumn)
        {
            int best = -1;
            for (int c = 0; c < f.Column; c++)
            {
                for (int r = 0; r < rowAt[0]; r++)
                {
                    string text = s.At(r, c);
                    if (!DisciplineWord.IsMatch(text) || text.Length > 40) { continue; }
                    if (best < 0 || !Regex.IsMatch(text, "code|minor", Loose)) { best = c; }
                    break;
                }
                if (best == c) { break; }
            }
            string held = null;
            foreach (int r in rowAt)
            {
                string d = best < 0 ? "" : Clean(s.Wide(r, best));
                if (d.Length > 0) { held = d; }
                m.Elements[ofRow[r]].Discipline = held;
            }
            foreach (MatrixElement e in m.Elements)
            {
                if (e.Discipline == null) { continue; }
                // "Structure-Columns" with discipline Structure: the name is "Columns".
                if (e.Name.Length > e.Discipline.Length + 1 && e.Name.StartsWith(e.Discipline, StringComparison.OrdinalIgnoreCase) && "-_. :".IndexOf(e.Name[e.Discipline.Length]) >= 0)
                {
                    e.Name = e.Name.Substring(e.Discipline.Length + 1).Trim(' ', '-', '_', ':');
                }
            }
        }

        // ------------------------------------------------------------------ the other sheets

        /// <summary>A table with an element column and a code column ("Component Code").</summary>
        private static void Codes(ClashMatrix m, IList<XlsxSheet> sheets)
        {
            foreach (XlsxSheet s in sheets)
            {
                for (int r = 0; r < Math.Min(HeaderRows, s.Rows); r++)
                {
                    int code = Header(s, r, @"^(component|element|item|object|search set|set|clash)s?\s*codes?$");
                    int name = Header(s, r, @"^(component|element|item|object)s?(\s*names?)?$");
                    if (code < 0 || name < 0) { continue; }
                    int discipline = Header(s, r, DisciplineWord.ToString());
                    if (discipline < 0 && name > 0) { discipline = name - 1; }
                    string held = "";
                    for (int i = r + 1; i < s.Rows; i++)
                    {
                        string group = discipline < 0 ? "" : Clean(s.Wide(i, discipline));
                        if (group.Length > 0) { held = group; }
                        string value = Clean(s.At(i, code)), label = Key(s.At(i, name));
                        if (value.Length == 0 || label.Length == 0) { continue; }
                        List<MatrixElement> hits = m.Elements.Where(e => e.Code == null && (Same(Key(e.Label), label) || Same(Key(e.Name), label))).ToList();
                        if (hits.Count > 1) { hits = hits.Where(e => e.Discipline != null && Same(Stem(e.Discipline), Stem(held))).ToList(); }
                        if (hits.Count == 1) { hits[0].Code = value; }
                    }
                }
            }
        }

        /// <summary>A list names its elements only inside the test names; a grid in the same file knows their discipline and plain name.</summary>
        private static void Learn(ClashMatrix list, IEnumerable<ClashMatrix> grids)
        {
            foreach (MatrixElement e in list.Elements)
            {
                MatrixElement known = grids.SelectMany(g => g.Elements).FirstOrDefault(x => Same(Key(x.Label), Key(e.Label)) || (e.Code != null && (Same(x.Code, e.Code) || x.Aliases.Contains(e.Code, StringComparer.OrdinalIgnoreCase))));
                if (known == null) { continue; }
                e.Discipline = known.Discipline;
                e.Name = known.Name;
                e.Code = e.Code ?? known.Code;
            }
        }

        private static string Stem(string discipline) { return discipline.Length > 6 ? discipline.Substring(0, 6) : discipline; }

        /// <summary>A search set table: category, property, condition, value, and the element it is for.</summary>
        private static void SetRules(ClashMatrix m, IList<XlsxSheet> sheets)
        {
            foreach (XlsxSheet s in sheets)
            {
                for (int r = 0; r < Math.Min(HeaderRows, s.Rows); r++)
                {
                    int property = Header(s, r, @"^propert(y|ies)(\s*name)?$"), value = Header(s, r, @"^values?$"), category = Header(s, r, @"^cat[eo]"), condition = Header(s, r, @"^(conditions?|operators?)$");
                    if (property < 0 || value < 0 || category < 0) { continue; }
                    int element = -1, best = 0;
                    var labels = new HashSet<string>(m.Elements.SelectMany(e => new[] { Key(e.Label), Key(e.Value) }.Concat(e.Aliases)), StringComparer.OrdinalIgnoreCase);
                    for (int c = 0; c < Math.Min(s.Columns, 40); c++)
                    {
                        int hits = 0;
                        for (int i = r + 1; i < s.Rows; i++) { if (labels.Contains(Key(s.At(i, c)))) { hits++; } }
                        if (hits > best) { best = hits; element = c; }
                    }
                    if (element < 0) { continue; }
                    for (int i = r + 1; i < s.Rows; i++)
                    {
                        string key = Key(s.At(i, element)), wanted = Clean(s.At(i, value));
                        if (key.Length == 0 || wanted.Length == 0) { continue; }
                        MatrixElement e = m.Elements.FirstOrDefault(x => x.Rule == null && (Same(Key(x.Label), key) || Same(Key(x.Value), key) || x.Aliases.Contains(key, StringComparer.OrdinalIgnoreCase)));
                        if (e == null) { continue; }
                        e.Rule = new MatrixSetRule
                        {
                            Category = Clean(s.Wide(i, category)), Property = Clean(s.Wide(i, property)), Value = wanted,
                            Contains = condition >= 0 && Regex.IsMatch(s.Wide(i, condition), "contain|wildcard|like", Loose)
                        };
                    }
                    return;
                }
            }
        }

        private static void Parameters(ClashMatrix m, IList<XlsxSheet> sheets)
        {
            foreach (XlsxSheet s in sheets)
            {
                for (int r = 0; r < Math.Min(200, s.Rows); r++)
                {
                    for (int c = 0; c < Math.Min(20, s.Columns); c++)
                    {
                        if (!Regex.IsMatch(Clean(s.At(r, c)), @"^(shared |project )?parameter names?$", Loose)) { continue; }
                        // Names stand to the right of the words, or below them.
                        var names = new List<string>();
                        for (int k = c + 1; k < Math.Min(c + 8, s.Columns); k++) { names.Add(s.At(r, k)); }
                        if (names.All(n => n.Length == 0)) { for (int k = r + 1; k < Math.Min(r + 8, s.Rows); k++) { names.Add(s.At(k, c)); } }
                        foreach (string n in names.Select(Clean))
                        {
                            if (n.Length > 1 && n.Length <= 60 && !m.Parameters.Contains(n) && !Regex.IsMatch(n, "parameter|description", Loose)) { m.Parameters.Add(n); }
                        }
                    }
                }
            }
            // The one that is spoken of as a code first.
            List<string> sorted = m.Parameters.OrderByDescending(p => Regex.IsMatch(p, "code", Loose)).ToList();
            m.Parameters.Clear();
            m.Parameters.AddRange(sorted);
        }

        // ------------------------------------------------------------------ small things

        private static MatrixElement Describe(string label, string discipline)
        {
            var e = new MatrixElement { Label = label, Name = label, Discipline = discipline };
            Match code = LeadingCode.Match(label);
            if (code.Success)
            {
                e.Code = code.Groups[1].Value;
                string rest = label.Substring(code.Length).Trim(' ', '-', '_', ':', '.');
                if (rest.Length > 0) { e.Name = rest; }
            }
            return e;
        }

        public static MatrixTestType TypeOf(string text)
        {
            string s = (text ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) { return MatrixTestType.Unknown; }
            if (Regex.IsMatch(s, @"^(hc\b|hard.*conserv)", Loose)) { return MatrixTestType.HardConservative; }
            if (Regex.IsMatch(s, @"^(hard|h)(\b|[-_ ]?\d)", Loose)) { return MatrixTestType.Hard; }
            if (Regex.IsMatch(s, @"^(clearance|cl|c|soft|s)(\b|[-_ ]?\d)", Loose)) { return MatrixTestType.Clearance; }
            if (Regex.IsMatch(s, @"^(duplicates?|dup|d)(\b|[-_ ]?\d)", Loose)) { return MatrixTestType.Duplicates; }
            return MatrixTestType.Unknown;
        }

        private static void AddPriority(ClashMatrix m, string name, string colour)
        {
            int i = m.Priorities.FindIndex(p => Same(p.Key, name));
            if (i < 0) { m.Priorities.Add(new KeyValuePair<string, string>(name, colour)); }
        }

        /// <summary>White and light grey are paper, not a meaning.</summary>
        private static string Colour(string fill)
        {
            if (fill == null) { return null; }
            int v = int.Parse(fill.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            int r = v >> 16 & 255, g = v >> 8 & 255, b = v & 255;
            return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 20 ? null : fill;
        }

        private static bool IsLabel(string text)
        {
            string s = Clean(text);
            return s.Length > 1 && s.Any(char.IsLetter) && !NoTest.IsMatch(s) && s.Length <= 200;
        }

        private static string Clean(string text) { return Spaces.Replace(text ?? "", " ").Trim(); }

        private static string Key(string text) { return Clean(text).Replace(" / ", "/").TrimEnd('.', ':'); }

        private static string Null(string text) { return text.Length == 0 ? null : text; }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static bool Number(string text, out double value)
        {
            return double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
        }
    }
}
