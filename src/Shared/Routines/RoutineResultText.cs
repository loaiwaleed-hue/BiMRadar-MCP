using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>What the result dialog of a ribbon run shows. Plain text pieces, no Revit types.</summary>
    public sealed class RoutineResultSummary
    {
        public bool Ok;
        public string Headline = "";
        /// <summary>"3 changed, 0 added, 1 deleted" (empty when the run did not get that far).</summary>
        public string Counts = "";
        public int Changed;
        public int Added;
        public int Deleted;
        /// <summary>The script's Output text, cut for the dialog.</summary>
        public string Output = "";
        /// <summary>The whole output (what the Copy button puts on the clipboard).</summary>
        public string FullOutput = "";
        public bool OutputCut;
        /// <summary>The value the routine returned, as short JSON (empty when none).</summary>
        public string Value = "";
        /// <summary>When the run failed: what went wrong, with line numbers when there are any.</summary>
        public string Error = "";
        /// <summary>One more line of context (read-only run discarded changes, undo hint ...).</summary>
        public string Note = "";
    }

    /// <summary>Turns the dictionary a routine run returns (the same one run_routine returns) into the pieces of the result dialog.</summary>
    public static class RoutineResultText
    {
        public const int DefaultOutputChars = 1800;
        private const int MaxValueChars = 600;

        /// <param name="data">RoutineRunResult.Data; may be null when the run was refused before it started.</param>
        /// <param name="error">RoutineRunResult.Error; used when data does not say more.</param>
        public static RoutineResultSummary Summarize(string routineName, bool ok, string error, Dictionary<string, object> data, int maxOutputChars)
        {
            var r = new RoutineResultSummary { Ok = ok };
            r.Headline = ok ? "\"" + routineName + "\" finished" : "\"" + routineName + "\" did not run to the end";

            object v;
            // An applied run keeps "value" and "output" one level down, under "result".
            data = BIMRadar.Mcp.Shared.Workflows.StepData.Lift(data);
            if (data != null)
            {
                Dictionary<string, object> changes = Sub(data, "changes");
                if (changes != null)
                {
                    r.Added = CountOf(changes, "added");
                    r.Changed = CountOf(changes, "modified");
                    r.Deleted = CountOf(changes, "deleted");
                    r.Counts = r.Changed + " changed, " + r.Added + " added, " + r.Deleted + " deleted";
                }

                string output = data.TryGetValue("output", out v) ? v as string ?? "" : "";
                r.FullOutput = output;
                if (maxOutputChars > 0 && output.Length > maxOutputChars)
                {
                    r.Output = output.Substring(0, maxOutputChars).TrimEnd() + "\n… (" + (output.Length - maxOutputChars) + " more characters: use Copy output)";
                    r.OutputCut = true;
                }
                else { r.Output = output; }

                if (ok && data.TryGetValue("value", out v) && v != null)
                {
                    string json;
                    try { json = Json.Serialize(v); } catch (Exception) { json = Convert.ToString(v, CultureInfo.InvariantCulture); }
                    r.Value = json.Length > MaxValueChars ? json.Substring(0, MaxValueChars) + "…" : json;
                }

                if (!ok) { r.Error = Failure(data, error); }

                object disc;
                int total = r.Added + r.Changed + r.Deleted;
                if (ok && data.TryGetValue("discarded", out disc) && disc is bool && (bool)disc)
                {
                    r.Note = total > 0
                        ? "This routine is declared read-only (modifies_model is false), so its " + total + " change(s) were discarded and the model is as before."
                        : "Read-only routine: the model was not changed.";
                }
                else if (ok && total > 0)
                {
                    r.Note = "One undo step: press Ctrl+Z to revert everything this routine did.";
                }
                else if (ok && data.TryGetValue("note", out v) && v is string && ((string)v).IndexOf("nothing to undo", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r.Note = "The routine made no model changes, so there is nothing to undo.";
                }
            }
            else if (!ok) { r.Error = error ?? "The routine was not run."; }

            if (!ok && r.Error.Length == 0) { r.Error = error ?? "The routine did not complete."; }
            return r;
        }

        /// <summary>Compile errors (every one, with line and column), or the run-time error with its line, or the message the engine gave.</summary>
        private static string Failure(Dictionary<string, object> data, string error)
        {
            object v;
            var sb = new StringBuilder();
            var errors = data.TryGetValue("errors", out v) ? v as IList : null;
            if (errors != null && errors.Count > 0)
            {
                sb.Append("The routine does not compile:");
                foreach (object o in errors)
                {
                    var d = o as Dictionary<string, object>;
                    if (d == null) { continue; }
                    sb.Append("\n  ").Append(DescribeDiagnostic(d));
                }
                return sb.ToString();
            }
            Dictionary<string, object> err = Sub(data, "error");
            if (err != null)
            {
                sb.Append(Str(err, "type")).Append(": ").Append(Str(err, "message"));
                string line = Str(err, "line");
                if (line.Length > 0 && line != "0")
                {
                    sb.Append("\n  at line ").Append(line);
                    string text = Str(err, "lineText");
                    if (text.Length > 0) { sb.Append(": ").Append(text); }
                }
                else { sb.Append("\n  (the line is not available)"); }
                string cp = data.TryGetValue("commitProblem", out v) ? v as string : null;
                if (cp != null) { sb.Append("\n  Revit: ").Append(cp); }
                return sb.ToString();
            }
            if (data.TryGetValue("commitProblem", out v) && v is string) { return "Revit refused the routine's changes: " + v; }
            return error ?? "";
        }

        private static string DescribeDiagnostic(Dictionary<string, object> d)
        {
            string line = Str(d, "line");
            string col = Str(d, "column");
            string where = line.Length > 0 && line != "0" ? "line " + line + (col.Length > 0 && col != "0" ? ", column " + col : "") + ": " : "";
            string id = Str(d, "id");
            string text = where + (id.Length > 0 ? id + " " : "") + Str(d, "message");
            string lt = Str(d, "lineText");
            return lt.Length > 0 ? text + "   [" + lt + "]" : text;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        private static Dictionary<string, object> Sub(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        private static int CountOf(Dictionary<string, object> changes, string section)
        {
            Dictionary<string, object> s = Sub(changes, section);
            object c;
            if (s == null || !s.TryGetValue("count", out c) || c == null) { return 0; }
            try { return Convert.ToInt32(c, CultureInfo.InvariantCulture); } catch (Exception) { return 0; }
        }
    }
}
