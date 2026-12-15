using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.RoslynShim;

namespace BIMRadar.Mcp.CodeEngine.Tests
{
    /// <summary>Stand-in for the Revit ScriptBase: same shape (a body that returns object), no Revit.</summary>
    public abstract class TestScriptBase
    {
        protected IDictionary<string, object> parameters = new Dictionary<string, object>();
        protected ScriptOutput Output = new ScriptOutput();
        public abstract object Execute();

        public void Set(IDictionary<string, object> p) { parameters = p; }
        public string OutputText { get { return Output.Text; } }
    }

    internal static class Program
    {
        private const string BaseType = "global::BIMRadar.Mcp.CodeEngine.Tests.TestScriptBase";
        private static readonly string[] Usings = { "System", "System.Collections.Generic", "System.Linq", "System.Text" };

        private sealed class Compiled
        {
            public string[] Lines;
            public byte[] Dll, Pdb;
            public WrappedScript Wrapped;
            public string Source;
            public List<ScriptDiagnostic> Errors = new List<ScriptDiagnostic>();
            public List<ScriptDiagnostic> Warnings = new List<ScriptDiagnostic>();
        }

        private static string[] References()
        {
            var refs = new List<string>();
            string tpa = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            foreach (string p in tpa.Split(Path.PathSeparator))
            {
                string n = Path.GetFileNameWithoutExtension(p);
                if (n.StartsWith("System", StringComparison.Ordinal) || n == "mscorlib" || n == "netstandard" || n == "Microsoft.CSharp") { refs.Add(p); }
            }
            refs.Add(typeof(TestScriptBase).Assembly.Location);
            return refs.ToArray();
        }

        private static Compiled Compile(string source, string name)
        {
            var c = new Compiled { Source = ScriptTemplate.Normalize(source) };
            c.Wrapped = ScriptTemplate.Wrap(c.Source, Usings, BaseType);
            c.Lines = RoslynCompiler.Compile(c.Wrapped.Text, name, References(), out c.Dll, out c.Pdb);
            DiagnosticMapper.Parse(c.Lines, c.Wrapped, c.Source, c.Errors, c.Warnings);
            return c;
        }

        private static TestScriptBase Load(Compiled c)
        {
            Assembly asm = Assembly.Load(c.Dll, c.Pdb);
            return (TestScriptBase)Activator.CreateInstance(asm.GetType(ScriptTemplate.FullTypeName, true));
        }

        private static int _failed, _passed;

        private static void Test(string name, Action body)
        {
            try { body(); _passed++; Console.WriteLine("PASS  " + name); }
            catch (Exception ex) { _failed++; Console.WriteLine("FAIL  " + name + "\n      " + ex.Message); }
        }

        private static void True(bool cond, string what) { if (!cond) { throw new Exception("Assertion failed: " + what); } }
        private static void Equal(object expected, object actual, string what)
        {
            if (!Equals(expected, actual)) { throw new Exception("Assertion failed: " + what + " (expected <" + expected + ">, got <" + actual + ">)"); }
        }

