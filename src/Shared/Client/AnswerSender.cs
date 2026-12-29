using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>What became of one answer. Clashes in neither list were sent without an answer coming back.</summary>
    internal sealed class SendOutcome
    {
        internal readonly List<AnswerClash> Sent = new List<AnswerClash>();
        /// <summary>Surely not written: they wait for Navisworks.</summary>
        internal readonly List<AnswerClash> Keep = new List<AnswerClash>();
        internal string Message;
    }

    /// <summary>
    /// Takes an answer given in Revit to the Navisworks that has the same document open, over the local pipe. Blocking;
    /// runs off Revit's main thread. Nothing is sent twice, and a clash changed in Navisworks meanwhile is left to it.
    /// </summary>
    internal sealed class AnswerSender
    {
        private const int Chunk = 500; // the tools' limit
        private const string InfoTool = "get_document_info", ReportTool = "export_clash_report";
        internal const string Waits = " Kept: apply it from the Clashes panel in Navisworks.";

        private readonly HostClient _navisworks;
        private readonly Func<bool> _isOpen;

        /// <param name="navisworks">An unattached Navisworks client; copies of it are used and closed.</param>
        /// <param name="isOpen">Tells "Navisworks is closed" from "BIMRadar is stopped" when no session is listed.</param>
        internal AnswerSender(HostClient navisworks, Func<bool> isOpen)
        {
            _navisworks = navisworks;
            _isOpen = isOpen;
        }

        /// <summary>
        /// The same file: by the whole path; a document that was never saved has only its title.
        /// </summary>
        internal static bool SameDocument(string listDocument, string path, string title)
        {
            if (string.IsNullOrEmpty(listDocument)) { return false; }
            if (listDocument.IndexOfAny(new[] { '\\', '/' }) >= 0)
            {
                return string.Equals(listDocument.Replace('/', '\\'), (path ?? "").Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
            }
            // An unsaved file is "Untitled" in one place and "Untitled.nwf" in another.
            return string.IsNullOrEmpty(path) && string.Equals(DocumentNames.Stem(listDocument), DocumentNames.Stem(title), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The one session with this document open, attached; else null and why.</summary>
        /// <param name="document">Null when it is not known: then only a single window will do.</param>
        /// <param name="emptyToo">With no document given: a window with nothing open will do, a file is loaded into it next.</param>
        internal HostClient Find(string document, out string why, bool emptyToo = false)
        {
            why = null;
            List<SessionInfo> live = SessionSelector.Of(_navisworks.LiveSessions(), _navisworks.App).OrderBy(s => s.Pid).ToList();
            if (live.Count == 0)
            {
                why = _isOpen() ? "BIMRadar is stopped in Navisworks." : "Navisworks is not open.";
                return null;
            }
            if (document == null && live.Count > 1)
            {
                why = "Several Navisworks windows are open. Choose a test in the list first, so that the right one is used.";
                return null;
            }
            var found = new List<HostClient>();
            bool busy = false;
            foreach (SessionInfo session in live)
            {
                HostClient client = _navisworks.Sibling();
                bool keep = false;
                try
                {
                    client.Attach(session.Pid);
                    var info = client.Call(InfoTool, new Dictionary<string, object>()) as Dictionary<string, object>;
                    keep = info != null && (document == null || SameDocument(document, Text(info, "path"), Text(info, "title")));
                }
                catch (ServerToolException ex)
                {
                    keep = emptyToo && document == null && ex.Kind == CallFailure.NoDocument;
                    // Only a window that shows this file's name can be the one that did not answer.
                    busy |= ex.Kind == CallFailure.Busy
                        && (document == null || live.Count == 1 || string.Equals(DocumentNames.Stem(document), DocumentNames.Stem(session.ActiveDocTitle), StringComparison.OrdinalIgnoreCase));
                }
                if (keep) { found.Add(client); }
                else { client.Close(); }
            }
            if (found.Count == 1) { return found[0]; }
            foreach (HostClient c in found) { c.Close(); }
            why = found.Count > 1 ? "This file is open in " + found.Count + " Navisworks windows."
                : busy ? "Navisworks is busy or a dialog is open there."
                : document == null ? "No model is open in Navisworks." : "No Navisworks with BIMRadar has '" + DocumentNames.FileName(document) + "' open.";
            return null;
        }

        /// <param name="navisworksUser">The Windows user: a comment says so when somebody else typed it in Revit.</param>
        internal SendOutcome Run(ClashAnswer answer, string navisworksUser)
        {
            var outcome = new SendOutcome();
            string why;
            HostClient client = null;
            var left = new List<AnswerClash>(answer.Clashes); // surely not written yet
            int changed = 0;
            bool unknown = false;
            try
            {
                client = Find(answer.Document, out why);
                string tool = answer.Kind == ClashAnswer.StatusKind ? "set_clash_status" : answer.Kind == ClashAnswer.AssignKind ? "assign_clash" : "comment_clash";
                string argument = answer.Kind == ClashAnswer.StatusKind ? "status" : answer.Kind == ClashAnswer.AssignKind ? "assigned_to" : "comment";
                string value = answer.Kind == ClashAnswer.CommentKind ? answer.CommentFor(navisworksUser) : answer.Value;
                if (client != null && !client.HasTool(tool)) { why = "BIMRadar in this Navisworks cannot change clashes (Navisworks Manage is needed)."; }
                for (int from = 0; why == null && from < answer.Clashes.Count; from += Chunk)
                {
                    List<AnswerClash> chunk = answer.Clashes.Skip(from).Take(Chunk).ToList();
                    bool sent = false;
                    try
                    {
                        Dictionary<string, object> preview = Call(client, tool, chunk, answer.TestId, argument, value, true);
                        object enabled;
                        if (preview.TryGetValue("applyEnabled", out enabled) && false.Equals(enabled))
                        {
                            why = "Navisworks does not allow changes ('" + Switches.Writes + "' is off).";
                            break;
                        }
                        Dictionary<string, string> now = Before(preview);
                        List<AnswerClash> send = chunk.Where(c =>
                        {
                            string before;
                            return answer.Kind == ClashAnswer.CommentKind || (now.TryGetValue(c.Id, out before) && !AnswerCheck.Conflicts(answer, c, before));
                        }).ToList();
                        changed += chunk.Count - send.Count; // those stay in 'left'
                        if (send.Count == 0) { continue; }
                        sent = true;
                        Call(client, tool, send, answer.TestId, argument, value, false);
                        outcome.Sent.AddRange(send);
                        foreach (AnswerClash c in send) { left.Remove(c); }
                    }
                    catch (ServerToolException ex)
                    {
                        if (sent && ex.OutcomeUnknown)
                        {
                            unknown = true;
                            foreach (AnswerClash c in chunk) { left.Remove(c); }
                        }
                        why = ex.Kind == CallFailure.Busy ? "Navisworks is busy or a dialog is open there."
                            : ex.Kind == CallFailure.Stopped ? "BIMRadar is stopped in Navisworks."
                            : Plain(ex);
                    }
                }
            }
            catch (ServerToolException ex) { why = Plain(ex); }
            finally
            {
                if (client != null) { client.Close(); }
            }

            outcome.Keep.AddRange(left);
            outcome.Message = Say(answer, outcome, why, changed, unknown);
            return outcome;
        }

        private static string Say(ClashAnswer answer, SendOutcome o, string why, int changed, bool unknown)
        {
            var parts = new List<string>();
            if (o.Sent.Count > 0) { parts.Add("Sent to Navisworks: " + answer.Change + ", " + Count(o.Sent.Count) + "."); }
            if (unknown)
            {
                parts.Add("Navisworks did not answer for " + Count(answer.Clashes.Count - o.Sent.Count - o.Keep.Count)
                    + ": they may or may not be changed. Look there; they are not sent again.");
            }
            if (o.Keep.Count > 0)
            {
                string reason = why ?? Count(changed) + (changed == 1 ? " was" : " were") + " changed in Navisworks since this list was saved.";
                parts.Add(reason + Waits);
            }
            return string.Join(" ", parts);
        }

        private static string Count(int n) { return n.ToString("N0", CultureInfo.InvariantCulture) + (n == 1 ? " clash" : " clashes"); }

        /// <summary>The report of one test as a new HTML file; the path, or null and a sentence.</summary>
        /// <param name="document">Null for the one that is open.</param>
        /// <param name="testId">Null for all tests.</param>
        /// <param name="other">The file that is open instead of the wanted one, or null.</param>
        internal string Report(string document, string testId, out string why, out string other)
        {
            other = null;
            HostClient client = null;
            try
            {
                client = Find(document, out why);
                if (client == null)
                {
                    other = document == null ? null : OpenFile();
                    if (other == null) { why += " Open this file in Navisworks to make the report."; }
                    return null;
                }
                if (!client.HasTool(ReportTool)) { why = "BIMRadar in this Navisworks cannot make a report (Navisworks Manage is needed)."; return null; }
                var args = new Dictionary<string, object> { { "format", "html" }, { "dry_run", false } };
                if (testId != null) { args["test"] = testId; }
                // An older Navisworks plugin refuses an argument it does not know.
                if (TakesArgument(client, ReportTool, "pictures")) { args["pictures"] = true; }
                var reply = client.Call(ReportTool, args) as Dictionary<string, object>;
                string path = reply == null ? null : Text(reply, "path");
                if (path == null || !path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) { why = "Navisworks did not say where the report is."; return null; }
                why = Text(reply, "note"); // e.g. only the first so many clashes
                return path;
            }
            catch (ServerToolException ex)
            {
                why = "No report: " + Plain(ex);
                return null;
            }
            finally
            {
                if (client != null) { client.Close(); }
            }
        }

        /// <summary>The name of the file in the only Navisworks window, or null.</summary>
        private string OpenFile()
        {
            string why;
            HostClient client = Find(null, out why);
            if (client == null) { return null; }
            try
            {
                var info = client.Call(InfoTool, new Dictionary<string, object>()) as Dictionary<string, object>;
                return info == null ? null : DocumentNames.FileName(Text(info, "path") ?? Text(info, "title"));
            }
            catch (ServerToolException) { return null; }
            finally { client.Close(); }
        }

        private static bool TakesArgument(HostClient client, string tool, string argument)
        {
            object v;
            return client.Tools.OfType<Dictionary<string, object>>().Any(t => HostClient.ToolName(t) == tool
                && t.TryGetValue("inputSchema", out v) && v is Dictionary<string, object>
                && ((Dictionary<string, object>)v).TryGetValue("properties", out v) && v is Dictionary<string, object>
                && ((Dictionary<string, object>)v).ContainsKey(argument));
        }

        private static Dictionary<string, object> Call(HostClient client, string tool, IList<AnswerClash> clashes, string testId, string argument, string value, bool dryRun)
        {
            var args = new Dictionary<string, object>
            {
                { "result_ids", clashes.Select(c => (object)c.Id).ToList() }, { "test", testId }, { argument, value }, { "dry_run", dryRun }
            };
            return client.Call(tool, args) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        /// <summary>The value each clash has now, from the preview.</summary>
        private static Dictionary<string, string> Before(Dictionary<string, object> preview)
        {
            var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            object items;
            var list = preview.TryGetValue("items", out items) ? items as List<object> : null;
            foreach (Dictionary<string, object> d in (list ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                string id = Text(d, "id") ?? Text(d, "uniqueId");
                if (id != null) { now[id] = Text(d, "before"); }
            }
            return now;
        }

        /// <summary>The client puts "Navisworks reported an error (code): " before the plugin's own sentence.</summary>
        internal static string Plain(ServerToolException ex)
        {
            int at = ex.Message.IndexOf("): ", StringComparison.Ordinal);
            return ex.Message.StartsWith("Navisworks reported an error (", StringComparison.Ordinal) && at > 0 ? ex.Message.Substring(at + 3) : ex.Message;
        }

        private static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }
    }
}
