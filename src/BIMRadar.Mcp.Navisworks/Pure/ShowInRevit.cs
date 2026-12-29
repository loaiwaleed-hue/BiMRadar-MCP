using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One element to show in Revit, as plain text read from Navisworks before going to the background.</summary>
    internal sealed class RevitTarget
    {
        /// <summary>True for item 1 (red), false for item 2 (green).</summary>
        internal bool First;
        internal long? ElementId;
        internal string UniqueId;
        /// <summary>The source file and file of the loaded model the element is in.</summary>
        internal readonly List<string> Sources = new List<string>();
        /// <summary>The element's own "Source File", tried when no open document fits <see cref="Sources"/>.</summary>
        internal string ItemSource;
    }

    internal sealed class ShowRequest
    {
        internal readonly List<RevitTarget> Targets = new List<RevitTarget>();
        /// <summary>Elements that carry no Revit id.</summary>
        internal int NoId;
        /// <summary>The box around the clash points in mm; null when no point is known.</summary>
        internal double[] MinMm;
        internal double[] MaxMm;
        /// <summary>How many elements with an id there were before the limit.</summary>
        internal int Total;
    }

    /// <summary>One Revit window the user can pick when several have the same model open.</summary>
    internal sealed class RevitChoice
    {
        internal int Pid;
        internal string Label;
    }

    internal sealed class ShowOutcome
    {
        internal string Message;
        /// <summary>Set instead of a message when the user has to pick a Revit window.</summary>
        internal List<RevitChoice> Choices;
        /// <summary>The one Revit process something was selected in, to bring its window to the front; else null.</summary>
        internal int? ActivatePid;
        internal bool Selected;
    }

    /// <summary>
    /// "Show in Revit": finds the open Revit document of each element (the N1d rules) and selects and zooms there.
    /// Connects to each running Revit session, does the work and disconnects. Runs on a background thread: no
    /// Navisworks API in here.
    /// </summary>
    internal sealed class ShowInRevit
    {
        /// <summary>Per request. Revit answers at once when it is free; a dialog keeps it silent.</summary>
        internal const int ResponseTimeoutMs = 20000;
        private const string ClashViewTool = "show_clash_view";
        private const string NoneExistMarker = "None of the ";

        internal const string NotOpenMessage = "Revit is not open. Open the model in Revit and try again.";
        internal const string StoppedMessage = "BIMRadar is stopped in Revit. In Revit, press Start on the BIMRadar tab, then try again.";
        internal const string BusyMessage = "Revit is busy, or waiting for an answer to a dialog. Look at Revit, close the dialog, then try again.";

        private readonly HostClient _revit;
        private readonly string _userName;
        private readonly Func<bool> _revitIsRunning;

        private sealed class Session
        {
            internal SessionInfo Info;
            internal HostClient Client;
            internal string Title;
            internal string Path;
            internal ServerToolException Error;
            internal List<string> Links;
            internal readonly List<RevitTarget> Targets = new List<RevitTarget>();
        }

        /// <param name="revit">An unattached Revit client; each session is reached over a copy of it.</param>
        /// <param name="revitIsRunning">Tells "Revit is closed" from "BIMRadar is stopped" when no session is listed.</param>
        internal ShowInRevit(HostClient revit, string userName, Func<bool> revitIsRunning)
        {
            _revit = revit;
            _userName = userName;
            _revitIsRunning = revitIsRunning;
        }

        /// <param name="chosen">The Revit windows the user picked, after outcomes with choices.</param>
        internal ShowOutcome Run(ShowRequest request, ICollection<int> chosen = null)
        {
            if (request.Targets.Count == 0)
            {
                return Say(request.NoId > 0
                    ? "These items have no Revit element id (not from Revit, or exported without element ids)."
                    : "This card has no elements to show.");
            }
            var sessions = new List<Session>();
            try
            {
                foreach (SessionInfo info in SessionSelector.Of(_revit.LiveSessions(), _revit.App).OrderBy(s => s.Pid))
                {
                    sessions.Add(Open(info));
                }
                if (sessions.Count == 0) { return Say(_revitIsRunning() ? StoppedMessage : NotOpenMessage); }
                List<Session> usable = sessions.Where(s => s.Error == null).ToList();
                if (usable.Count == 0 && sessions.All(s => s.Error.Kind != CallFailure.NoDocument))
                {
                    return Say(Problem(sessions[0].Error));
                }
                return Show(request, sessions, usable, chosen ?? new int[0]);
            }
            finally
            {
                foreach (Session s in sessions) { s.Client.Close(); }
            }
        }

        private Session Open(SessionInfo info)
        {
            var session = new Session { Info = info, Client = _revit.Sibling(), Title = info.ActiveDocTitle };
            try
            {
                session.Client.Attach(info.Pid);
                Dictionary<string, object> project = Call(session, "get_project_info", new Dictionary<string, object>());
                session.Title = Text(project, "title") ?? session.Title;
                session.Path = Text(project, "path");
            }
            catch (ServerToolException ex)
            {
                session.Error = ex;
            }
            return session;
        }

        private ShowOutcome Show(ShowRequest request, List<Session> sessions, List<Session> usable, ICollection<int> chosen)
        {
            var unmatched = new List<RevitTarget>();
            foreach (RevitTarget target in request.Targets)
            {
                List<Session> best = BestMatches(target.Sources, usable);
                if (best.Count == 0 && target.ItemSource != null) { best = BestMatches(new[] { target.ItemSource }, usable); }
                if (best.Count == 0) { unmatched.Add(target); continue; }
                Session one = best.Count == 1 ? best[0] : best.FirstOrDefault(s => chosen.Contains(s.Info.Pid));
                if (one == null) { return Ask(best); }
                one.Targets.Add(target);
            }

            var warnings = new List<string>();
            var lines = new List<string>();
            ServerToolException failure = null;
            unmatched = FindRenamed(unmatched, usable, warnings);

            int found = 0, missing = 0;
            var shown = new List<Session>();
            bool zoomed = true, viewed = false;
            foreach (Session session in usable.Where(s => s.Targets.Count > 0))
            {
                try
                {
                    // The clear 3D view when this Revit can make it; else, or when it is not allowed, select and zoom.
                    string noView = null;
                    bool clear = session.Client.HasTool(ClashViewTool);
                    var there = new List<RevitTarget>();
                    int here = Select(session, !clear, ref zoomed, there);
                    if (clear)
                    {
                        // Some pieces carry the id of their type, which cannot be selected: the view finds them by place.
                        var all = new List<RevitTarget>(there);
                        all.AddRange(session.Targets.Where(t => t.ElementId.HasValue && !there.Any(x => x == t || x.First == t.First && x.ElementId == t.ElementId))
                            .Select(t => new RevitTarget { First = t.First, ElementId = t.ElementId }));
                        int lostThere = -1;
                        bool made = all.Count > 0 && ClashView(session, request, all, out noView, out lostThere);
                        if (made)
                        {
                            viewed = true;
                            if (lostThere >= 0) { here = Math.Max(here, all.Count - lostThere); }
                        }
                        else if (here > 0)
                        {
                            Select(session, true, ref zoomed, new List<RevitTarget>());
                            lines.Add(noView);
                        }
                    }
                    found += here;
                    int lost = session.Targets.Count - here;
                    missing += lost;
                    if (here > 0) { shown.Add(session); }
                    if (lost > 0)
                    {
                        lines.Add(Count(lost) + " not found in '" + session.Title + "' (deleted or changed since the export).");
                    }
                }
                catch (ServerToolException ex)
                {
                    failure = ex;
                    lines.Add("'" + session.Title + "': " + Problem(ex));
                }
            }

            Explain(unmatched, usable, lines);
            Session silent = sessions.FirstOrDefault(s => s.Error != null && s.Error.Kind != CallFailure.NoDocument);
            if (silent != null && (unmatched.Count > 0 || found == 0))
            {
                lines.Add("One Revit window could not be asked. " + Problem(silent.Error));
            }
            if (request.NoId > 0) { lines.Add(Count(request.NoId) + " without a Revit element id."); }
            if (request.Total > request.Targets.Count)
            {
                lines.Add("Only the first " + request.Targets.Count + " of " + request.Total + " elements were looked for.");
            }
            lines.AddRange(warnings);

            var outcome = new ShowOutcome { Selected = found > 0 };
            string head;
            if (found > 0)
            {
                head = (viewed ? "Showing " : "Selected ") + found + " of " + request.Targets.Count + (request.Targets.Count == 1 ? " element" : " elements") + " in Revit ("
                    + string.Join(", ", shown.Select(s => "'" + s.Title + "'").ToArray()) + ").";
                if (!zoomed) { lines.Add("Revit did not zoom to them."); }
                if (shown.Count == 1) { outcome.ActivatePid = shown[0].Info.Pid; }
            }
            else
            {
                head = failure != null && failure.Kind == CallFailure.Busy ? "Nothing was confirmed as selected." : "Nothing was selected.";
            }
            lines.Insert(0, head);
            outcome.Message = string.Join("\n", lines.ToArray());
            return outcome;
        }

        private List<Session> BestMatches(IList<string> sources, List<Session> sessions)
        {
            var ranked = new List<KeyValuePair<Session, int>>();
            foreach (Session s in sessions)
            {
                int rank = DocumentNames.Best(sources, s.Title, s.Path, _userName);
                if (rank != DocumentNames.NoMatch) { ranked.Add(new KeyValuePair<Session, int>(s, rank)); }
            }
            if (ranked.Count == 0) { return new List<Session>(); }
            int top = ranked.Min(x => x.Value);
            return ranked.Where(x => x.Value == top).Select(x => x.Key).ToList();
        }

        private static ShowOutcome Ask(List<Session> sessions)
        {
            var choices = new List<RevitChoice>();
            foreach (Session s in sessions)
            {
                choices.Add(new RevitChoice
                {
                    Pid = s.Info.Pid,
                    Label = s.Title + ", Revit " + s.Info.AppYear + " (process " + s.Info.Pid.ToString(CultureInfo.InvariantCulture) + ")"
                });
            }
            return new ShowOutcome { Choices = choices, Message = "This model is open in more than one Revit window. Pick one." };
        }

        /// <summary>
        /// A renamed file: when no name fits, one element's UniqueId is looked for in every open document, and a
        /// single holder takes all elements of that source (N1d).
        /// </summary>
        private static List<RevitTarget> FindRenamed(List<RevitTarget> unmatched, List<Session> sessions, List<string> warnings)
        {
            var left = new List<RevitTarget>();
            foreach (IGrouping<string, RevitTarget> group in unmatched.GroupBy(SourceKey))
            {
                RevitTarget probe = group.FirstOrDefault(t => t.UniqueId != null);
                List<Session> holders = probe == null ? new List<Session>() : sessions.Where(s => Has(s, probe.UniqueId)).ToList();
                if (holders.Count != 1) { left.AddRange(group); continue; }
                holders[0].Targets.AddRange(group);
                warnings.Add("The file name of '" + holders[0].Title + "' does not match the source file; check that it is the right model.");
            }
            return left;
        }

        private static bool Has(Session session, string uniqueId)
        {
            if (session.Error != null) { return false; }
            try
            {
                Call(session, "get_element", new Dictionary<string, object> { { "element", uniqueId } });
                return true;
            }
            catch (ServerToolException ex)
            {
                if (ex.Kind == CallFailure.Busy) { session.Error = ex; } // do not keep asking
                return false;
            }
        }

        /// <summary>Selects by UniqueId, then the rest by Element ID. Returns how many elements were found.</summary>
        private static int Select(Session session, bool zoom, ref bool zoomed, List<RevitTarget> there)
        {
            var first = session.Targets.Select(t => t.UniqueId != null ? (object)t.UniqueId : t.ElementId.Value).ToList();
            HashSet<string> missing = Select(session, first, "replace", zoom, ref zoomed);
            List<RevitTarget> retry = session.Targets
                .Where(t => t.UniqueId != null && t.ElementId.HasValue && missing.Contains(t.UniqueId)).ToList();
            int lost = session.Targets.Count(t => missing.Contains(Key(t)));
            there.AddRange(session.Targets.Where(t => !missing.Contains(Key(t))));
            if (retry.Count > 0)
            {
                var ids = retry.Select(t => (object)t.ElementId.Value).ToList();
                HashSet<string> still = Select(session, ids, lost == session.Targets.Count ? "replace" : "add", zoom, ref zoomed);
                // Found by Element ID only: the UniqueId must not be used again.
                there.AddRange(retry.Where(t => !still.Contains(t.ElementId.Value.ToString(CultureInfo.InvariantCulture)))
                    .Select(t => new RevitTarget { First = t.First, ElementId = t.ElementId }));
                lost -= retry.Count(t => !still.Contains(t.ElementId.Value.ToString(CultureInfo.InvariantCulture)));
            }
            return session.Targets.Count - lost;
        }

        /// <summary>Opens the "BIMRadar Clash" view on the elements found. False with the reason when Revit did not do it.</summary>
        /// <param name="missing">How many Revit did not find; -1 when an older BIMRadar does not say.</param>
        private static bool ClashView(Session session, ShowRequest request, List<RevitTarget> there, out string problem, out int missing)
        {
            problem = null;
            missing = -1;
            var args = new Dictionary<string, object> { { "dry_run", false } };
            foreach (bool side in new[] { true, false })
            {
                List<object> ids = there.Where(t => t.First == side).Select(t => t.UniqueId != null ? (object)t.UniqueId : t.ElementId.Value).ToList();
                if (ids.Count > 0) { args[side ? "item1" : "item2"] = ids; }
            }
            if (request.MinMm != null)
            {
                args["min_mm"] = request.MinMm.Select(v => (object)v).ToList();
                args["max_mm"] = request.MaxMm.Select(v => (object)v).ToList();
            }
            try
            {
                object lost;
                if (Call(session, ClashViewTool, args).TryGetValue("missing", out lost) && lost is long) { missing = (int)(long)lost; }
                return true;
            }
            catch (ServerToolException ex)
            {
                if (ex.Kind == CallFailure.Busy) { throw; } // it may still be running: do nothing on top of it
                problem = "The clear view was not opened: " + ex.Message;
                return false;
            }
        }

        /// <summary>One select_elements call; returns the ids Revit does not have, as text.</summary>
        private static HashSet<string> Select(Session session, List<object> ids, string mode, bool zoom, ref bool zoomed)
        {
            var args = new Dictionary<string, object> { { "elements", ids }, { "mode", mode } };
            bool canZoom = TakesZoom(session.Client);
            if (canZoom && zoom) { args["zoom"] = true; }
            Dictionary<string, object> reply;
            try
            {
                reply = Call(session, "select_elements", args);
            }
            catch (ServerToolException ex)
            {
                if (ex.Message.IndexOf(NoneExistMarker, StringComparison.Ordinal) < 0) { throw; }
                return new HashSet<string>(ids.Select(Invariant), StringComparer.Ordinal);
            }
            object value;
            if (zoom && (!canZoom || (reply.TryGetValue("zoomed", out value) && value is bool && !(bool)value))) { zoomed = false; }
            var missing = new HashSet<string>(StringComparer.Ordinal);
            var list = reply.TryGetValue("missing", out value) ? value as List<object> : null;
            if (list != null) { foreach (object id in list) { missing.Add(Invariant(id)); } }
            return missing;
        }

        /// <summary>An older BIMRadar in Revit selects but does not know "zoom".</summary>
        private static bool TakesZoom(HostClient client)
        {
            foreach (Dictionary<string, object> tool in client.Tools.OfType<Dictionary<string, object>>())
            {
                if (HostClient.ToolName(tool) != "select_elements") { continue; }
                object schema, properties;
                var s = tool.TryGetValue("inputSchema", out schema) ? schema as Dictionary<string, object> : null;
                var p = s != null && s.TryGetValue("properties", out properties) ? properties as Dictionary<string, object> : null;
                return p != null && p.ContainsKey("zoom");
            }
            return false;
        }

        /// <summary>Why elements with no matching document were not looked up: linked but not open, or not open.</summary>
        private void Explain(List<RevitTarget> unmatched, List<Session> sessions, List<string> lines)
        {
            foreach (IGrouping<string, RevitTarget> group in unmatched.GroupBy(SourceKey))
            {
                RevitTarget target = group.First();
                var sources = new List<string>(target.Sources);
                if (target.ItemSource != null) { sources.Add(target.ItemSource); }
                string count = Count(group.Count());
                if (sources.Count == 0)
                {
                    lines.Add(count + ": the source file is unknown, so the model could not be found.");
                    continue;
                }
                string linked = null;
                foreach (Session host in sessions)
                {
                    string link = Links(host).FirstOrDefault(l => sources.Any(s => DocumentNames.Match(s, l, null, _userName) != DocumentNames.NoMatch));
                    if (link == null) { continue; }
                    linked = count + " in '" + link + "', which is linked into '" + host.Title + "' but not open. Open that model in Revit and try again.";
                    break;
                }
                // The item's own Source File names the design file even when the loaded file is a combined NWD.
                lines.Add(linked ?? count + " in '" + DocumentNames.FileName(target.ItemSource ?? sources[0])
                    + "', which is not open in Revit. Open it (as the active model, with BIMRadar started) and try again.");
            }
        }

        private static List<string> Links(Session session)
        {
            if (session.Links != null) { return session.Links; }
            session.Links = new List<string>();
            if (session.Error != null) { return session.Links; }
            try { session.Links = RevitQueries.LinkNames(Call(session, "query_elements", RevitQueries.LinkArguments())); }
            catch (ServerToolException) { } // the "not open" message still holds
            return session.Links;
        }

        private static Dictionary<string, object> Call(Session session, string tool, Dictionary<string, object> args)
        {
            session.Client.EnsureConnected();
            if (!session.Client.HasTool(tool))
            {
                throw new ServerToolException("BIMRadar in this Revit is too old for this button. Update BIMRadar.");
            }
            return session.Client.Call(tool, args) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        private static string Problem(ServerToolException ex)
        {
            switch (ex.Kind)
            {
                case CallFailure.Busy: return BusyMessage;
                case CallFailure.Stopped: return StoppedMessage;
                case CallFailure.NoDocument: return "No model is open in Revit.";
                default: return "Revit could not do it: " + ex.Message;
            }
        }

        private static ShowOutcome Say(string message) { return new ShowOutcome { Message = message }; }

        private static string Count(int n) { return n + (n == 1 ? " element" : " elements"); }

        private static string Key(RevitTarget t) { return t.UniqueId ?? t.ElementId.Value.ToString(CultureInfo.InvariantCulture); }

        private static string SourceKey(RevitTarget t) { return string.Join("|", t.Sources.ToArray()) + "|" + t.ItemSource; }

        private static string Invariant(object id) { return Convert.ToString(id, CultureInfo.InvariantCulture); }

        private static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v is string && ((string)v).Trim().Length > 0 ? (string)v : null;
        }
    }
}