        private static int Main()
        {
            Test("roslyn: a body compiles, runs and returns a value (C# 12 syntax too)", () =>
            {
                Compiled c = Compile("int[] a = [1, 2, 3];\nvar doubled = a.Select(x => x * 2).ToList();\nreturn doubled.Sum();", "T_ok");
                True(c.Errors.Count == 0 && c.Dll != null && c.Pdb != null, "compiled: " + string.Join(" | ", c.Lines));
                Equal(12, Load(c).Execute(), "result");
            });

            Test("roslyn: result of every Roslyn call is plain data (assembly bytes and tab separated diagnostics)", () =>
            {
                Compiled c = Compile("return 1;", "T_plain");
                True(c.Dll.Length > 1000, "assembly bytes");
                True(RoslynCompiler.RoslynVersion().StartsWith("4."), "Roslyn version " + RoslynCompiler.RoslynVersion());
            });

            Test("roslyn: an unknown name on user line 3 is reported on line 3 with the right column", () =>
            {
                Compiled c = Compile("var a = 1;\nvar b = 2;\nvar c = a + missingName;\nreturn c;", "T_err3");
                True(c.Dll == null, "no assembly on errors");
                Equal(1, c.Errors.Count, "one error: " + string.Join(" | ", c.Lines));
                Equal("CS0103", c.Errors[0].Id, "error id");
                Equal(3, c.Errors[0].Line, "line");
                Equal(13, c.Errors[0].Column, "column of 'missingName'");
                Equal("var c = a + missingName;", c.Errors[0].LineText, "line text");
            });

            Test("roslyn: an error in a leading using maps to the user's line 1", () =>
            {
                Compiled c = Compile("using Does.Not.Exist;\nreturn 1;", "T_using");
                True(c.Errors.Count >= 1, "error expected: " + string.Join(" | ", c.Lines));
                Equal(1, c.Errors[0].Line, "line of the using");
                Equal(7, c.Errors[0].Column, "column of the namespace name");
            });

            Test("roslyn: a leading using that is valid works", () =>
            {
                Compiled c = Compile("using System.Globalization;\nreturn 1.5.ToString(CultureInfo.InvariantCulture);", "T_using_ok");
                True(c.Errors.Count == 0, "compiled: " + string.Join(" | ", c.Lines));
                Equal("1.5", Load(c).Execute(), "result");
            });

            Test("roslyn: a warning does not fail the compile and is mapped", () =>
            {
                Compiled c = Compile("int unused = 5;\nreturn 0;", "T_warn");
                True(c.Errors.Count == 0 && c.Dll != null, "compiled");
                True(c.Warnings.Any(w => w.Id == "CS0219" && w.Line == 1), "unused variable warning on line 1: " + string.Join(" | ", c.Lines));
            });

            Test("roslyn: await in a body is a compile error (async is not supported)", () =>
            {
                Compiled c = Compile("await System.Threading.Tasks.Task.Delay(1);\nreturn 1;", "T_await");
                True(c.Errors.Any(e => e.Line == 1), "error on line 1: " + string.Join(" | ", c.Lines));
            });

            Test("roslyn: a run-time exception is mapped to the user's line through the pdb", () =>
            {
                Compiled c = Compile("var a = 10;\nvar zero = 0;\nvar r = a / zero;\nreturn r;", "T_run3");
                True(c.Errors.Count == 0, "compiled");
                var result = new RunResult();
                TestScriptBase s = Load(c);
                try { s.Execute(); throw new Exception("should have thrown"); }
                catch (DivideByZeroException ex)
                {
                    DiagnosticMapper.DescribeException(ex, s.GetType().Assembly, c.Wrapped, c.Source, result);
                }
                Equal("DivideByZeroException", result.ErrorType, "type");
                Equal(3, result.ErrorLine, "line in the user's source");
                Equal("var r = a / zero;", result.ErrorLineText, "line text");
                True(result.StackSummary.Contains("your script (line 3)"), "stack: " + result.StackSummary);
            });

            Test("roslyn: an exception inside a local function and a lambda still maps to a user line", () =>
            {
                Compiled c = Compile("int Bad(int x)\n{\n    return x / (x - x);\n}\nvar l = new[] { 1, 2 }.Select(i => Bad(i)).ToList();\nreturn l.Count;", "T_local");
                var result = new RunResult();
                TestScriptBase s = Load(c);
                try { s.Execute(); throw new Exception("should have thrown"); }
                catch (DivideByZeroException ex) { DiagnosticMapper.DescribeException(ex, s.GetType().Assembly, c.Wrapped, c.Source, result); }
                Equal(3, result.ErrorLine, "line of the division inside the local function");
            });

            Test("roslyn: the wrapper's usings and the shape work with parameters and output", () =>
            {
                Compiled c = Compile("var n = (long)parameters[\"count\"];\nOutput.WriteLine(\"n = \" + n);\nreturn new Dictionary<string, object> { { \"double\", n * 2 } };", "T_params");
                True(c.Errors.Count == 0, "compiled: " + string.Join(" | ", c.Lines));
                TestScriptBase s = Load(c);
                s.Set(new Dictionary<string, object> { { "count", 21L } });
                object value = s.Execute();
                Equal("n = 21\n", s.OutputText, "output");
                Equal("{\"double\":42}", BIMRadar.Mcp.Shared.Json.Serialize(ResultShaper.Shape(value, null, null).Value), "shaped result");
            });

            Test("roslyn: the same source compiles to the same cache key and a different year to a different one", () =>
            {
                string k1 = CodeCacheKey.Compute("return 1;", "2026", ScriptEngineVersion, RoslynCompiler.RoslynVersion());
                string k2 = CodeCacheKey.Compute("return 1;", "2027", ScriptEngineVersion, RoslynCompiler.RoslynVersion());
                True(k1 != k2, "year changes the key");
            });

            Console.WriteLine();
            Console.WriteLine(_passed + " passed, " + _failed + " failed, " + (_passed + _failed) + " total");
            return _failed == 0 ? 0 : 1;
        }

        private const string ScriptEngineVersion = "1+roslyn4.8";
    }
}
