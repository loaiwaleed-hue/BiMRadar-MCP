using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Revit.CodeEngine;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static void RegisterCodeEngine()
        {
            // ---------------------------------------------------------------- template and line mapping

            Add("code template: user line 1 sits right after the wrapper header and maps back", () =>
            {
                WrappedScript w = ScriptTemplate.Wrap("var a = 1;\nvar b = 2;\nreturn a + b;");
                string[] lines = w.Text.Split('\n');
                Equal("var a = 1;", lines[w.LineOffset], "generated line LineOffset+1 is user line 1");
                Equal("var b = 2;", lines[w.LineOffset + 1], "user line 2");
                Equal(3, w.UserLineCount, "three user lines");
                Equal(1, w.MapLine(w.LineOffset + 1), "generated -> user 1");
                Equal(3, w.MapLine(w.LineOffset + 3), "generated -> user 3");
            });

            Add("code template: positions outside the user's code are not mapped", () =>
            {
                WrappedScript w = ScriptTemplate.Wrap("return 1;");
                Equal(0, w.MapLine(1), "wrapper comment line");
                Equal(0, w.MapLine(w.LineOffset), "the method's opening brace");
                Equal(0, w.MapLine(w.LineOffset + 2), "the generated 'return null;' footer");
                Equal(0, w.MapLine(9999), "far past the end");
            });

            Add("code template: columns are kept (the user's text is not indented)", () =>
            {
                WrappedScript w = ScriptTemplate.Wrap("var a = 1;\n    var b = oops;");
                int line, col;
                True(w.TryMap(w.LineOffset + 2, 15, out line, out col), "mapped");
                Equal(2, line, "line");
                Equal(15, col, "column unchanged");
                string generated = w.Text.Split('\n')[w.LineOffset + 1];
                Equal("    var b = oops;", generated, "text is verbatim");
            });

            Add("code template: CRLF and CR give the same lines as LF", () =>
            {
                WrappedScript a = ScriptTemplate.Wrap("a();\r\nb();\rc();");
                WrappedScript b = ScriptTemplate.Wrap("a();\nb();\nc();");
                Equal(b.Text, a.Text, "same generated text");
                Equal(3, a.UserLineCount, "three lines");
            });

            Add("code template: leading usings move to the header, lines keep their numbers", () =>
            {
                WrappedScript w = ScriptTemplate.Wrap("using System.IO;\n// note\nusing static System.Math;\nvar x = 1;\nreturn x;");
                Equal(2, w.Hoisted.Count, "two usings moved");
                string[] lines = w.Text.Split('\n');
                Equal("using System.IO; using static System.Math;", lines[w.HoistLine - 1], "hoist line");
                Equal("", lines[w.LineOffset], "user line 1 is now empty");
                Equal("// note", lines[w.LineOffset + 1], "comment line stays");
                Equal("var x = 1;", lines[w.LineOffset + 3], "user line 4 keeps its number");
                Equal(4, w.MapLine(w.LineOffset + 4), "maps back to user line 4");
            });

            Add("code template: an error inside a moved using maps to the user's line and column", () =>
            {
                WrappedScript w = ScriptTemplate.Wrap("var a = 0;\nusing X.Y;\n");
                // not leading (code comes first), so nothing is moved
                Equal(0, w.Hoisted.Count, "using after code is left alone");

                WrappedScript h = ScriptTemplate.Wrap("using A.B;\n  using C.D;\nreturn 1;");
                Equal(2, h.Hoisted.Count, "both moved");
                int line, col;
                // 'C' of "C.D" in the generated hoist line: "using A.B; using C.D;" -> "using " of the second starts at column 12, "C" at 18
                True(h.TryMap(h.HoistLine, 18, out line, out col), "mapped");
                Equal(2, line, "second using is user line 2");
                Equal(9, col, "column inside the user's indented line");
                True(h.TryMap(h.HoistLine, 7, out line, out col), "first using");
                Equal(1, line, "first using is user line 1");
            });

            Add("code template: using statements and 'using var' are not directives", () =>
            {
                Equal(0, ScriptTemplate.Wrap("using (var t = new Transaction(doc)) { }").Hoisted.Count, "using statement");
                Equal(0, ScriptTemplate.Wrap("using var t = new Transaction(doc, \"x\");").Hoisted.Count, "using declaration");
                Equal(1, ScriptTemplate.Wrap("using Wall2 = Autodesk.Revit.DB.Wall;\nreturn 1;").Hoisted.Count, "alias directive");
            });

            Add("code template: custom header (usings and base type) is honored and the offset follows", () =>
            {
                WrappedScript w = ScriptTemplate.Wrap("return 1;", new[] { "System" }, "MyBase");
                True(w.Text.Contains("public sealed class UserScript : MyBase"), "base type");
                Equal("return 1;", w.Text.Split('\n')[w.LineOffset], "user line 1 position");
                True(w.LineOffset < ScriptTemplate.Wrap("return 1;").LineOffset, "fewer usings -> smaller offset");
            });

            Add("code template: LineText returns a trimmed snippet", () =>
            {
                Equal("var b = 2;", ScriptTemplate.LineText("a;\n   var b = 2;  \nc;", 2, 100), "trimmed");
                Equal("", ScriptTemplate.LineText("a;", 5, 100), "out of range");
                Equal("abcde...", ScriptTemplate.LineText("abcdefghij", 1, 5), "cut");
            });

            Add("code diagnostics: compiler positions are mapped to the user's lines; wrapper messages get line 0", () =>
            {
                string src = "var a = 1;\nvar b = oops;\nreturn b;";
                WrappedScript w = ScriptTemplate.Wrap(src);
                string[] raw =
                {
                    "E\tCS0103\t" + (w.LineOffset + 2) + "\t9\tThe name 'oops' does not exist",
                    "W\tCS0219\t" + (w.LineOffset + 1) + "\t5\tThe variable 'a' is assigned but never used",
                    "E\tCS5001\t0\t0\tProgram does not contain a Main"
                };
                var errors = new List<ScriptDiagnostic>();
                var warnings = new List<ScriptDiagnostic>();
                DiagnosticMapper.Parse(raw, w, ScriptTemplate.Normalize(src), errors, warnings);
                Equal(2, errors.Count, "two errors");
                Equal(2, errors[0].Line, "error line");
                Equal(9, errors[0].Column, "error column");
                Equal("var b = oops;", errors[0].LineText, "line text");
                Equal(0, errors[1].Line, "no position");
                Equal(1, warnings.Count, "one warning");
                Equal(1, warnings[0].Line, "warning line");
            });

            Add("code gate text: run_code is described as needing allowRunCode for every call", () =>
            {
                string t = ToolDescriptions.Decorate("Runs code.", PermissionLevel.RunCode, false);
                True(t.Contains("even dry_run") && t.Contains(Switches.RunCode) && t.Contains(Switches.Writes), "text: " + t);
                True(!t.Contains("preview allowed"), "does not claim previews are allowed");
            });

            // ---------------------------------------------------------------- cache key

            Add("code cache: source hash is SHA-256 of the normalized text", () =>
            {
                Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", CodeCacheKey.SourceHash("abc"), "known SHA-256 vector");
                Equal(CodeCacheKey.SourceHash("a\nb"), CodeCacheKey.SourceHash("a\r\nb"), "line endings do not change the hash");
            });

            Add("code cache: the key changes with source, Revit year, engine version and API fingerprint", () =>
            {
                string k = CodeCacheKey.Compute("return 1;", "2026", "1", "26.0.1");
                Equal(64, k.Length, "64 hex characters");
                Equal(k, CodeCacheKey.Compute("return 1;", "2026", "1", "26.0.1"), "same inputs, same key");
                Equal(k, CodeCacheKey.Compute("return 1;\r\n".TrimEnd(), "2026", "1", "26.0.1"), "same text");
                True(k != CodeCacheKey.Compute("return 2;", "2026", "1", "26.0.1"), "source");
                True(k != CodeCacheKey.Compute("return 1;", "2025", "1", "26.0.1"), "year");
                True(k != CodeCacheKey.Compute("return 1;", "2026", "2", "26.0.1"), "engine version");
                True(k != CodeCacheKey.Compute("return 1;", "2026", "1", "26.0.2"), "API fingerprint");
                True(k.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')), "lower-case hex");
            });

            Add("code cache: assembly names are unique per key and valid identifiers", () =>
            {
                string a = CodeCacheKey.AssemblyName(CodeCacheKey.Compute("a", "2026", "1", "x"));
                string b = CodeCacheKey.AssemblyName(CodeCacheKey.Compute("b", "2026", "1", "x"));
                True(a.StartsWith("BIMRadarScript_") && a != b, "prefix and uniqueness");
            });

            // ---------------------------------------------------------------- dangerous API scan

            Add("danger scan: obvious calls are found with their line", () =>
            {
                string src = "var a = 1;\nSystem.Diagnostics.Process.Start(\"calc\");\nvar c = new HttpClient();\nFile.Delete(path);\nvar k = Registry.CurrentUser;\nEnvironment.Exit(0);";
                IList<DangerFinding> f = DangerScan.Scan(src);
                var rules = f.Select(x => x.Rule + "@" + x.Line).ToList();
                True(rules.Contains("process@2"), "Process.Start on line 2");
                True(rules.Contains("network@3"), "HttpClient on line 3");
                True(rules.Contains("file-delete@4"), "File.Delete on line 4");
                True(rules.Contains("registry@5"), "Registry on line 5");
                True(rules.Contains("exit@6"), "Environment.Exit on line 6");
            });

            Add("danger scan: File.Delete in the temp folder, comments and strings are not reported", () =>
            {
                Equal(0, DangerScan.Scan("File.Delete(Path.Combine(Path.GetTempPath(), \"x.tmp\"));").Count, "temp folder delete");
                Equal(0, DangerScan.Scan("// Process.Start(\"x\");\nvar s = \"HttpClient and File.Delete(\";\n/* Registry.X\nSocket */ var ok = 1;").Count, "comments and strings");
                Equal(0, DangerScan.Scan("var walls = new FilteredElementCollector(doc).OfClass(typeof(Wall)).ToList();\nOutput.WriteLine(walls.Count);").Count, "plain Revit code");
            });

            Add("danger scan: verbatim and interpolated strings do not hide following code", () =>
            {
                IList<DangerFinding> f = DangerScan.Scan("var p = @\"C:\\a\\\"\"b\";\nProcess.Start(p);");
                True(f.Any(x => x.Rule == "process" && x.Line == 2), "code after a verbatim string is scanned");
            });

            Add("danger scan: other risky calls", () =>
            {
                True(DangerScan.Scan("[DllImport(\"user32.dll\")] static extern int F();").Any(x => x.Rule == "native"), "DllImport");
                True(DangerScan.Scan("var a = Assembly.LoadFrom(p);").Any(x => x.Rule == "load-assembly"), "Assembly.LoadFrom");
                True(DangerScan.Scan("using System.Net;").Any(x => x.Rule == "network"), "System.Net");
                True(DangerScan.Scan("var p = new ProcessStartInfo(\"cmd\");").Any(x => x.Rule == "process"), "ProcessStartInfo");
            });

            // ---------------------------------------------------------------- result shaping and output

            Add("result shaper: plain values, enums and unknown objects", () =>
            {
                var d = new Dictionary<string, object> { { "n", 3 }, { "s", "x" }, { "day", DayOfWeek.Friday }, { "list", new List<int> { 1, 2 } }, { "obj", new System.Text.StringBuilder("sb") } };
                ShapedValue s = ResultShaper.Shape(d, null, null);
                Equal("{\"n\":3,\"s\":\"x\",\"day\":\"Friday\",\"list\":[1,2],\"obj\":\"sb\"}", Json.Serialize(s.Value), "json");
                True(!s.Truncated, "not truncated");
            });

            Add("result shaper: anonymous objects become JSON objects, nested with lists and dictionaries", () =>
            {
                var value = new
                {
                    path = "C:\\a.nwc", n = 2, none = (string)null, empty = new { },
                    items = new[] { new { id = 1, day = DayOfWeek.Friday } },
                    map = new Dictionary<string, object> { { "k", new { v = true } } }
                };
                ShapedValue s = ResultShaper.Shape(value, null, null);
                Equal("{\"path\":\"C:\\\\a.nwc\",\"n\":2,\"none\":null,\"empty\":{},\"items\":[{\"id\":1,\"day\":\"Friday\"}],\"map\":{\"k\":{\"v\":true}}}",
                    Json.Serialize(s.Value), "json");
                True(!s.Truncated, "not truncated");
                ShapedValue conv = ResultShaper.Shape(new { id = new TestId { N = 7 } }, new TestConverter(), null);
                Equal("{\"id\":7}", Json.Serialize(conv.Value), "the host converter applies inside");
            });

            Add("result shaper: anonymous objects obey the depth, item and total size limits; other objects stay text", () =>
            {
                ShapedValue deep = ResultShaper.Shape(new { a = new { b = new { c = 1 } } }, null, new ShapeLimits { MaxDepth = 1 });
                True(deep.Truncated && Json.Serialize(deep.Value).Contains("nested too deep"), "depth");
                ShapedValue wide = ResultShaper.Shape(new { a = 1, b = 2, c = 3 }, null, new ShapeLimits { MaxItems = 2 });
                True(wide.Truncated && ((Dictionary<string, object>)wide.Value).ContainsKey("..."), "items");
                var row = new List<object> { 1, 2, 3, 4 };
                ShapedValue many = ResultShaper.Shape(new[] { row, row, row }, null, new ShapeLimits { MaxNodes = 8 });
                True(many.Truncated && Json.Serialize(many.Value).Contains("result too large"), "total");
                Equal("System.Version", ResultShaper.Shape(new System.Text.StringBuilder("System.Version"), null, null).Value, "a plain object is not reflected over");
            });

            Add("danger scan: a no-transaction run refuses own transactions and flags save, sync and reload", () =>
            {
                Equal(2, DangerScan.OwnTransactionLine("var a = 1;\nusing (var t = new Transaction(doc, \"x\")) { }"), "own transaction");
                Equal(1, DangerScan.OwnTransactionLine("var g = new Autodesk.Revit.DB.TransactionGroup(doc);"), "group");
                Equal(2, DangerScan.OwnTransactionLine("var f = doc.EditFamily(fam);\nf.LoadFamily(doc);"), "LoadFamily opens one by itself");
                Equal(1, DangerScan.Scan("using (var t = new Transaction(other, \"x\")) { }").Count, "own transaction needs a yes in every mode");
                Equal(1, DangerScan.Scan("var g = new Autodesk.Revit.DB.TransactionGroup(other);").Count, "own group too");
                Equal(0, DangerScan.Scan("var s = new SubTransaction(doc); var n = t.TransactionName;").Count, "a sub-transaction stays inside ours");
                Equal(0, DangerScan.OwnTransactionLine("// Transaction\nreturn \"TransactionGroup\";"), "comments and text do not count");
                Equal(3, DangerScan.ScanNoTransaction("doc.Save();\ndoc.SynchronizeWithCentral(a, b);\nlinkType.Unload(null);").Count, "flagged");
                Equal(0, DangerScan.ScanNoTransaction("doc.Export(folder, name, options);\nwriter.Close();").Count, "an export is not flagged");
                Equal(1, DangerScan.ScanNoTransaction("doc.Close(false);").Count, "closing the document is");
                Equal(1, DangerScan.ScanNoTransaction("uidoc.SaveAndClose();").Count, "save and close is");
            });

            Add("result shaper: long lists and strings are cut and flagged", () =>
            {
                var limits = new ShapeLimits { MaxItems = 3, MaxStringChars = 5 };
                ShapedValue s = ResultShaper.Shape(new object[] { 1, 2, 3, 4, 5 }, null, limits);
                True(s.Truncated, "flagged");
                Equal(4, ((List<object>)s.Value).Count, "3 items plus the note");
                ShapedValue t = ResultShaper.Shape("abcdefghij", null, limits);
                True(((string)t.Value).StartsWith("abcde... (5 more characters)"), "string cut");
            });

            Add("result shaper: a result over the JSON limit becomes a short preview", () =>
            {
                var big = new List<object>();
                for (int i = 0; i < 400; i++) { big.Add(new string('x', 200)); }
                ShapedValue s = ResultShaper.Shape(big, null, new ShapeLimits { MaxJsonChars = 20000, MaxItems = 1000, MaxStringChars = 1000 });
                True(s.Truncated, "flagged");
                var d = (Dictionary<string, object>)s.Value;
                True((bool)d["truncated"] && ((string)d["preview"]).Length <= 2000, "preview only");
            });

            Add("result shaper: the host converter handles its own types; self-references stop at the depth limit", () =>
            {
                var conv = new TestConverter();
                ShapedValue s = ResultShaper.Shape(new object[] { new TestId { N = 7 }, "a" }, conv, null);
                Equal("[7,\"a\"]", Json.Serialize(s.Value), "converted");
                var loop = new List<object>();
                loop.Add(loop);
                ShapedValue l = ResultShaper.Shape(loop, null, null);
                True(l.Truncated, "cycle is cut by the depth limit");
            });

            Add("script output: text is bounded and formats like string.Format", () =>
            {
                var o = new ScriptOutput();
                o.WriteLine("n = {0}", 5);
                o.Write("a"); o.WriteLine(1.5); o.WriteLine();
                Equal("n = 5\na1.5\n\n", o.Text, "text");
                o.WriteLine(new string('z', ScriptOutput.MaxChars));
                True(o.Truncated && o.Length == ScriptOutput.MaxChars, "bounded at MaxChars");
                var j = new ScriptOutput();
                j.Json(new Dictionary<string, object> { { "k", new[] { 1, 2 } } });
                Equal("{\"k\":[1,2]}\n", j.Text, "Json helper");
            });
        }

        private sealed class TestId { public long N; }

        private sealed class TestConverter : IValueConverter
        {
            public bool TryConvert(object value, out object converted)
            {
                var id = value as TestId;
                converted = id != null ? (object)id.N : null;
                return id != null;
            }
        }
    }
}
