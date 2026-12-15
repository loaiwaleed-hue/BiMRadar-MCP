using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// A leading "using" line of the user's source. C# wants using directives before any member, but the user's text
    /// is placed inside a method body, so these lines are moved to the wrapper's header line. Their position is kept
    /// so an error in one of them still points at the user's own line and column.
    /// </summary>
    public sealed class HoistedUsing
    {
        public int UserLine;       // 1-based line in the user's source
        public int UserColumn;     // 1-based column where the directive starts in that line
        public int StartColumn;    // 1-based column in the generated hoist line
        public int Length;
        public string Text;
    }

    /// <summary>The user's source wrapped into a compilable class, plus what is needed to map positions back.</summary>
    public sealed class WrappedScript
    {
        /// <summary>Generated source text handed to the compiler.</summary>
        public string Text;
        /// <summary>Number of generated lines before the user's first line (user line 1 = generated line LineOffset + 1).</summary>
        public int LineOffset;
        /// <summary>Generated line that holds the moved using directives.</summary>
        public int HoistLine;
        public int UserLineCount;
        public IList<HoistedUsing> Hoisted;

        /// <summary>
        /// Maps a position in the generated text to the user's source. Returns false for positions outside the user's code
        /// (the wrapper itself, the closing lines); the caller then reports the message without a line.
        /// </summary>
        public bool TryMap(int generatedLine, int generatedColumn, out int userLine, out int userColumn)
        {
            userLine = 0;
            userColumn = 0;
            if (generatedLine == HoistLine)
            {
                foreach (HoistedUsing h in Hoisted)
                {
                    if (generatedColumn >= h.StartColumn && generatedColumn < h.StartColumn + h.Length + 1)
                    {
                        userLine = h.UserLine;
                        userColumn = h.UserColumn + (generatedColumn - h.StartColumn);
                        return true;
                    }
                }
                return false;
            }
            int u = generatedLine - LineOffset;
            if (u < 1 || u > UserLineCount) { return false; }
            userLine = u;
            userColumn = generatedColumn;
            return true;
        }

        /// <summary>Line-only mapping (runtime stack frames carry no usable column). 0 when outside the user's code.</summary>
        public int MapLine(int generatedLine)
        {
            int l, c;
            return TryMap(generatedLine, 1, out l, out c) ? l : 0;
        }
    }

    /// <summary>What a script's source text must look like and how it is wrapped. Pure text work: no Revit types.</summary>
    public static class ScriptTemplate
    {
        public const string Namespace = "BIMRadarScript";
        public const string TypeName = "UserScript";
        public const string FullTypeName = Namespace + "." + TypeName;
        public const string RevitBaseType = "global::BIMRadar.Mcp.Revit.CodeEngine.ScriptBase";

        /// <summary>Bump when the wrapper text changes, so cached assemblies of the old shape are not reused.</summary>
        public const string TemplateVersion = "1";

        public static readonly string[] DefaultUsings =
        {
            "System", "System.Collections.Generic", "System.Linq", "System.Text",
            "Autodesk.Revit.DB", "Autodesk.Revit.UI"
        };

        // using [static] [Alias =] Name.Space ;   (a "using (" statement or "using var" never matches)
        private static readonly Regex UsingLine = new Regex(
            @"^(?<indent>\s*)(?<text>using\s+(?:static\s+)?(?:[A-Za-z_]\w*\s*=\s*)?[A-Za-z_][\w.]*(?:<[^<>;()]*>)?\s*;)\s*(?://.*)?$",
            RegexOptions.CultureInvariant);

        /// <summary>CRLF and CR become LF so the same code always has the same hash and the same line numbers.</summary>
        public static string Normalize(string source)
        {
            if (source == null) { return ""; }
            return source.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        public static WrappedScript Wrap(string source)
        {
            return Wrap(source, DefaultUsings, RevitBaseType);
        }

        /// <param name="usings">Namespaces imported for every script (one per generated line).</param>
        /// <param name="baseType">Fully qualified base class; must define "public abstract object Execute()".</param>
        public static WrappedScript Wrap(string source, string[] usings, string baseType)
        {
            string text = Normalize(source);
            string[] lines = text.Split('\n');

            // 1. leading using directives move to the header; their lines stay (empty) so every other line keeps its number
            var hoisted = new List<HoistedUsing>();
            var hoistText = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal)) { continue; }
                Match m = UsingLine.Match(lines[i]);
                if (!m.Success) { break; }
                string directive = m.Groups["text"].Value;
                if (hoistText.Length > 0) { hoistText.Append(' '); }
                hoisted.Add(new HoistedUsing
                {
                    UserLine = i + 1,
                    UserColumn = m.Groups["text"].Index + 1,
                    StartColumn = hoistText.Length + 1,
                    Length = directive.Length,
                    Text = directive
                });
                hoistText.Append(directive);
                lines[i] = "";
            }

            // 2. header: one comment line, one line per using, one hoist line, then the class
            var sb = new StringBuilder();
            int lineNo = 0;
            sb.Append("// BIMRadar script wrapper (generated). Error lines are mapped back to the user's source.\n"); lineNo++;
            foreach (string u in usings) { sb.Append("using ").Append(u).Append(";\n"); lineNo++; }
            int hoistLine = lineNo + 1;
            sb.Append(hoistText.ToString()).Append('\n'); lineNo++;
            sb.Append("namespace ").Append(Namespace).Append('\n'); lineNo++;
            sb.Append("{\n"); lineNo++;
            sb.Append("    public sealed class ").Append(TypeName).Append(" : ").Append(baseType).Append('\n'); lineNo++;
            sb.Append("    {\n"); lineNo++;
            sb.Append("        public override object Execute()\n"); lineNo++;
            sb.Append("        {\n"); lineNo++;

            // 3. the user's lines, unindented so columns match the user's text
            sb.Append(string.Join("\n", lines));
            sb.Append('\n');

            // 4. footer
            sb.Append("            return null;\n");
            sb.Append("        }\n");
            sb.Append("    }\n");
            sb.Append("}\n");

            return new WrappedScript
            {
                Text = sb.ToString(),
                LineOffset = lineNo,
                HoistLine = hoistLine,
                UserLineCount = lines.Length,
                Hoisted = hoisted
            };
        }

        /// <summary>The user's line (1-based) trimmed to a short snippet for error messages; empty when out of range.</summary>
        public static string LineText(string source, int userLine, int maxChars)
        {
            string[] lines = Normalize(source).Split('\n');
            if (userLine < 1 || userLine > lines.Length) { return ""; }
            string t = lines[userLine - 1].Trim();
            return t.Length <= maxChars ? t : t.Substring(0, maxChars) + "...";
        }
    }
}
