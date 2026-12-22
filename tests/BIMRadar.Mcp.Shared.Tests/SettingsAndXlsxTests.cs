using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static readonly XNamespace Sml = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        private static Dictionary<string, XDocument> Workbook(string sheetName, int headerRows, params string[][] rows)
        {
            var memory = new MemoryStream();
            XlsxWriter.Write(memory, sheetName, rows.Select(r => (IList<string>)r).ToList(), headerRows);
            memory.Position = 0;
            var parts = new Dictionary<string, XDocument>();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    using (Stream s = e.Open()) { parts[e.FullName] = XDocument.Load(s); }   // throws on malformed XML
                }
            }
            return parts;
        }

        private static XElement Cell(Dictionary<string, XDocument> parts, string reference)
        {
            return parts["xl/worksheets/sheet1.xml"].Descendants(Sml + "c").SingleOrDefault(c => (string)c.Attribute("r") == reference);
        }

        private static string CellString(Dictionary<string, XDocument> parts, string reference)
        {
            XElement c = Cell(parts, reference);
            True((string)c.Attribute("t") == "inlineStr", reference + " is a text cell");
            return c.Element(Sml + "is").Element(Sml + "t").Value;
        }

        private static void RegisterSettingsAndXlsx()
        {
            Add("switches: refusal messages name the switch and where it is", () =>
            {
                var off = McpSettings.Closed(null, "P");
                string where = "in BIMRadar \u2192 MCP Settings";
                True(PermissionGate.Check("t", PermissionLevel.Write, off).Contains("turn on Allow changes to the model " + where), "write");
                True(PermissionGate.Check("t", PermissionLevel.Delete, off).Contains("turn on Allow changes to the model and Allow delete " + where), "delete");
                True(PermissionGate.Check("t", PermissionLevel.RunCode, off).Contains("turn on Allow changes to the model and Allow run code and routines " + where), "run code");
                True(PermissionGate.Check("t", PermissionLevel.Export, off).Contains("turn on Allow overwriting export files " + where), "export");
                Equal("somethingElse", Switches.Name("somethingElse"), "unknown key");
            });

            Add("settings: Save writes the four switches, keeps unknown keys and order, keeps a .bak and leaves no temp file", () =>
            {
                string dir = TempDir(); string path = Path.Combine(dir, "settings.json");
                File.WriteAllText(path, "{\"_note\": \"mine\", \"future\": {\"a\": [1, 2.5, true, null]}, \"allowWrites\": true, \"teamRoutinesFolder\": \"%USERPROFILE%\\\\t\", \"allowDelete\": \"oops\"}");
                var store = new SettingsStore(path);
                True(store.Save(false, true, false, true, null) == null, "saved");
                McpSettings s = store.Load();
                True(!s.AllowWrites && s.AllowDelete && !s.AllowRunCode && s.AllowExportOverwrite && s.Problem == null, "values apply at the next read; the bad value is repaired");
                var d = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path));
                Equal("_note,future,allowWrites,teamRoutinesFolder,allowDelete,allowRunCode,allowExportOverwrite", string.Join(",", d.Keys), "order");
                Equal("mine", d["_note"], "a user's note is kept");
                Equal("{\"a\":[1,2.5,true,null]}", Json.Serialize(d["future"]), "unknown key kept");
                Equal("%USERPROFILE%\\t", store.StoredTeamRoutinesFolder(), "null leaves the folder as written");
                True(File.Exists(path + ".bak"), "backup");
                True(!Directory.GetFiles(dir).Any(f => f.Contains(".tmp-")), "no temp file");

                True(store.Save(true, true, true, true, " D:\\other ") == null, "folder changed");
                Equal("D:\\other", store.StoredTeamRoutinesFolder(), "trimmed");
                True(store.Save(true, true, true, true, "") == null, "folder removed");
                True(store.StoredTeamRoutinesFolder() == null && !File.ReadAllText(path).Contains("teamRoutinesFolder"), "key gone");
            });

            Add("settings: Save never overwrites a broken file, refuses odd paths and creates a missing file", () =>
            {
                string dir = TempDir(); string path = Path.Combine(dir, "sub", "settings.json");
                var store = new SettingsStore(path);
                True(store.Save(true, false, true, false, null) == null, "created");
                True(!store.Load().AllowDelete && store.Load().AllowRunCode, "values");
                True(store.Save(false, false, false, false, "a\"b") != null && store.Load().AllowRunCode, "refused path changes nothing");
                File.WriteAllText(path, "{ nope");
                string msg = store.Save(true, true, true, true, null);
                True(msg != null && msg.Contains("not valid JSON"), "refused: " + msg);
                Equal("{ nope", File.ReadAllText(path), "untouched");
            });

            Add("settings: switching everything off in a file with the old generated note stays off (no upgrade at the next start)", () =>
            {
                string path = Path.Combine(TempDir(), "settings.json");
                File.WriteAllText(path, "{\"_note\": \"" + SettingsStore.OldDefaultNote + "\", \"allowWrites\": true, \"allowDelete\": false, \"allowRunCode\": false, \"allowExportOverwrite\": false}");
                var store = new SettingsStore(path);
                True(store.Save(false, false, false, false, null) == null, "saved");
                string note;
                True(!store.UpgradeOldDefault(out note), "not upgraded");
                True(!store.Load().AllowWrites && !store.Load().AllowRunCode, "still off");
            });

            Add("xlsx: the parts of a workbook are there, well formed and wired together", () =>
            {
                var p = Workbook("Doors", 1, new[] { "Mark", "Width" }, new[] { "D1", "900" });
                Equal("[Content_Types].xml,_rels/.rels,xl/_rels/workbook.xml.rels,xl/styles.xml,xl/workbook.xml,xl/worksheets/sheet1.xml",
                    string.Join(",", p.Keys.OrderBy(k => k, StringComparer.Ordinal)), "parts");
                foreach (XElement o in p["[Content_Types].xml"].Root.Elements().Where(e => e.Name.LocalName == "Override"))
                {
                    True(p.ContainsKey(((string)o.Attribute("PartName")).TrimStart('/')), "override points at a part");
                }
                True(p["_rels/.rels"].Root.Elements().Any(e => (string)e.Attribute("Target") == "xl/workbook.xml"), "package relationship");
                Equal("worksheets/sheet1.xml,styles.xml", string.Join(",", p["xl/_rels/workbook.xml.rels"].Root.Elements().Select(e => (string)e.Attribute("Target"))), "workbook relationships");
                Equal("Doors", (string)p["xl/workbook.xml"].Descendants(Sml + "sheet").Single().Attribute("name"), "sheet name");
            });

            Add("xlsx: header row is bold, frozen and has the autofilter; several heading rows freeze below the last", () =>
            {
                var p = Workbook("S", 1, new[] { "A", "B", "C" }, new[] { "1", "2", "3" }, new[] { "4", "5", "6" });
                XElement pane = p["xl/worksheets/sheet1.xml"].Descendants(Sml + "pane").Single();
                Equal("1", (string)pane.Attribute("ySplit"), "split"); Equal("A2", (string)pane.Attribute("topLeftCell"), "top"); Equal("frozen", (string)pane.Attribute("state"), "frozen");
                Equal("A1:C3", (string)p["xl/worksheets/sheet1.xml"].Descendants(Sml + "autoFilter").Single().Attribute("ref"), "filter");
                Equal("'S'!$A$1:$C$3", p["xl/workbook.xml"].Descendants(Sml + "definedName").Single().Value, "filter name");
                Equal("1", (string)Cell(p, "A1").Attribute("s"), "bold style");
                True(Cell(p, "A2").Attribute("s") == null, "data is plain");

                var two = Workbook("S", 2, new[] { "Group", "" }, new[] { "A", "2024" }, new[] { "1", "2" });
                Equal("2", (string)two["xl/worksheets/sheet1.xml"].Descendants(Sml + "pane").Single().Attribute("ySplit"), "split after two");
                Equal("A2:B3", (string)two["xl/worksheets/sheet1.xml"].Descendants(Sml + "autoFilter").Single().Attribute("ref"), "filter on the last heading row");
                Equal("2024", CellString(two, "B2"), "a numeric heading stays text");
            });

            Add("xlsx: numbers are numbers, everything that could be changed by guessing stays text", () =>
            {
                string[] numbers = { "0", "7", "-12", "12.50", "0.5", "123456789012345" };
                string[] texts = { "007", "1,200", "12,5", "12 m", "12.5 m\u00B2", "1e5", "+3", ".5", "3.", " 4", "4\n", "1234567890123456", "A101", "-", "NaN", "\u0661\u0662" };
                var row = numbers.Concat(texts).ToArray();
                var p = Workbook("S", 1, row.Select((v, i) => "h" + i).ToArray(), row);
                for (int i = 0; i < row.Length; i++)
                {
                    XElement c = Cell(p, XlsxWriter.ColumnName(i) + "2");
                    if (i < numbers.Length)
                    {
                        True(c.Attribute("t") == null, "number: " + row[i]);
                        Equal(row[i], c.Element(Sml + "v").Value, "value");
                    }
                    else { Equal(row[i], CellString(p, XlsxWriter.ColumnName(i) + "2"), "text kept"); }
                }
            });

            Add("xlsx: XML characters, line breaks, Arabic and Excel escape look-alikes survive; illegal characters are dropped", () =>
            {
                string arabic = "\u062C\u062F\u0648\u0644 \u0627\u0644\u0623\u0628\u0648\u0627\u0628";
                var p = Workbook(arabic, 1,
                    new[] { "<a & \"b\">", arabic },
                    new[] { "line1\r\nline2", "_x0041_" },
                    new[] { "a\u0001b\uD800c\uD83D\uDE00", "" });
                Equal("<a & \"b\">", CellString(p, "A1"), "xml");
                Equal(arabic, CellString(p, "B1"), "arabic");
                Equal(arabic, (string)p["xl/workbook.xml"].Descendants(Sml + "sheet").Single().Attribute("name"), "arabic sheet name");
                Equal("line1\nline2", CellString(p, "A2"), "line break");
                Equal("_x005F_x0041_", CellString(p, "B2"), "literal _x0041_ protected");
                Equal("abc\uD83D\uDE00", CellString(p, "A3"), "control and lone surrogate dropped, pair kept");
                True(Cell(p, "B3") == null, "empty cell omitted");
            });

            Add("xlsx: sheet names, column letters, long texts and empty tables", () =>
            {
                Equal("Schedule", XlsxWriter.SheetName(""), "empty");
                Equal("Schedule", XlsxWriter.SheetName("history"), "reserved");
                Equal("a_b_c_d_e_f_g", XlsxWriter.SheetName("a[b]c:d*e?f/g"), "illegal");
                Equal(31, XlsxWriter.SheetName(new string('x', 40)).Length, "length");
                Equal("O'x", XlsxWriter.SheetName("'O'x'"), "apostrophes at the ends");
                var p = Workbook("O'x", 1, new[] { "h" });
                Equal("'O''x'!$A$1:$A$1", p["xl/workbook.xml"].Descendants(Sml + "definedName").Single().Value, "apostrophe doubled in the reference");
                Equal("A,Z,AA,AZ,BA,ZZ,AAA", string.Join(",", new[] { 0, 25, 26, 51, 52, 701, 702 }.Select(XlsxWriter.ColumnName)), "letters");
                Equal(XlsxWriter.MaxCellText, CellString(Workbook("S", 1, new[] { new string('y', 40000) }), "A1").Length, "cut to Excel's limit");
                Throws<ArgumentException>(() => XlsxWriter.Write(new MemoryStream(), "S", new List<IList<string>>(), 1));
            });

            Add("schedule headings: one row, or more when headings are grouped", () =>
            {
                Func<int, int, CellSpan> S = (r, c) => new CellSpan(r, c);
                Equal(1, ScheduleHeadings.HeaderRows(new[] { S(1, 1), S(1, 1) }, 5), "plain");
                Equal(2, ScheduleHeadings.HeaderRows(new[] { S(2, 1), S(1, 2), S(1, 1) }, 5), "group beside single columns");
                Equal(2, ScheduleHeadings.HeaderRows(new[] { S(1, 3) }, 5), "one group over all columns");
                Equal(1, ScheduleHeadings.HeaderRows(new[] { S(3, 1) }, 1), "never more than the body");
                Equal(0, ScheduleHeadings.HeaderRows(new CellSpan[0], 0), "no body");
            });
        }
    }
}
