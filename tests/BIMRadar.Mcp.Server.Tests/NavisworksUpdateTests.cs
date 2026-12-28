using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        /// <summary>A scripted Navisworks session that answers update_nwc.</summary>
        private sealed class UpdateNavis
        {
            public FakeRevit Session;
            public string Action = "refresh";
            public bool ApplyEnabled = true;
            public RpcException PreviewError, ApplyError;
            public readonly List<bool> DryRuns = new List<bool>();
            public readonly List<string> Seen = new List<string>(); // status and front calls, and the apply

            public object Handle(string tool, Dictionary<string, object> args)
            {
                bool dryRun = (bool)args["dry_run"];
                DryRuns.Add(dryRun);
                Equal(2, args.Count, "only path and dry_run: no bypass argument");
                if (dryRun)
                {
                    if (PreviewError != null) { throw PreviewError; }
                    return D("action", Action, "applyEnabled", ApplyEnabled);
                }
                Seen.Add("apply");
                if (ApplyError != null) { throw ApplyError; }
                return D("action", Action == "refresh" ? "refreshed" : Action == "append" ? "appended" : "opened");
            }

            public static UpdateNavis Add(Harness h, int pid, string doc, bool tool = true)
            {
                var n = new UpdateNavis { Session = h.AddNavisworks(pid, doc) };
                if (tool) { n.Session.ToolNames = new List<string> { "update_nwc" }; }
                n.Session.Handler = n.Handle;
                return n;
            }

            public NavisworksOutcome Run(Harness h, int? chosen = null, bool open = true, bool front = true)
            {
                return new NavisworksUpdate(h.Navisworks, () => open).Run("C:\\export\\ARC.nwc", chosen,
                    s => Seen.Add("status " + s), pid => { Seen.Add("front " + pid); return front; });
            }
        }

        private static void RegisterNavisworksUpdate()
        {
            Add("update navisworks: closed and stopped are told apart", () =>
            {
                var h = new Harness();
                var update = new NavisworksUpdate(h.Navisworks, () => false);
                Equal(NavisworksUpdate.NotOpenMessage, update.Run("C:\\a.nwc", null, s => { }, p => true).Message, "closed");
                Equal(NavisworksUpdate.StoppedMessage, new NavisworksUpdate(h.Navisworks, () => true).Run("C:\\a.nwc", null, s => { }, p => true).Message, "stopped");
            });

            Add("update navisworks: a refresh says Answer Yes and brings the window to the front before it applies", () =>
            {
                var h = new Harness();
                UpdateNavis n = UpdateNavis.Add(h, 7, "Federated");
                NavisworksOutcome o = n.Run(h);
                Equal("front 7|status " + NavisworksUpdate.AnswerYesMessage + "|apply", string.Join("|", n.Seen), "order");
                Equal("True False", string.Join(" ", n.DryRuns), "preview, then once");
                True(o.Message.StartsWith("Navisworks refreshed", StringComparison.Ordinal) && o.Choices == null, o.Message);
                True(h.Factory.Links.All(l => l.Disposed), "closed");

                n.Seen.Clear();
                n.Run(h, null, true, false);
                True(n.Seen[1].Contains("Switch to Navisworks"), n.Seen[1]);

                foreach (string action in new[] { "append", "open" })
                {
                    n.Action = action;
                    n.Seen.Clear();
                    o = n.Run(h);
                    Equal("status " + NavisworksUpdate.LoadingMessage + "|apply", string.Join("|", n.Seen), "no question for " + action);
                    True(o.Message.Contains(action == "append" ? "added" : "opened"), o.Message);
                }
            });

            Add("update navisworks: several windows ask by document name, then only the chosen one works", () =>
            {
                var h = new Harness();
                UpdateNavis a = UpdateNavis.Add(h, 7, "Federated"), b = UpdateNavis.Add(h, 9, "");
                NavisworksOutcome o = a.Run(h);
                Equal("Federated, Navisworks 2025 (process 7)|(nothing open), Navisworks 2025 (process 9)", string.Join("|", o.Choices.Select(c => c.Label)), "labels");
                Equal(0, a.DryRuns.Count + b.DryRuns.Count, "nothing before the answer");
                a.Run(h, 9);
                Equal(0, a.DryRuns.Count, "not the other");
                Equal(2, b.DryRuns.Count, "the chosen");
                True(a.Run(h, 55).Choices.Count == 2, "a closed choice asks again");
            });

            Add("update navisworks: switched off, too old, refused and No are said plainly", () =>
            {
                var h = new Harness();
                UpdateNavis n = UpdateNavis.Add(h, 7, "F");
                n.ApplyEnabled = false;
                True(n.Run(h).Message.Contains(Switches.Writes), "switch");
                Equal("True", string.Join(" ", n.DryRuns), "not applied");
                n.ApplyEnabled = true;
                n.PreviewError = new RpcException(ErrorCodes.ToolFailed, "The open document is an NWD.");
                Equal("Navisworks was not updated: The open document is an NWD.", n.Run(h).Message, "refusal");
                n.PreviewError = null;
                n.ApplyError = new RpcException(ErrorCodes.ToolFailed, "Cancelled by the user in Navisworks; nothing was loaded.");
                True(n.Run(h).Message.StartsWith("You answered No", StringComparison.Ordinal), "no");
                var old = new Harness();
                UpdateNavis.Add(old, 7, "F", false);
                True(new NavisworksUpdate(old.Navisworks, () => true).Run("C:\\a.nwc", null, s => { }, p => true).Message.Contains("too old"), "old");
            });

            Add("update navisworks: a timeout or lost answer is never repeated and says it may still run", () =>
            {
                var h = new Harness();
                UpdateNavis n = UpdateNavis.Add(h, 7, "F");
                n.ApplyError = new RpcException(ErrorCodes.Timeout, "slow");
                Equal(NavisworksUpdate.StillRunningMessage, n.Run(h).Message, "timeout");
                Equal("True False", string.Join(" ", n.DryRuns), "once");

                n.ApplyError = null;
                n.DryRuns.Clear();
                n.Seen.Clear();
                var update = new NavisworksUpdate(h.Navisworks, () => true);
                NavisworksOutcome o = update.Run("C:\\a.nwc", null, s => h.Factory.LastLink.Drop = DropMode.AfterSend, p => true);
                Equal(NavisworksUpdate.StillRunningMessage, o.Message, "lost");
                Equal("True False", string.Join(" ", n.DryRuns), "ran once, not sent again");
            });

            Add("update navisworks: busy before the change says nothing was loaded", () =>
            {
                var h = new Harness();
                UpdateNavis n = UpdateNavis.Add(h, 7, "F");
                n.PreviewError = new RpcException(ErrorCodes.Busy, "busy");
                Equal(NavisworksUpdate.BusyMessage, n.Run(h).Message, "preview");
                n.PreviewError = new RpcException(ErrorCodes.Timeout, "slow");
                True(n.Run(h).Message != NavisworksUpdate.StillRunningMessage, "a preview changes nothing");
                n.PreviewError = null;
                n.Session.BusyForConnect = true;
                Equal(NavisworksUpdate.BusyMessage, n.Run(h).Message, "connect");
            });
        }
    }
}
