using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>A Navisworks window the user can pick.</summary>
    internal sealed class NavisworksChoice
    {
        internal int Pid;
        internal string Label;
        public override string ToString() { return Label; }
    }

    internal sealed class NavisworksOutcome
    {
        internal string Message;
        /// <summary>Navisworks has loaded the new NWC.</summary>
        internal bool Loaded;
        /// <summary>Set when the user has to pick a window; nothing was done yet.</summary>
        internal List<NavisworksChoice> Choices;
    }

    /// <summary>
    /// The Navisworks half of 'Update Navisworks' in Revit: asks update_nwc over the local pipe what it would do, then
    /// does it, once. Blocking; runs off Revit's main thread. Nothing here is sent twice.
    /// </summary>
    internal sealed class NavisworksUpdate
    {
        private const string Tool = "update_nwc";

        internal const string NotOpenMessage = "Navisworks is not open: only the NWC was exported.";
        internal const string StoppedMessage = "BIMRadar is stopped in Navisworks, so only the NWC was exported. Press Start on the BIMRadar tab there and try again, or press Refresh in Navisworks.";
        internal const string AnswerYesMessage = "Answer Yes in Navisworks.";
        internal const string LoadingMessage = "Navisworks is loading the file\u2026";
        internal const string StillRunningMessage = "Navisworks did not answer in time. It may still be running, or waiting for Yes or No. Look at Navisworks and do not repeat it before it is done.";
        internal const string BusyMessage = "Navisworks is busy or a dialog is open there. Nothing was loaded. Close the dialog and try again, or press Refresh in Navisworks.";

        private readonly HostClient _navisworks;
        private readonly Func<bool> _isOpen;

        /// <param name="navisworks">An unattached Navisworks client; a copy of it is used and closed.</param>
        /// <param name="isOpen">Tells "Navisworks is closed" from "BIMRadar is stopped" when no session is listed.</param>
        internal NavisworksUpdate(HostClient navisworks, Func<bool> isOpen)
        {
            _navisworks = navisworks;
            _isOpen = isOpen;
        }

        /// <param name="chosen">The window the user picked, after an outcome with choices.</param>
        /// <param name="status">What to show while waiting.</param>
        /// <param name="toFront">Called with the process id before Navisworks asks Yes or No; false when Windows refused.</param>
        internal NavisworksOutcome Run(string path, int? chosen, Action<string> status, Func<int, bool> toFront)
        {
            List<SessionInfo> live = SessionSelector.Of(_navisworks.LiveSessions(), _navisworks.App).OrderBy(s => s.Pid).ToList();
            if (live.Count == 0) { return Say(_isOpen() ? StoppedMessage : NotOpenMessage); }
            SessionInfo session = live.Count == 1 && chosen == null ? live[0] : live.FirstOrDefault(s => s.Pid == chosen);
            if (session == null)
            {
                return new NavisworksOutcome
                {
                    Message = (chosen == null ? "Several Navisworks windows are open." : "That Navisworks window is closed.") + " Choose the one to update.",
                    Choices = live.Select(s => new NavisworksChoice
                    {
                        Pid = s.Pid,
                        Label = (string.IsNullOrEmpty(s.ActiveDocTitle) ? "(nothing open)" : s.ActiveDocTitle) + ", Navisworks " + s.AppYear
                            + " (process " + s.Pid.ToString(CultureInfo.InvariantCulture) + ")"
                    }).ToList()
                };
            }

            HostClient client = _navisworks.Sibling();
            bool sent = false;
            try
            {
                client.Attach(session.Pid);
                if (!client.HasTool(Tool)) { return Say("BIMRadar in this Navisworks is too old for this. Update BIMRadar, or press Refresh in Navisworks."); }
                Dictionary<string, object> preview = Call(client, path, true);
                if (False(preview, "applyEnabled"))
                {
                    return Say("Navisworks does not allow changes. Turn on '" + Switches.Writes + "' in BIMRadar > MCP Settings and try again, or press Refresh in Navisworks.");
                }
                if (Text(preview, "action") == "refresh")
                {
                    status(toFront(session.Pid) ? AnswerYesMessage : AnswerYesMessage + " Switch to Navisworks to see the question.");
                }
                else { status(LoadingMessage); }
                sent = true;
                Dictionary<string, object> done = Call(client, path, false);
                string action = Text(done, "action");
                NavisworksOutcome outcome = Say(action == "refreshed" ? "Navisworks refreshed the model. Check that the change shows there."
                    : action == "appended" ? "Navisworks added the NWC to the open model."
                    : action == "opened" ? "Navisworks opened the NWC."
                    : Text(done, "note") ?? "Navisworks answered without saying what it did. Look at Navisworks.");
                outcome.Loaded = action == "refreshed" || action == "appended" || action == "opened";
                return outcome;
            }
            catch (ServerToolException ex)
            {
                return Say(Problem(ex, sent));
            }
            finally { client.Close(); }
        }

        private static Dictionary<string, object> Call(HostClient client, string path, bool dryRun)
        {
            var args = new Dictionary<string, object> { { "path", path }, { "dry_run", dryRun } };
            return client.Call(Tool, args) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        private static string Problem(ServerToolException ex, bool sent)
        {
            if (sent && ex.OutcomeUnknown) { return StillRunningMessage; }
            if (ex.Kind == CallFailure.Busy) { return BusyMessage; }
            if (ex.Kind == CallFailure.Stopped) { return StoppedMessage; }
            if (ex.Message.IndexOf("Cancelled by the user", StringComparison.Ordinal) >= 0) { return "You answered No in Navisworks, so it was not refreshed. The NWC is exported."; }
            // The client puts "Navisworks reported an error (code): " before the plugin's own sentence.
            int at = ex.Message.IndexOf("): ", StringComparison.Ordinal);
            string text = ex.Message.StartsWith("Navisworks reported an error (", StringComparison.Ordinal) && at > 0 ? ex.Message.Substring(at + 3) : ex.Message;
            return "Navisworks was not updated: " + text;
        }

        private static bool False(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && false.Equals(v);
        }

        private static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }

        private static NavisworksOutcome Say(string message) { return new NavisworksOutcome { Message = message }; }
    }
}
