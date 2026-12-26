using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    public sealed class DangerFinding
    {
        public string Rule;     // process | file-delete | network | registry | native | load-assembly | exit
        public int Line;        // 1-based line in the user's source
        public string Message;

        public override string ToString() { return "line " + Line + ": " + Message; }
    }

    /// <summary>
    /// Best-effort text scan for calls that reach outside Revit. This is NOT a sandbox: code can hide a call
    /// (reflection, string tricks, a helper that is not matched), and a run_code script has the user's full rights.
    /// It only catches the obvious cases so the user is asked before they run.
    /// </summary>
    public static class DangerScan
    {
        private sealed class Rule
        {
            public string Id;
            public Regex Pattern;
            public string Message;
            public bool TempOk;   // a line that also names the temp folder is not reported
        }

        private static readonly Rule[] Rules =
        {
            new Rule { Id = "process", Message = "starts another program (Process.Start / ProcessStartInfo)",
                Pattern = new Regex(@"\bProcess\s*\.\s*Start\s*\(|\bProcessStartInfo\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "file-delete", Message = "deletes files or folders (File.Delete / Directory.Delete) and does not use the temp folder",
                TempOk = true,
                Pattern = new Regex(@"\b(?:File|Directory)\s*\.\s*Delete\s*\(|\bFileSystem\s*\.\s*Delete(?:File|Directory)\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "network", Message = "uses the network (System.Net, HttpClient, WebClient, sockets, mail)",
                Pattern = new Regex(@"\bSystem\s*\.\s*Net\b|\b(?:HttpClient|HttpWebRequest|WebClient|WebRequest|FtpWebRequest|TcpClient|TcpListener|UdpClient|Socket|SmtpClient|ServicePointManager|ClientWebSocket|WebSocket)\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "registry", Message = "reads or writes the Windows registry",
                Pattern = new Regex(@"\bRegistry\s*\.|\bRegistryKey\b|\bMicrosoft\s*\.\s*Win32\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "native", Message = "calls native code (DllImport, LoadLibrary, NativeLibrary)",
                Pattern = new Regex(@"\[\s*DllImport\b|\bNativeLibrary\b|\bLoadLibrary\w*\b|\bGetDelegateForFunctionPointer\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "load-assembly", Message = "loads another assembly at run time (Assembly.Load*, Activator.CreateInstanceFrom)",
                Pattern = new Regex(@"\bAssembly\s*\.\s*(?:Load|LoadFrom|LoadFile|UnsafeLoadFrom)\b|\bActivator\s*\.\s*CreateInstanceFrom\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "exit", Message = "ends the Revit process (Environment.Exit / FailFast / Kill)",
                Pattern = new Regex(@"\bEnvironment\s*\.\s*(?:Exit|FailFast)\b|\bGetCurrentProcess\s*\(\s*\)\s*\.\s*Kill\b", RegexOptions.CultureInvariant) },
            new Rule { Id = "own-transaction", Message = "opens its own transaction: a change it makes to another open document is not previewed, rolled back or undone by BIMRadar",
                Pattern = new Regex(@"\bnew\s+(?:[\w.]+\s*\.\s*)?Transaction(?:Group)?\s*\(", RegexOptions.CultureInvariant) }
        };

        private static readonly Regex TempHint = new Regex(@"GetTempPath|GetTempFileName", RegexOptions.CultureInvariant);

        public static IList<DangerFinding> Scan(string source)
        {
            var found = new List<DangerFinding>();
            string[] lines = Blank(ScriptTemplate.Normalize(source)).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                foreach (Rule r in Rules)
                {
                    if (!r.Pattern.IsMatch(lines[i])) { continue; }
                    if (r.TempOk && TempHint.IsMatch(lines[i])) { continue; }
                    found.Add(new DangerFinding { Rule = r.Id, Line = i + 1, Message = r.Message });
                }
            }
            return found;
        }

        private static readonly Regex OwnTransaction = new Regex(@"\bTransaction(?:Group)?\b|\.\s*LoadFamily(?:Symbol)?\s*\(", RegexOptions.CultureInvariant);

        private static readonly Rule[] NoTransactionRules =
        {
            new Rule { Id = "irreversible", Message = "saves, synchronizes, reloads or unloads, closes or posts a command: Ctrl+Z cannot revert that",
                Pattern = new Regex(@"\.\s*(?:Save|SaveAs|SaveAndClose|SaveCloudModel|SaveAsCloudModel|SynchronizeWithCentral|ReloadLatest|Reload|ReloadFrom|LoadFrom|Unload|UnloadLocally|PostCommand|RelinquishOwnership|CheckoutElements|CheckoutWorksets)\s*\(|\b\w*[dD]oc\w*\s*\.\s*Close\s*\(", RegexOptions.CultureInvariant) }
        };

        /// <summary>
        /// Extra findings for a run with no transaction open, where calls that Revit refuses inside a transaction
        /// (save, sync, link reload) start to work. Best-effort like <see cref="Scan"/>.
        /// </summary>
        public static IList<DangerFinding> ScanNoTransaction(string source)
        {
            var found = new List<DangerFinding>();
            string[] lines = Blank(ScriptTemplate.Normalize(source)).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                foreach (Rule r in NoTransactionRules)
                {
                    if (r.Pattern.IsMatch(lines[i])) { found.Add(new DangerFinding { Rule = r.Id, Line = i + 1, Message = r.Message }); }
                }
            }
            return found;
        }

        /// <summary>
        /// The first line that names Transaction or TransactionGroup, or calls LoadFamily (which opens one by itself), 0 when
        /// none does. With no transaction open these change the model for good, so such a script may not run in that mode.
        /// </summary>
        public static int OwnTransactionLine(string source)
        {
            string[] lines = Blank(ScriptTemplate.Normalize(source)).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (OwnTransaction.IsMatch(lines[i])) { return i + 1; }
            }
            return 0;
        }

        /// <summary>Comments and the insides of string and char literals become spaces (newlines stay), so text in them is not matched.</summary>
        public static string Blank(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0, n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (c == '/' && i + 1 < n && text[i + 1] == '/')
                {
                    while (i < n && text[i] != '\n') { sb.Append(' '); i++; }
                }
                else if (c == '/' && i + 1 < n && text[i + 1] == '*')
                {
                    sb.Append("  ");
                    i += 2;
                    while (i < n && !(text[i] == '*' && i + 1 < n && text[i + 1] == '/')) { sb.Append(text[i] == '\n' ? '\n' : ' '); i++; }
                    if (i < n) { sb.Append("  "); i += 2; }
                }
                else if (c == '"' || c == '\'')
                {
                    bool verbatim = c == '"' && i > 0 && (text[i - 1] == '@' || (i > 1 && text[i - 1] == '$' && text[i - 2] == '@') || (i > 1 && text[i - 1] == '@' && text[i - 2] == '$'));
                    sb.Append(c);
                    i++;
                    while (i < n)
                    {
                        char d = text[i];
                        if (d == '\n' && !verbatim) { break; }                      // unterminated: stop at the line end
                        if (!verbatim && d == '\\' && i + 1 < n) { sb.Append("  "); i += 2; continue; }
                        if (d == c)
                        {
                            if (verbatim && i + 1 < n && text[i + 1] == c) { sb.Append("  "); i += 2; continue; }
                            break;
                        }
                        sb.Append(d == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < n && text[i] == c) { sb.Append(c); i++; }
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
            return sb.ToString();
        }

        /// <summary>One readable block for the refusal message.</summary>
        public static string Describe(IList<DangerFinding> findings)
        {
            var sb = new StringBuilder();
            foreach (DangerFinding f in findings) { sb.Append("  - ").Append(f).Append('\n'); }
            return sb.ToString().TrimEnd();
        }
    }
}
