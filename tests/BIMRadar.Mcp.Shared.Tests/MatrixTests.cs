using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        // Invented tables; the shapes are the ones seen in real matrices.
        private static ClashMatrix FirstMatrix(params XlsxSheet[] sheets) { return MatrixReader.Find(sheets)[0]; }

        private static string Shown(ClashMatrix m)
        {
            return string.Join("; ", m.Tests.Select(t => m.Elements[t.A].Value + "/" + m.Elements[t.B].Value + " " + t.Priority + " " + t.Type + " " + t.Mm));
        }

        private static byte[] Workbook(string sheet, string shared, string styles)
        {
            var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            {
                Action<string, string> part = (name, text) =>
                {
                    using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) { w.Write(text); }
                };
                const string ns = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
                part("xl/workbook.xml", "<workbook " + ns + " xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"M\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                part("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                part("xl/worksheets/sheet1.xml", "<worksheet " + ns + ">" + sheet + "</worksheet>");
                part("xl/sharedStrings.xml", "<sst " + ns + ">" + shared + "</sst>");
                part("xl/styles.xml", "<styleSheet " + ns + ">" + styles + "</styleSheet>");
                part("xl/theme/theme1.xml", "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:themeElements><a:clrScheme name=\"x\"><a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1>"
                    + "<a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1><a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2><a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1></a:clrScheme></a:themeElements></a:theme>");
            }
            return bytes.ToArray();
        }

        private static ClashMatrix CheckMatrix()
        {
            var m = new ClashMatrix();
            m.Elements.Add(new MatrixElement { Label = "Walls", Code = "Q-Wall", Discipline = "A" });
            m.Elements.Add(new MatrixElement { Label = "Doors", Code = "Q-Door", Discipline = "A" });
            m.Elements.Add(new MatrixElement { Label = "Beams", Code = "S-Beam", Discipline = "S" });
            m.Elements.Add(new MatrixElement { Label = "Columns" });
            return m;
        }

        private static CheckPart Part(string value, params long[] elements)
        {
            var p = new CheckPart { Value = value };
            p.Elements.AddRange(elements);
            return p;
        }

        private static CheckRow Checked(string category, string type, int element, params CheckPart[] parts)
        {
            var r = new CheckRow { Category = category, Type = type, Element = element };
            r.Parts.AddRange(parts);
            return r;
        }

        private static string Selected(CheckResult r, CheckKind kind)
        {
            return string.Join("|", r.Groups.Single(g => g.Kind == kind).Lines.Select(l => string.Join(",", l.Elements)));
        }

        private static void RegisterMatrix()
        {
            Add("matrix excel: shared, inline and formula texts, numbers, merged cells and fills (own colour, theme colour with tint)", () =>
            {
                byte[] file = Workbook(
                    "<sheetData><row r=\"2\"><c r=\"B2\" t=\"s\" s=\"1\"><v>0</v></c><c r=\"C2\" t=\"inlineStr\"><is><r><t>two </t></r><r><t>runs</t></r></is></c><c r=\"D2\" t=\"str\"><f>1</f><v>calc</v></c></row>"
                    + "<row r=\"3\"><c r=\"C3\" s=\"2\"><v>2.5000000000000001E-2</v></c><c r=\"AA3\" t=\"e\"><v>#N/A</v></c><c r=\"AB3\"><v>7</v></c></row></sheetData><mergeCells><mergeCell ref=\"B2:B3\"/></mergeCells>",
                    "<si><t> first </t><rPh><t>no</t></rPh></si>",
                    "<fills><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFCC3322\"/></patternFill></fill><fill><patternFill patternType=\"solid\"><fgColor theme=\"4\" tint=\"-0.5\"/></patternFill></fill></fills>"
                    + "<cellXfs><xf fillId=\"0\"/><xf fillId=\"1\"/><xf fillId=\"2\"/></cellXfs>");
                XlsxSheet s = XlsxReader.Read(new MemoryStream(file)).Single();
                Equal("first|two runs|calc", s.At(1, 1) + "|" + s.At(1, 2) + "|" + s.At(1, 3), "texts");
                Equal("0.025||7", s.At(2, 2) + "|" + s.At(2, 26) + "|" + s.At(2, 27), "number, error, two-letter column");
                Equal("|first", s.At(2, 1) + "|" + s.Wide(2, 1), "merged");
                Equal("#CC3322 #223962", s.Fill(1, 1) + " " + s.Fill(2, 2), "fills");
                True(s.Fill(1, 2) == null, "no fill");
                bool refused = false;
                try { XlsxReader.Read(new MemoryStream(new byte[] { 1, 2, 3 })); }
                catch (InvalidDataException) { refused = true; }
                True(refused, "not an .xlsx");
            });

            Add("matrix list: names give the sides, metres become millimetres, a distance that is no number is told", () =>
            {
                ClashMatrix m = FirstMatrix(XlsxSheet.Of("Tests",
                    new[] { "SL", "Clash Test Name", "Clashing Type", "Value (m)", "Priority" },
                    new[] { "1", "A_QX.07_Walls_VS_QY.09_SteelBeams", "Hard", "0.025", "A" },
                    new[] { "2", "B_QX.07_Walls_VS_QX.07_Walls", "Clearance", "0.3 H / 0.6 V", "B" },
                    new[] { "3", "Everything", "Hard", "0.025", "A" },
                    new[] { "", "Remark: see the BEP" }));
                Equal("QX.07/QY.09 A Hard 25; QX.07/QX.07 B Clearance ", Shown(m), "tests");
                Equal("SteelBeams", m.Elements[1].Name, "name without its code");
                Equal(2, m.Notes.Count, string.Join(" ", m.Notes));
                Equal("A_QX.07_Walls_VS_QY.09_SteelBeams", m.Tests[0].Name, "the name stays as it is");
            });

            Add("matrix list: item columns win, a value without a unit is not used", () =>
            {
                ClashMatrix m = FirstMatrix(XlsxSheet.Of("Tests",
                    new[] { "Test name", "Item 1", "Item 2", "Test type", "Tolerance" },
                    new[] { "Doors in walls", "Walls", "Doors", "Hard (conservative)", "25" }));
                Equal("Walls/Doors  HardConservative ", Shown(m), "tests");
                True(m.Notes.Single().Contains("does not say mm or m"), m.Notes[0]);
            });

            Add("matrix grid: priorities, N is no test, codes, a misspelt heading and a code used twice", () =>
            {
                ClashMatrix m = FirstMatrix(XlsxSheet.Of("Grid",
                    new[] { "", "Dicipline", "", "Civil", "", "", "" },
                    new[] { "", "", "Elements", "RX-11 Roads", "SX-11 Footbridges", "SX-12 Bases", "EX-21 Cable Drums", "EX-22 Generators" },
                    new[] { "", "Civil", "RX-11 Roads", "" },
                    new[] { "", "Structure", "SX-11 Footbridges", "A" },
                    new[] { "", "", "SX-12 Bases ", "A", "N" },
                    new[] { "", "Electrical", "EX-22 Cable Drums", "C", "B", "n/a" },
                    new[] { "", "", "EX-22 Generators", "B", "B", "A", "C" }));
                Equal("SX-11/RX-11 A Unknown ; SX-12/RX-11 A Unknown ; EX-22/RX-11 C Unknown ; EX-22/SX-11 B Unknown ; EX-22/RX-11 B Unknown ; EX-22/SX-11 B Unknown ; EX-22/SX-12 A Unknown ; EX-22/EX-22 C Unknown ",
                    Shown(m), "C is a priority here, not clearance");
                Equal("A,B,C", string.Join(",", m.Priorities.Select(p => p.Key)), "order");
                Equal("Civil|Structure|Structure|Electrical|Electrical", string.Join("|", m.Elements.Select(e => e.Discipline)), "disciplines fill down");
                True(m.Notes.Any(n => n.Contains("The column says 'EX-21 Cable Drums'")), "misspelt");
                Equal("EX-22", m.SharedValues.Single(), "code used twice");
            });

            Add("matrix grid: types in the cells, priority by colour with the legend's words", () =>
            {
                XlsxSheet s = XlsxSheet.Of("Grid",
                    new[] { "Descipline", "Element", "A-Walls", "A-Doors", "S-Columns" },
                    new[] { "A", "A-Walls" },
                    new[] { "A", "A-Doors", "H" },
                    new[] { "S", "S-Columns", "H-35", "C" },
                    new[] { "S", "S-Beams", "NA", "H", "H" },
                    new string[0],
                    new[] { "", "", "", "Urgent - run these most often" },
                    new[] { "", "", "Later" })
                    .Paint(2, 2, "#CC3322").Paint(3, 2, "#CC3322").Paint(3, 3, "#EE9911").Paint(4, 3, "#EE9911").Paint(4, 4, "#BEBEBE")
                    .Paint(6, 2, "#CC3322").Paint(7, 2, "#EE9911");
                ClashMatrix m = FirstMatrix(s);
                Equal("A-Doors/A-Walls Urgent Hard ; S-Columns/A-Walls Urgent Hard 35; S-Columns/A-Doors Later Clearance ; S-Beams/A-Doors Later Hard ; S-Beams/S-Columns  Hard ",
                    Shown(m), "tests; grey is no priority");
                Equal("Walls,Doors,Columns,Beams", string.Join(",", m.Elements.Select(e => e.Name)), "names without the discipline");
                Equal("Urgent #CC3322", m.Priorities[0].Key + " " + m.Priorities[0].Value, "colour kept");
            });

            Add("matrix: other sheets give search set rules, codes and the parameter name; a list learns from its grid", () =>
            {
                XlsxSheet grid = XlsxSheet.Of("Grid",
                    new[] { "", "", "Clash Priority", "A", "B", "A" },
                    new[] { "", "", "Clash Group", "A-X-Walls", "B-X-Doors", "A-X-Pipes" },
                    new[] { "Discipline", "Clash Priority", "Elements", "Walls", "Doors", "Pipes" },
                    new[] { "Arch", "A", "Walls", "H-35" },
                    new[] { "Arch", "B", "Doors", "H-35", "H-35" },
                    new[] { "MEP", "A", "Pipes", "H-35", "H-35", "H-35" });
                XlsxSheet sets = XlsxSheet.Of("SET",
                    new[] { "Caterogy", "Property", "Conditions", "Value", "GROUP" },
                    new[] { "Item", "Name", "contains", "X06", "Pipes" },
                    new[] { "Item", "Source File", "equals", "W.nwc", "Walls" });
                XlsxSheet codes = XlsxSheet.Of("Codes",
                    new[] { "", "Components", "Component Code" }, new[] { "Arch", "Doors", "Q-Door" }, new[] { "", "Walls", "Q-Wall" },
                    new[] { "Parameter Name", "X_CODE", "X_Tier" });
                ClashMatrix m = FirstMatrix(grid, sets, codes);
                Equal("A,B,B,A,B,A", string.Join(",", m.Tests.Select(t => t.Priority)), "the less important of the two");
                Equal("Item/Name True X06", m.Elements[2].Rule.Category + "/" + m.Elements[2].Rule.Property + " " + m.Elements[2].Rule.Contains + " " + m.Elements[2].Rule.Value, "contains");
                True(!m.Elements[0].Rule.Contains && m.Elements[1].Rule == null, "equals; none");
                Equal("Q-Wall,Q-Door,Pipes", string.Join(",", m.Elements.Select(e => e.Value)), "codes, else the label");
                Equal("X_CODE,X_Tier", string.Join(",", m.Parameters), "parameters");

                ClashMatrix list = FirstMatrix(grid, XlsxSheet.Of("List",
                    new[] { "Clash test name", "Priority" }, new[] { "Walls VS Doors", "A" }, new[] { "Walls VS Pipes", "A" }, new[] { "Doors VS Pipes", "B" }, new[] { "Pipes VS Pipes", "B" }, new[] { "Doors VS Doors", "B" }));
                Equal("List Arch", list.Sheet + " " + list.Elements[0].Discipline, "discipline from the grid");
            });

            Add("matrix priorities: H, M and L are ordered high, medium, low", () =>
            {
                ClashMatrix m = FirstMatrix(XlsxSheet.Of("Tests", new[] { "Test name", "Priority" },
                    new[] { "Walls VS Doors", "L" }, new[] { "Walls VS Pipes", "M" }, new[] { "Doors VS Pipes", "H" }));
                Equal("H,M,L", string.Join(",", m.Priorities.Select(p => p.Key)), "order");
                ClashMatrix grid = FirstMatrix(XlsxSheet.Of("Grid",
                    new[] { "", "Priority", "", "M", "L", "H" },
                    new[] { "", "", "Elements", "Walls", "Doors", "Pipes" },
                    new[] { "", "M", "Walls" }, new[] { "", "L", "Doors", "x" }, new[] { "", "H", "Pipes", "x", "x" }));
                Equal("L,M,L", string.Join(",", grid.Tests.Select(t => t.Priority)), "the less important of the two elements");
            });

            Add("matrix: other tables are not taken for a matrix", () =>
            {
                Equal(0, MatrixReader.Find(new[] { XlsxSheet.Of("x"), XlsxSheet.Of("Revisions", new[] { "Revision", "Date", "Prepared by" }, new[] { "01", "Aug", "Me" }) }).Count, "none");
            });

            Add("matrix matching: Revit categories and types find their element; a tie finds nothing", () =>
            {
                var m = new ClashMatrix();
                foreach (string s in new[] { "A|Walls", "S|Walls", "A|Curtain wall mullions", "S|Framing", "H|Ducts/Acce/Fittings", "H|Pipes & fittings", "P|Pipes & fittings", "A|Speciality Equipment", "E|Electrical Equipment", "S|Light Pole Foundations", "S|Foundations" })
                {
                    m.Elements.Add(new MatrixElement { Discipline = s.Split('|')[0], Name = s.Split('|')[1], Label = s });
                }
                var all = new MatrixMatcher(m);
                Func<int, string> name = i => i < 0 ? "-" : m.Elements[i].Label;
                Equal("-", name(all.Suggest("Walls")), "two disciplines have walls");
                Equal("A|Curtain wall mullions", name(all.Suggest("Curtain Wall Mullions")), "mullions");
                Equal("S|Framing", name(all.Suggest("Structural Framing", "W Shapes", "W12X26")), "structural is the discipline");
                Equal("H|Ducts/Acce/Fittings", name(all.Suggest("Duct Accessories")), "accessories");
                Equal("H|Ducts/Acce/Fittings", name(all.Suggest("Flex Ducts")), "flex ducts");
                Equal("A|Speciality Equipment", name(all.Suggest("Specialty Equipment")), "spelling");
                Equal("-", name(all.Suggest("Mechanical Equipment")), "equipment alone is not enough");
                Equal("S|Light Pole Foundations", name(all.Suggest("Structural Foundations", "Light Pole Foundation", "600x600")), "the type says more");
                Equal("S|Foundations", name(all.Suggest("Structural Foundations", "Pile Cap")), "else the category");
                var one = new MatrixMatcher(m, new[] { "S" });
                Equal("S|Walls", name(one.Suggest("Walls")), "one discipline");
                Equal("-", name(one.Suggest("Pipes")), "not of this discipline");
            });

            Add("matrix parameter: one GUID per name everywhere; names Revit refuses", () =>
            {
                Equal("f03ecbaa-73ec-5d1d-9ce3-346ce352b16a", MatrixParameter.GuidOf("BIMRadar_Clash_Code").ToString(), "must never change");
                True(MatrixParameter.GuidOf("X") != MatrixParameter.GuidOf("Y") && MatrixParameter.GuidOf(" X ") == MatrixParameter.GuidOf("X"), "by name");
                True(MatrixParameter.Problem("My_Code 1") == null && MatrixParameter.Problem("a:b") != null && MatrixParameter.Problem(" ") != null, "names");
            });

            Add("matrix check: missing, unknown and mixed codes, unused elements by discipline, rows without an element", () =>
            {
                ClashMatrix m = CheckMatrix();
                var rows = new List<CheckRow>
                {
                    Checked("Walls", "W1", 0, Part(null, 1, 2)),
                    Checked("Walls", "W2", 0, Part("q-wall", 3)),
                    Checked("Doors", "D1", 1, Part("Q-Door", 4, 5), Part("OLD", 6), Part(null, 7)),
                    Checked("Pipes", "P1", -1, Part(null, 8, 9))
                };
                CheckResult r = ModelCheck.Run(m, rows, "P", CheckParameter.Fine, false, new[] { "A" });
                True(!r.Ready && r.Headline == "The model is not ready yet.", r.Headline);
                Equal("NoCode,UnknownCode,SeveralValues,Unused,NoElement", string.Join(",", r.Groups.Select(g => g.Kind)), "groups");
                Equal("1,2|7", Selected(r, CheckKind.NoCode), "only the elements without a code");
                Equal("6|3", Selected(r, CheckKind.UnknownCode), "one line per code");
                True(r.Groups[1].Lines[1].Text.Contains("writes it 'Q-Wall'"), "upper and lower case matter: " + r.Groups[1].Lines[1].Text);
                Equal("6,4,5", Selected(r, CheckKind.SeveralValues), "the empty one is no second code");
                Equal("Q-Wall   Walls|Columns", string.Join("|", r.Groups[3].Lines.Select(l => l.Text)), "discipline A and without one");
                Equal("", Selected(r, CheckKind.Unused).Replace("|", ""), "nothing to select");
                Equal("8,9", Selected(r, CheckKind.NoElement), "information");
                True(r.Groups[0].Title.Contains("2 row(s), 3 elements"), r.Groups[0].Title);
            });

            Add("matrix check: ready, also with rows without an element; unused elements are only pointed out", () =>
            {
                ClashMatrix m = CheckMatrix();
                var rows = new List<CheckRow> { Checked("Walls", "W1", 0, Part("Q-Wall", 1)), Checked("Pipes", "P1", -1, Part(null, 2)) };
                CheckResult r = ModelCheck.Run(m, rows, "P", CheckParameter.Fine, true);
                True(r.Ready && r.Headline.StartsWith("The model is ready") && r.Headline.Contains("uses 3 matrix element(s)"), r.Headline);
                Equal("Unused,NoElement", string.Join(",", r.Groups.Select(g => g.Kind)), "groups");
                rows.Add(Checked("Doors", "D", 1, Part("Q-Door", 3)));
                rows.Add(Checked("Beams", "B", 2, Part("S-Beam", 4)));
                rows.Add(Checked("Columns", "C", 3, Part("Columns", 5)));
                r = ModelCheck.Run(m, rows, "P", CheckParameter.Fine, true);
                Equal("The model is ready for the clash matrix.", r.Headline, "a label is the code of an element without one");
            });

            Add("matrix check: a model without any code of the table is not ready", () =>
            {
                CheckResult r = ModelCheck.Run(CheckMatrix(), new List<CheckRow> { Checked("Pipes", "P1", -1, Part(null, 1)) }, "P", CheckParameter.Fine, true);
                True(!r.Ready && r.Headline.Contains("nothing in it has a code"), r.Headline);
            });

            Add("matrix check: a parameter that is missing, not text or there twice; elements without a type", () =>
            {
                var none = Checked("Walls", "(no type)", 0, Part(null, 1));
                none.NoType = true;
                var rows = new List<CheckRow> { none };
                CheckResult r = ModelCheck.Run(CheckMatrix(), rows, "P", CheckParameter.Missing, true);
                True(!r.Ready && r.Groups[0].Kind == CheckKind.Parameter && r.Groups[0].Lines[0].Text.Contains("not in this model"), "missing");
                True(r.Groups[1].Lines[0].Text.Contains("without a type"), r.Groups[1].Lines[0].Text);
                foreach (CheckParameter state in new[] { CheckParameter.NotText, CheckParameter.SeveralOfOneName })
                {
                    r = ModelCheck.Run(CheckMatrix(), rows, "P", state, true);
                    Equal("Parameter", string.Join(",", r.Groups.Select(g => g.Kind)), "codes cannot be read: " + state);
                    True(!r.Ready, "not ready");
                }
            });

            Add("matrix choices per Revit model are kept on this PC", () =>
            {
                string path = Path.Combine(Path.GetTempPath(), "bimradar-test-" + Guid.NewGuid().ToString("N"), "m.json");
                True(MatrixRecent.Load(path, "a.rvt").OnTypes, "nothing yet: types");
                new MatrixRecent { File = "m.xlsx", Sheet = "S", IsGrid = true, Parameter = "P", OnTypes = false, Disciplines = new List<string> { "ST" } }.Save(path, "a.rvt");
                new MatrixRecent { File = "n.xlsx" }.Save(path, "b.rvt");
                MatrixRecent r = MatrixRecent.Load(path, "a.rvt");
                Equal("m.xlsx S True P False ST", r.File + " " + r.Sheet + " " + r.IsGrid + " " + r.Parameter + " " + r.OnTypes + " " + string.Join(",", r.Disciplines), "a");
                True(MatrixRecent.Load(path, "b.rvt").Disciplines == null, "b: all disciplines");
                for (int i = 2; i < 200; i++) { new MatrixRecent().Save(path, i + ".rvt"); }
                new MatrixRecent { File = "o.xlsx" }.Save(path, "b.rvt");
                Equal("m.xlsx", MatrixRecent.Load(path, "a.rvt").File, "a full file stays when a known model is saved again");
                File.WriteAllText(path, "{ broken");
                True(MatrixRecent.Load(path, "a.rvt").File == null, "damaged: start again");
                Directory.Delete(Path.GetDirectoryName(path), true);
            });
        }
    }
}
