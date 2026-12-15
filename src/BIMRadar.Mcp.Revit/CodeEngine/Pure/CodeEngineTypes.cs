using System;
using System.Collections.Generic;
using System.Reflection;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>One compiler message, already mapped to the user's own source (Line 0 = outside the user's code).</summary>
    public sealed class ScriptDiagnostic
    {
        public bool IsError;
        public string Id;
        public int Line;
        public int Column;
        public string Message;
        /// <summary>The user's source line, trimmed, to show next to the message.</summary>
        public string LineText;

        public Dictionary<string, object> ToDictionary()
        {
            var d = new Dictionary<string, object>();
            d["id"] = Id;
            d["line"] = Line;
            d["column"] = Column;
            d["message"] = Message;
            if (!string.IsNullOrEmpty(LineText)) { d["lineText"] = LineText; }
            return d;
        }

        public override string ToString()
        {
            return (Line > 0 ? "line " + Line + ", column " + Column + ": " : "") + Id + " " + Message;
        }
    }

    public enum CacheSource { Compiled, Memory, Disk }

    /// <summary>A compiled script, ready to run any number of times.</summary>
    public sealed class CompiledScript
    {
        /// <summary>Cache key (SHA-256 of source + Revit year + engine version + API fingerprint).</summary>
        public string Key;
        /// <summary>SHA-256 of the source text alone (what the audit log records).</summary>
        public string SourceHash;
        /// <summary>The user's source (normalized line endings), kept to quote the failing line in run errors.</summary>
        public string UserSource;
        public Assembly Assembly;
        public Type ScriptType;
        public WrappedScript Template;
        public CacheSource Source;
        public long CompileMilliseconds;
        public IList<ScriptDiagnostic> Warnings = new List<ScriptDiagnostic>();
#pragma warning disable CS0649 // assigned by the engine in the add-in; unused when this file is linked into a test project
        internal object LoadContext;   // the collectible AssemblyLoadContext on Revit 2025+, kept so it is not collected while cached
        internal DateTime LastUsedUtc;
#pragma warning restore CS0649
    }

    public sealed class CompileResult
    {
        public bool Success;
        public CompiledScript Script;
        public IList<ScriptDiagnostic> Errors = new List<ScriptDiagnostic>();
        public IList<ScriptDiagnostic> Warnings = new List<ScriptDiagnostic>();
        public long Milliseconds;
        public CacheSource Source;
    }

    public sealed class RunOptions
    {
        public ShapeLimits Limits = new ShapeLimits();
    }

    /// <summary>The outcome of running a compiled script. Run never throws for a failing script; the failure is described here.</summary>
    public sealed class RunResult
    {
        public bool Success;
        public object Value;
        public bool ValueTruncated;
        public string Output = "";
        public bool OutputTruncated;
        public long Milliseconds;

        // when the script threw
        public string ErrorType;
        public string ErrorMessage;
        /// <summary>Line in the user's source where the exception came from; 0 when unknown.</summary>
        public int ErrorLine;
        public string ErrorLineText;
        public string StackSummary;

        /// <summary>One line for messages: "NullReferenceException: ... (line 7)".</summary>
        public string DescribeError()
        {
            return ErrorType + ": " + ErrorMessage + (ErrorLine > 0 ? " (your script, line " + ErrorLine + (string.IsNullOrEmpty(ErrorLineText) ? "" : ": " + ErrorLineText) + ")" : " (line not available)");
        }

        public Dictionary<string, object> ErrorDictionary()
        {
            var d = new Dictionary<string, object>();
            d["type"] = ErrorType;
            d["message"] = ErrorMessage;
            d["line"] = ErrorLine;
            if (!string.IsNullOrEmpty(ErrorLineText)) { d["lineText"] = ErrorLineText; }
            if (!string.IsNullOrEmpty(StackSummary)) { d["stack"] = StackSummary; }
            return d;
        }
    }
}
