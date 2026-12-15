using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace BIMRadar.Mcp.RoslynShim
{
    /// <summary>
    /// Thin wrapper around Roslyn. The public surface uses only string, string[] and byte[], so the Revit add-in can call it by
    /// reflection from a separately loaded copy of Roslyn without sharing any Roslyn type.
    /// </summary>
    public static class RoslynCompiler
    {
        private const int MaxDiagnostics = 60;

        private static readonly ConcurrentDictionary<string, MetadataReference> References =
            new ConcurrentDictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The Roslyn assembly version, for the audit log.</summary>
        public static string RoslynVersion()
        {
            return typeof(Compilation).Assembly.GetName().Version.ToString();
        }

        /// <summary>
        /// Compiles one source text into a DLL. Each returned line is a diagnostic: severity (E or W), id, line, column and
        /// message, separated by tab characters; lines and columns are 1-based positions in the given text.
        /// <paramref name="assembly"/> and <paramref name="pdb"/> (portable) are null when there were errors.
        /// </summary>
        public static string[] Compile(string source, string assemblyName, string[] referencePaths, out byte[] assembly, out byte[] pdb)
        {
            assembly = null;
            pdb = null;

            var parse = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.None, SourceCodeKind.Regular);
            // UTF-8 text is required so the debug information (pdb) can record the source hash.
            SyntaxTree tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8), parse, "script.cs");

            var refs = new List<MetadataReference>();
            foreach (string path in referencePaths)
            {
                MetadataReference r;
                if (!References.TryGetValue(path, out r))
                {
                    r = MetadataReference.CreateFromFile(path);
                    References[path] = r;
                }
                refs.Add(r);
            }

            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithOptimizationLevel(OptimizationLevel.Debug)   // keeps line information exact for run-time errors
                .WithPlatform(Platform.AnyCpu)
                .WithAllowUnsafe(false)
                .WithNullableContextOptions(NullableContextOptions.Disable);

            CSharpCompilation compilation = CSharpCompilation.Create(assemblyName, new[] { tree }, refs, options);

            using (var peStream = new MemoryStream())
            using (var pdbStream = new MemoryStream())
            {
                EmitResult emit = compilation.Emit(peStream, pdbStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

                var lines = new List<string>();
                foreach (Diagnostic d in emit.Diagnostics)
                {
                    if (d.Severity != DiagnosticSeverity.Error && d.Severity != DiagnosticSeverity.Warning) { continue; }
                    if (lines.Count >= MaxDiagnostics) { break; }
                    int line = 0, column = 0;   // 0 = the message has no position in the source
                    if (d.Location.IsInSource)
                    {
                        LinePosition pos = d.Location.GetLineSpan().StartLinePosition;
                        line = pos.Line + 1;
                        column = pos.Character + 1;
                    }
                    string message = d.GetMessage(CultureInfo.InvariantCulture).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
                    lines.Add((d.Severity == DiagnosticSeverity.Error ? "E" : "W") + "\t" + d.Id + "\t" + line + "\t" + column + "\t" + message);
                }

                if (emit.Success)
                {
                    assembly = peStream.ToArray();
                    pdb = pdbStream.ToArray();
                }
                return lines.ToArray();
            }
        }
    }
}
