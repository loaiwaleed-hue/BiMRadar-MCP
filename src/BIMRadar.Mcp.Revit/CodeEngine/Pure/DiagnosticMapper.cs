using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>Turns what the compiler shim and the run-time report into messages about the user's own source lines. Revit-free.</summary>
    public static class DiagnosticMapper
    {
        /// <summary>
        /// Parses the shim's diagnostic lines ("E|W", id, line, column, message; tab separated; positions in the generated text)
        /// into errors and warnings with positions in the user's source.
        /// </summary>
        public static void Parse(string[] lines, WrappedScript wrapped, string normalizedSource, IList<ScriptDiagnostic> errors, IList<ScriptDiagnostic> warnings)
        {
            if (lines == null) { return; }
            foreach (string line in lines)
            {
                string[] p = line.Split(new[] { '\t' }, 5);
                if (p.Length < 5) { continue; }
                int gl, gc;
                int.TryParse(p[2], out gl);
                int.TryParse(p[3], out gc);
                var d = new ScriptDiagnostic { IsError = p[0] == "E", Id = p[1], Message = p[4] };
                int ul, uc;
                if (gl > 0 && wrapped.TryMap(gl, gc, out ul, out uc))
                {
                    d.Line = ul;
                    d.Column = uc;
                    d.LineText = ScriptTemplate.LineText(normalizedSource, ul, 160);
                }
                if (d.IsError) { errors.Add(d); } else { warnings.Add(d); }
            }
        }

        /// <summary>
        /// Fills the error part of a run result from an exception thrown by a script: type, message, the line in the user's source
        /// (from the first stack frame that belongs to the script assembly) and a short stack. Needs the pdb the compiler emitted.
        /// </summary>
        public static void DescribeException(Exception ex, Assembly scriptAssembly, WrappedScript wrapped, string normalizedSource, RunResult result)
        {
            // wrappers that only carry the real exception
            Exception shown = ex;
            while ((shown is TargetInvocationException || shown is AggregateException) && shown.InnerException != null) { shown = shown.InnerException; }

            result.Success = false;
            result.ErrorType = shown.GetType().Name;
            string msg = shown.Message ?? "";
            result.ErrorMessage = msg.Length > 1000 ? msg.Substring(0, 1000) + "..." : msg;

            int line = 0;
            var stack = new StringBuilder();
            try
            {
                var trace = new StackTrace(shown, true);
                int shownFrames = 0;
                for (int i = 0; i < trace.FrameCount && shownFrames < 8; i++)
                {
                    StackFrame f = trace.GetFrame(i);
                    MethodBase m = f.GetMethod();
                    if (m == null || m.DeclaringType == null) { continue; }
                    bool mine = m.DeclaringType.Assembly == scriptAssembly;
                    int userLine = mine ? wrapped.MapLine(f.GetFileLineNumber()) : 0;
                    if (mine && line == 0 && userLine > 0) { line = userLine; }
                    if (stack.Length > 0) { stack.Append(" <- "); }
                    stack.Append(mine ? "your script" : m.DeclaringType.Name + "." + m.Name);
                    if (userLine > 0) { stack.Append(" (line ").Append(userLine).Append(')'); }
                    shownFrames++;
                }
            }
            catch (Exception) { /* a stack trace is a bonus; the message is what matters */ }

            result.ErrorLine = line;
            result.StackSummary = stack.ToString();
            if (line > 0) { result.ErrorLineText = ScriptTemplate.LineText(normalizedSource, line, 160); }
        }
    }
}
