using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>
    /// A minimal .xlsx (one sheet) written with System.IO.Compression only: bold header rows, frozen below them, an autofilter on the last header row,
    /// column widths from the content. Texts are inline strings; a data cell that is a plain number is stored as a number.
    /// </summary>
    public static class XlsxWriter
    {
        public const int MaxRows = 1048576;
        public const int MaxColumns = 16384;
        public const int MaxCellText = 32767;

        private const string XmlHead = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        // Plain invariant numbers only. A leading zero ("007"), a unit ("12 m"), a thousands separator or a decimal comma keeps the cell a text,
        // because guessing would change what the schedule says.
        private static readonly Regex Number = new Regex(@"\A-?(0|[1-9][0-9]*)(\.[0-9]+)?\z", RegexOptions.CultureInvariant);
        // Excel reads "_x0041_" in a text as the character U+0041; a literal one has to be protected.
        private static readonly Regex EscapeLike = new Regex("_(?=x[0-9A-Fa-f]{4}_)", RegexOptions.CultureInvariant);

        /// <summary>Writes the workbook into <paramref name="output"/> (left open). The first <paramref name="headerRows"/> rows are the header.</summary>
        public static void Write(Stream output, string sheetName, IList<IList<string>> rows, int headerRows)
        {
            if (output == null) { throw new ArgumentNullException("output"); }
            if (rows == null) { throw new ArgumentNullException("rows"); }
            int columns = 0;
            foreach (IList<string> r in rows) { columns = Math.Max(columns, r.Count); }
            if (columns == 0) { throw new ArgumentException("There are no columns to write."); }
            if (rows.Count > MaxRows || columns > MaxColumns) { throw new ArgumentException("The table is larger than an Excel sheet can hold (" + MaxRows + " rows, " + MaxColumns + " columns)."); }
            headerRows = Math.Max(0, Math.Min(headerRows, rows.Count));

            string name = SheetName(sheetName);
            string filter = headerRows == 0 ? null : "A" + headerRows + ":" + ColumnName(columns - 1) + rows.Count;

            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                Part(zip, "[Content_Types].xml", XmlHead
                    + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                    + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                    + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                    + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                    + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                    + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                    + "</Types>");
                Part(zip, "_rels/.rels", XmlHead
                    + "<Relationships xmlns=\"" + PackageRelNs + "\">"
                    + "<Relationship Id=\"rId1\" Type=\"" + RelNs + "/officeDocument\" Target=\"xl/workbook.xml\"/>"
                    + "</Relationships>");
                Part(zip, "xl/workbook.xml", XmlHead
                    + "<workbook xmlns=\"" + MainNs + "\" xmlns:r=\"" + RelNs + "\">"
                    + "<sheets><sheet name=\"" + Escape(name) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets>"
                    + (filter == null ? "" : "<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">"
                        + Escape("'" + name.Replace("'", "''") + "'!$A$" + headerRows + ":$" + ColumnName(columns - 1) + "$" + rows.Count) + "</definedName></definedNames>")
                    + "</workbook>");
                Part(zip, "xl/_rels/workbook.xml.rels", XmlHead
                    + "<Relationships xmlns=\"" + PackageRelNs + "\">"
                    + "<Relationship Id=\"rId1\" Type=\"" + RelNs + "/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                    + "<Relationship Id=\"rId2\" Type=\"" + RelNs + "/styles\" Target=\"styles.xml\"/>"
                    + "</Relationships>");
                // cell style 0 = normal, 1 = header (bold)
                Part(zip, "xl/styles.xml", XmlHead
                    + "<styleSheet xmlns=\"" + MainNs + "\">"
                    + "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
                    + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
                    + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
                    + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                    + "<cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
                    + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs>"
                    + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>"
                    + "</styleSheet>");
                WriteSheet(zip, rows, columns, headerRows, filter);
            }
        }

        private static void WriteSheet(ZipArchive zip, IList<IList<string>> rows, int columns, int headerRows, string filter)
        {
            var width = new int[columns];
            foreach (IList<string> r in rows)
            {
                for (int c = 0; c < r.Count; c++) { if (r[c] != null) { width[c] = Math.Max(width[c], r[c].Length); } }
            }

            using (var w = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open(), new UTF8Encoding(false)))
            {
                w.Write(XmlHead);
                w.Write("<worksheet xmlns=\"" + MainNs + "\">");
                w.Write("<dimension ref=\"A1:" + ColumnName(columns - 1) + Math.Max(1, rows.Count) + "\"/>");
                w.Write("<sheetViews><sheetView workbookViewId=\"0\">");
                if (headerRows > 0)
                {
                    string top = "A" + (headerRows + 1);
                    w.Write("<pane ySplit=\"" + headerRows + "\" topLeftCell=\"" + top + "\" activePane=\"bottomLeft\" state=\"frozen\"/>");
                    w.Write("<selection pane=\"bottomLeft\" activeCell=\"" + top + "\" sqref=\"" + top + "\"/>");
                }
                w.Write("</sheetView></sheetViews>");
                w.Write("<sheetFormatPr defaultRowHeight=\"15\"/>");
                w.Write("<cols>");
                for (int c = 0; c < columns; c++)
                {
                    int chars = Math.Max(8, Math.Min(60, width[c] + 3));
                    w.Write("<col min=\"" + (c + 1) + "\" max=\"" + (c + 1) + "\" width=\"" + chars + "\" customWidth=\"1\"/>");
                }
                w.Write("</cols><sheetData>");
                for (int i = 0; i < rows.Count; i++)
                {
                    bool header = i < headerRows;
                    string rowNumber = (i + 1).ToString(CultureInfo.InvariantCulture);
                    w.Write("<row r=\"" + rowNumber + "\">");
                    for (int c = 0; c < rows[i].Count; c++)
                    {
                        string value = rows[i][c];
                        if (string.IsNullOrEmpty(value)) { continue; }
                        string at = "<c r=\"" + ColumnName(c) + rowNumber + "\"" + (header ? " s=\"1\"" : "");
                        if (!header && IsNumber(value)) { w.Write(at + "><v>" + value + "</v></c>"); }
                        else { w.Write(at + " t=\"inlineStr\"><is><t xml:space=\"preserve\">" + CellText(value) + "</t></is></c>"); }
                    }
                    w.Write("</row>");
                }
                w.Write("</sheetData>");
                if (filter != null) { w.Write("<autoFilter ref=\"" + filter + "\"/>"); }
                w.Write("</worksheet>");
            }
        }

        private static void Part(ZipArchive zip, string path, string xml)
        {
            using (var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false))) { w.Write(xml); }
        }

        /// <summary>True when the text is stored as a number: a plain invariant number of at most 15 digits (more would be rounded by Excel).</summary>
        public static bool IsNumber(string text)
        {
            if (text == null || !Number.IsMatch(text)) { return false; }
            int digits = 0;
            foreach (char ch in text) { if (ch >= '0' && ch <= '9') { digits++; } }
            return digits <= 15;
        }

        /// <summary>0 = A, 25 = Z, 26 = AA.</summary>
        public static string ColumnName(int index)
        {
            var sb = new StringBuilder();
            for (int n = index + 1; n > 0; n = (n - 1) / 26) { sb.Insert(0, (char)('A' + (n - 1) % 26)); }
            return sb.ToString();
        }

        /// <summary>A name Excel accepts: at most 31 characters, none of [ ] : * ? / \, no apostrophe at either end, not empty and not "History".</summary>
        public static string SheetName(string wanted)
        {
            var sb = new StringBuilder();
            foreach (char ch in wanted ?? "") { sb.Append("[]:*?/\\".IndexOf(ch) >= 0 || char.IsControl(ch) ? '_' : ch); }
            string s = sb.ToString().Trim().Trim('\'');
            if (s.Length > 31) { s = Cut(s, 31).Trim().Trim('\''); }
            return s.Length == 0 || string.Equals(s, "History", StringComparison.OrdinalIgnoreCase) ? "Schedule" : s;
        }

        private static string CellText(string value)
        {
            string s = value.Replace("\r\n", "\n").Replace('\r', '\n');
            if (s.Length > MaxCellText) { s = Cut(s, MaxCellText); }
            return Escape(EscapeLike.Replace(s, "_x005F_"));
        }

        private static string Cut(string s, int length)
        {
            return s.Substring(0, char.IsHighSurrogate(s[length - 1]) ? length - 1 : length);
        }

        /// <summary>XML-escapes and drops the characters XML 1.0 does not allow (control characters, unpaired surrogates).</summary>
        private static string Escape(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '&') { sb.Append("&amp;"); }
                else if (ch == '<') { sb.Append("&lt;"); }
                else if (ch == '>') { sb.Append("&gt;"); }
                else if (ch == '"') { sb.Append("&quot;"); }
                else if (char.IsHighSurrogate(ch) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(ch).Append(s[++i]); }
                else if (char.IsSurrogate(ch) || ch == '\uFFFE' || ch == '\uFFFF') { }
                else if (ch < ' ' && ch != '\t' && ch != '\n') { }
                else { sb.Append(ch); }
            }
            return sb.ToString();
        }
    }
}
