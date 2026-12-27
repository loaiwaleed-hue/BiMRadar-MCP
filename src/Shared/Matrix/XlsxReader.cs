using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>One sheet: texts and fill colours by row and column, both from 0.</summary>
    public sealed class XlsxSheet
    {
        public string Name;
        public bool Hidden;
        public int Rows;
        public int Columns;
        internal readonly Dictionary<long, string> Texts = new Dictionary<long, string>();
        internal readonly Dictionary<long, string> Fills = new Dictionary<long, string>();
        internal readonly Dictionary<long, long> Merged = new Dictionary<long, long>();

        internal static long Key(int row, int column) { return ((long)row << 20) | (uint)column; }

        /// <summary>The trimmed text; "" when empty.</summary>
        public string At(int row, int column)
        {
            string s;
            return Texts.TryGetValue(Key(row, column), out s) ? s : "";
        }

        /// <summary>Like <see cref="At"/>, but every cell of a merged area has the text of the area.</summary>
        public string Wide(int row, int column)
        {
            string s = At(row, column);
            long anchor;
            if (s.Length > 0 || !Merged.TryGetValue(Key(row, column), out anchor)) { return s; }
            return Texts.TryGetValue(anchor, out s) ? s : "";
        }

        /// <summary>"#RRGGBB", or null without a fill.</summary>
        public string Fill(int row, int column)
        {
            string s;
            return Fills.TryGetValue(Key(row, column), out s) ? s : null;
        }

        /// <summary>A sheet from plain rows (used by the tests).</summary>
        public static XlsxSheet Of(string name, params string[][] rows)
        {
            var sheet = new XlsxSheet { Name = name, Rows = rows.Length };
            for (int r = 0; r < rows.Length; r++)
            {
                sheet.Columns = Math.Max(sheet.Columns, rows[r].Length);
                for (int c = 0; c < rows[r].Length; c++)
                {
                    if (!string.IsNullOrWhiteSpace(rows[r][c])) { sheet.Texts[Key(r, c)] = rows[r][c].Trim(); }
                }
            }
            return sheet;
        }

        public XlsxSheet Paint(int row, int column, string color)
        {
            Fills[Key(row, column)] = color;
            return this;
        }
    }

    /// <summary>
    /// Reads texts and solid fills of an .xlsx with the framework only. Formulas give the value Excel saved. Conditional
    /// formatting is not read.
    /// </summary>
    public static class XlsxReader
    {
        private const long MaxPart = 200L * 1024 * 1024;
        private const int MaxRows = 5000, MaxColumns = 1000;
        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace Draw = "http://schemas.openxmlformats.org/drawingml/2006/main";

        public static List<XlsxSheet> Read(string path)
        {
            // Open in Excel at the same time is fine.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { return Read(stream); }
        }

        public static List<XlsxSheet> Read(Stream stream)
        {
            ZipArchive zip;
            try { zip = new ZipArchive(stream, ZipArchiveMode.Read, true); }
            catch (InvalidDataException) { throw new InvalidDataException("This is not an .xlsx file. Open it in Excel and save it as .xlsx."); }
            using (zip)
            {
                XDocument book = Load(zip, "xl/workbook.xml");
                if (book == null) { throw new InvalidDataException("This file has no Excel workbook in it."); }
                XDocument links = Load(zip, "xl/_rels/workbook.xml.rels");
                var targets = new Dictionary<string, string>();
                if (links != null)
                {
                    foreach (XElement r in links.Root.Elements())
                    {
                        string target = (string)r.Attribute("Target") ?? "";
                        targets[(string)r.Attribute("Id")] = target.StartsWith("/", StringComparison.Ordinal) ? target.Substring(1) : "xl/" + target;
                    }
                }
                List<string> shared = SharedTexts(Load(zip, "xl/sharedStrings.xml"));
                List<string> fills = StyleFills(Load(zip, "xl/styles.xml"), ThemeColors(zip));
                var sheets = new List<XlsxSheet>();
                foreach (XElement s in book.Root.Elements(Main + "sheets").Elements(Main + "sheet"))
                {
                    string part;
                    string id = (string)s.Attribute(Rel + "id");
                    if (id == null || !targets.TryGetValue(id, out part)) { continue; }
                    XDocument doc = Load(zip, part);
                    if (doc == null || doc.Root.Name != Main + "worksheet") { continue; } // a chart sheet
                    sheets.Add(Sheet(doc, (string)s.Attribute("name"), (string)s.Attribute("state") != null && (string)s.Attribute("state") != "visible", shared, fills));
                }
                return sheets;
            }
        }

        private static XDocument Load(ZipArchive zip, string name)
        {
            ZipArchiveEntry entry = zip.GetEntry(name);
            if (entry == null) { return null; }
            if (entry.Length > MaxPart) { throw new InvalidDataException("The Excel file is too large to read."); }
            using (Stream s = entry.Open())
            using (XmlReader reader = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                return XDocument.Load(reader);
            }
        }

        private static XlsxSheet Sheet(XDocument doc, string name, bool hidden, List<string> shared, List<string> fills)
        {
            var sheet = new XlsxSheet { Name = name, Hidden = hidden };
            int nextRow = 0;
            foreach (XElement row in doc.Root.Elements(Main + "sheetData").Elements(Main + "row"))
            {
                int r = (int?)row.Attribute("r") - 1 ?? nextRow;
                nextRow = r + 1;
                if (r >= MaxRows) { break; }
                int nextColumn = 0;
                foreach (XElement cell in row.Elements(Main + "c"))
                {
                    int rowOfRef, c = nextColumn;
                    string at = (string)cell.Attribute("r");
                    if (at != null) { Position(at, out rowOfRef, out c); }
                    nextColumn = c + 1;
                    if (c >= MaxColumns) { break; }
                    int style = (int?)cell.Attribute("s") ?? 0;
                    string fill = style < fills.Count ? fills[style] : null;
                    if (fill != null) { sheet.Fills[XlsxSheet.Key(r, c)] = fill; }
                    string text = Text(cell, shared);
                    if (string.IsNullOrWhiteSpace(text)) { continue; }
                    sheet.Texts[XlsxSheet.Key(r, c)] = text.Trim();
                    sheet.Rows = Math.Max(sheet.Rows, r + 1);
                    sheet.Columns = Math.Max(sheet.Columns, c + 1);
                }
            }
            foreach (XElement m in doc.Root.Elements(Main + "mergeCells").Elements(Main + "mergeCell"))
            {
                string[] ends = ((string)m.Attribute("ref") ?? "").Split(':');
                if (ends.Length != 2) { continue; }
                int r0, c0, r1, c1;
                Position(ends[0], out r0, out c0);
                Position(ends[1], out r1, out c1);
                for (int r = r0; r <= Math.Min(r1, MaxRows); r++)
                {
                    for (int c = c0; c <= Math.Min(c1, MaxColumns); c++) { sheet.Merged[XlsxSheet.Key(r, c)] = XlsxSheet.Key(r0, c0); }
                }
            }
            return sheet;
        }

        private static string Text(XElement cell, List<string> shared)
        {
            string type = (string)cell.Attribute("t");
            if (type == "inlineStr") { return RichText(cell.Element(Main + "is")); }
            string v = (string)cell.Element(Main + "v");
            if (v == null || type == "e") { return null; }
            if (type == "s")
            {
                int i;
                return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) && i >= 0 && i < shared.Count ? shared[i] : null;
            }
            double d;
            if (type == null || type == "n")
            {
                // 0.025 can be stored as 2.5000000000000001E-2
                if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { return d.ToString("G12", CultureInfo.InvariantCulture); }
            }
            return v;
        }

        private static string RichText(XElement item)
        {
            if (item == null) { return null; }
            var sb = new StringBuilder();
            // Not the phonetic runs (rPh).
            foreach (XElement t in item.Elements(Main + "t").Concat(item.Elements(Main + "r").Elements(Main + "t"))) { sb.Append((string)t); }
            return sb.ToString();
        }

        private static List<string> SharedTexts(XDocument doc)
        {
            return doc == null ? new List<string>() : doc.Root.Elements(Main + "si").Select(RichText).ToList();
        }

        /// <summary>The fill of every cell style; null without a solid fill.</summary>
        private static List<string> StyleFills(XDocument styles, List<string> theme)
        {
            var result = new List<string>();
            if (styles == null) { return result; }
            List<string> fills = styles.Root.Elements(Main + "fills").Elements(Main + "fill").Select(f =>
            {
                XElement p = f.Element(Main + "patternFill");
                return p == null || (string)p.Attribute("patternType") != "solid" ? null : Color(p.Element(Main + "fgColor"), theme);
            }).ToList();
            foreach (XElement xf in styles.Root.Elements(Main + "cellXfs").Elements(Main + "xf"))
            {
                int i = (int?)xf.Attribute("fillId") ?? 0;
                result.Add(i < fills.Count ? fills[i] : null);
            }
            return result;
        }

        private static string Color(XElement c, List<string> theme)
        {
            if (c == null) { return null; }
            string rgb = (string)c.Attribute("rgb");
            int? index = (int?)c.Attribute("theme");
            if (rgb == null && index.HasValue && index.Value < theme.Count) { rgb = theme[index.Value]; }
            if (rgb == null || rgb.Length < 6) { return null; }
            rgb = rgb.Substring(rgb.Length - 6);
            int value;
            if (!int.TryParse(rgb, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)) { return null; }
            double tint = (double?)c.Attribute("tint") ?? 0;
            Func<int, int> move = v => (int)Math.Round(tint < 0 ? v * (1 + tint) : v + (255 - v) * tint);
            return "#" + move(value >> 16 & 255).ToString("X2", CultureInfo.InvariantCulture) + move(value >> 8 & 255).ToString("X2", CultureInfo.InvariantCulture)
                + move(value & 255).ToString("X2", CultureInfo.InvariantCulture);
        }

        private static List<string> ThemeColors(ZipArchive zip)
        {
            XDocument doc = Load(zip, "xl/theme/theme1.xml");
            XElement scheme = doc == null ? null : doc.Descendants(Draw + "clrScheme").FirstOrDefault();
            if (scheme == null) { return new List<string>(); }
            List<string> colors = scheme.Elements().Select(e =>
            {
                XElement c = e.Elements().FirstOrDefault();
                return c == null ? null : (string)c.Attribute("lastClr") ?? (string)c.Attribute("val");
            }).ToList();
            // The file lists dark 1, light 1, dark 2, light 2; the cells count light 1, dark 1, light 2, dark 2.
            for (int i = 0; i + 1 < Math.Min(4, colors.Count); i += 2)
            {
                string held = colors[i];
                colors[i] = colors[i + 1];
                colors[i + 1] = held;
            }
            return colors;
        }

        private static void Position(string reference, out int row, out int column)
        {
            row = column = 0;
            foreach (char ch in reference)
            {
                if (ch >= 'A' && ch <= 'Z') { column = column * 26 + (ch - 'A' + 1); }
                else if (ch >= '0' && ch <= '9') { row = row * 10 + (ch - '0'); }
            }
            row--;
            column--;
        }
    }
}
