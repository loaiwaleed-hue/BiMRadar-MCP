using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        /// <summary>A scripted Revit session for the panel: select_elements behaves like the add-in's.</summary>
        private sealed class PanelRevit
        {
            public string Title;
            public bool Zoom = true;                 // the add-in's select_elements knows "zoom"
            public RpcException SelectError;
            public int ViewMissing = -1;
            public RpcException ViewError;
            public readonly List<Dictionary<string, object>> Views = new List<Dictionary<string, object>>();
            public RpcException ProjectError;
            public FakeRevit Session;
            public readonly Dictionary<long, string> Elements = new Dictionary<long, string>();
            public readonly List<string> Links = new List<string>();
            public readonly List<Dictionary<string, object>> Selects = new List<Dictionary<string, object>>();
            public readonly HashSet<long> Selected = new HashSet<long>();

            public object Handle(string tool, Dictionary<string, object> args)
            {
                switch (tool)
                {
                    case "get_project_info":
                        if (ProjectError != null) { throw ProjectError; }
                        return D("title", Title, "path", "C:\\work\\" + Title + ".rvt");
                    case "query_elements":
                        return D("elements", Links.Select(l => (object)D("label", "RVT Links: " + l + " : 1 : location <Not Shared>")).ToList());
                    case "get_element":
                        if (!Elements.ContainsValue((string)args["element"])) { throw new RpcException(ErrorCodes.ToolFailed, "not found"); }
                        return D("id", 1L);
                    case "select_elements":
                        Selects.Add(args);
                        if (SelectError != null) { throw SelectError; }
                        var missing = new List<object>();
                        var found = new List<long>();
                        foreach (object id in (List<object>)args["elements"])
                        {
                            var hit = Elements.Where(e => id is long ? e.Key == (long)id : e.Value == (string)id).ToList();
                            if (hit.Count == 0) { missing.Add(id); } else { found.Add(hit[0].Key); }
                        }
                        if (found.Count == 0)
                        {
                            throw new RpcException(ErrorCodes.ToolFailed, "None of the 1 element(s) exist in the active document, so the selection was left unchanged.");
                        }
                        if ((string)args["mode"] == "replace") { Selected.Clear(); }
                        foreach (long id in found) { Selected.Add(id); }
                        var result = D("missing", missing);
                        if (args.ContainsKey("zoom")) { result["zoomed"] = true; }
                        return result;
                    case "show_clash_view":
                        Views.Add(args);
                        if (ViewError != null) { throw ViewError; }
                        return ViewMissing < 0 ? D("applied", true) : D("applied", true, "missing", (long)ViewMissing);
                    default: throw new RpcException(ErrorCodes.MethodNotFound, "no " + tool);
                }
            }
        }

        private sealed class PanelHarness
        {
            public readonly Harness H = new Harness();
            public bool RevitRunning;

            public PanelRevit Add(int pid, string title, bool zoom = true, bool view = false)
            {
                var revit = new PanelRevit { Title = title, Zoom = zoom };
                var tools = new List<string> { "get_project_info", "query_elements", "get_element", "select_elements" };
                if (view) { tools.Add("show_clash_view"); }
                revit.Session = H.AddRevit(pid, title, tools.ToArray());
                revit.Session.Handler = revit.Handle;
                if (zoom) { revit.Session.Properties["select_elements"] = D("elements", D(), "zoom", D()); }
                return revit;
            }

            public ShowOutcome Run(ShowRequest request, params int[] chosen)
            {
                return new ShowInRevit(H.Client.Sibling(), "me", () => RevitRunning).Run(request, chosen);
            }
        }

        private static RevitTarget Target(string source, long? elementId, string uniqueId = null, string itemSource = null)
        {
            var t = new RevitTarget { ElementId = elementId, UniqueId = uniqueId, ItemSource = itemSource };
            if (source != null) { t.Sources.Add("D:\\export\\" + source); }
            return t;
        }

        private static ShowRequest Ask(params RevitTarget[] targets)
        {
            var r = new ShowRequest { Total = targets.Length };
            r.Targets.AddRange(targets);
            return r;
        }

        private static void Has(ShowOutcome outcome, string text)
        {
            True(outcome.Message.Contains(text), "expected '" + text + "' in: " + outcome.Message);
        }

        private static void RegisterShowInRevit()
        {
            Add("show in revit: selects and zooms in both models, then disconnects", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "ARC_detached"), mep = p.Add(20, "MEP");
                arc.Elements[101] = WallUid;
                mep.Elements[202] = PipeUid;
                ShowOutcome o = p.Run(Ask(Target("ARC.nwc", 101), Target("MEP.rvt", 999, PipeUid)));
                Has(o, "Selected 2 of 2 elements in Revit ('ARC_detached', 'MEP').");
                True(o.Selected && o.ActivatePid == null, "two windows: none is brought to the front");
                True(arc.Selected.SetEquals(new long[] { 101 }) && mep.Selected.SetEquals(new long[] { 202 }), "selected");
                Equal(true, arc.Selects[0]["zoom"], "zoom asked");
                True(p.H.Factory.Links.All(l => l.Disposed), "every connection closed");
                True(!p.H.Log.Lines.Any(l => l.Contains(arc.Session.Token)), "token never logged");
                True(p.H.Factory.Links.Count == 2, "one connection per session");
            });

            Add("show in revit: opens the clear view with the sides and the clash box; falls back to select and zoom", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "ARC", true, true);
                arc.Elements[101] = WallUid;
                arc.Elements[102] = "other";
                RevitTarget wall = Target("ARC.rvt", 101, WallUid), stair = Target("ARC.rvt", 102, "gone");
                wall.First = true;
                ShowRequest request = Ask(wall, stair, Target("ARC.rvt", 555));
                request.MinMm = new[] { 1.0, 2, 3 };
                request.MaxMm = new[] { 4.0, 5, 6 };
                ShowOutcome o = p.Run(request);
                Has(o, "Showing 2 of 3 elements in Revit ('ARC').");
                Dictionary<string, object> view = arc.Views.Single();
                Equal(WallUid, ((List<object>)view["item1"]).Single(), "red");
                Equal("102,555", string.Join(",", (List<object>)view["item2"]), "green, by the id that was found, and one that Revit may find by its place");
                Equal(false, view["dry_run"], "done, not previewed");
                Equal(3, ((List<object>)view["min_mm"]).Count, "box");
                True(arc.Selects.All(x => !x.ContainsKey("zoom")), "no zoom before the view opens");
                True(!o.Message.Contains("did not zoom"), o.Message);

                // Ids of types: nothing to select, but the view finds the pieces.
                arc.ViewMissing = 0;
                o = p.Run(Ask(Target("ARC.rvt", 700), Target("ARC.rvt", 701)));
                Has(o, "Showing 2 of 2 elements in Revit ('ARC').");
                True(!o.Message.Contains("not found"), o.Message);
                arc.ViewMissing = -1;

                arc.ViewError = new RpcException(ErrorCodes.ToolFailed, "None of the clashing elements exist in the active document.");
                o = p.Run(Ask(Target("ARC.rvt", 700)));
                Has(o, "Nothing was selected.");
                Has(o, "1 element not found in 'ARC'");
                arc.ViewError = new RpcException(ErrorCodes.Disabled, "switched off");
                arc.Selects.Clear();
                o = p.Run(request);
                Has(o, "Selected 2 of 3 elements in Revit ('ARC').");
                Has(o, "The clear view was not opened: ");
                True(arc.Selects.Any(x => x.ContainsKey("zoom")), "selects and zooms instead");
            });

            Add("show in revit: UniqueId first, then Element ID; found N of M", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "ARC");
                arc.Elements[101] = WallUid;
                arc.Elements[102] = "other";
                ShowOutcome o = p.Run(Ask(Target("ARC.rvt", 101, "gone"), Target("ARC.rvt", 102), Target("ARC.rvt", 555)));
                Has(o, "Selected 2 of 3 elements in Revit ('ARC').");
                Has(o, "1 element not found in 'ARC'");
                True(arc.Selected.SetEquals(new long[] { 101, 102 }), "both kept");
                Equal("add", arc.Selects[1]["mode"], "the second pass adds");
                Equal(10, o.ActivatePid.Value, "front");
                Has(p.Run(Ask(Target("ARC.rvt", 555))), "Nothing was selected.\n1 element not found in 'ARC'");
            });

            Add("show in revit: an older add-in without zoom still selects", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "ARC", false);
                arc.Elements[101] = WallUid;
                ShowOutcome o = p.Run(Ask(Target("ARC.rvt", 101)));
                Has(o, "Revit did not zoom to them.");
                True(!arc.Selects[0].ContainsKey("zoom"), "not sent");
            });

            Add("show in revit: Revit not open and BIMRadar stopped are told apart", () =>
            {
                var p = new PanelHarness();
                Equal(ShowInRevit.NotOpenMessage, p.Run(Ask(Target("ARC.rvt", 1))).Message, "closed");
                p.RevitRunning = true;
                Equal(ShowInRevit.StoppedMessage, p.Run(Ask(Target("ARC.rvt", 1))).Message, "stopped");
                PanelRevit arc = p.Add(10, "ARC");
                arc.Session.Exists = false; // listed, but its pipe is gone
                Equal(ShowInRevit.StoppedMessage, p.Run(Ask(Target("ARC.rvt", 1))).Message, "no pipe");
            });

            Add("show in revit: a dialog in Revit, on connect, on the first question or on select", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "ARC");
                arc.Elements[101] = WallUid;
                arc.Session.BusyForConnect = true;
                Equal(ShowInRevit.BusyMessage, p.Run(Ask(Target("ARC.rvt", 101))).Message, "connect");
                arc.Session.BusyForConnect = false;
                arc.ProjectError = new RpcException(ErrorCodes.Busy, "busy");
                Equal(ShowInRevit.BusyMessage, p.Run(Ask(Target("ARC.rvt", 101))).Message, "project info");
                arc.ProjectError = null;
                arc.SelectError = new RpcException(ErrorCodes.Timeout, "slow");
                ShowOutcome o = p.Run(Ask(Target("ARC.rvt", 101)));
                Has(o, "Nothing was confirmed as selected.");
                Has(o, ShowInRevit.BusyMessage);
            });

            Add("show in revit: a model that is not open is named; one busy window does not stop the other", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "ARC"), other = p.Add(20, "STR");
                arc.Elements[101] = WallUid;
                other.ProjectError = new RpcException(ErrorCodes.Busy, "busy");
                other.Title = "STR";
                ShowOutcome o = p.Run(Ask(Target("ARC.rvt", 101), Target("MEP.nwc", 2), Target("MEP.nwc", 3)));
                Has(o, "Selected 1 of 3 elements");
                Has(o, "2 elements in 'MEP.nwc', which is not open in Revit.");
                Has(o, "One Revit window could not be asked.");
                Has(p.Run(Ask(Target("Combined.nwd", 5, null, "MEP.rvt"))), "1 element in 'MEP.rvt', which is not open");
                Has(p.Run(Ask(Target(null, 5))), "the source file is unknown");
            });

            Add("show in revit: no model open in Revit means the model is not open", () =>
            {
                var p = new PanelHarness();
                p.Add(10, "ARC").ProjectError = new RpcException(ErrorCodes.NoDocument, "No document is open in Revit.");
                ShowOutcome o = p.Run(Ask(Target("ARC.rvt", 101)));
                Has(o, "1 element in 'ARC.rvt', which is not open");
                True(!o.Message.Contains("could not be asked"), "no noise");
            });

            Add("show in revit: a linked model that is not open", () =>
            {
                var p = new PanelHarness();
                p.Add(10, "Host").Links.Add("Linked.rvt");
                Has(p.Run(Ask(Target("Linked.rvt", 5))), "1 element in 'Linked.rvt', which is linked into 'Host' but not open.");
            });

            Add("show in revit: the item's own Source File and the N1d name rules", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "Tower_me");
                arc.Elements[101] = WallUid;
                Has(p.Run(Ask(Target("Combined.nwd", 101, null, "Tower.rvt"))), "Selected 1 of 1 element ");
                Has(p.Run(Ask(Target("Tower_A.rvt", 101))), "not open in Revit");
            });

            Add("show in revit: a renamed file is found by UniqueId, never by Element ID", () =>
            {
                var p = new PanelHarness();
                PanelRevit arc = p.Add(10, "Renamed");
                arc.Elements[101] = WallUid;
                ShowOutcome o = p.Run(Ask(Target("ARC.rvt", 101, WallUid), Target("ARC.rvt", 101)));
                Has(o, "Selected 2 of 2");
                Has(o, "does not match the source file");
                Has(p.Run(Ask(Target("ARC.rvt", 101))), "not open in Revit");
                p.Add(20, "Copy").Elements[101] = WallUid;
                Has(p.Run(Ask(Target("ARC.rvt", 101, WallUid))), "not open in Revit");
            });

            Add("show in revit: the same model in two windows asks which one", () =>
            {
                var p = new PanelHarness();
                PanelRevit a = p.Add(10, "ARC"), b = p.Add(20, "ARC"), c = p.Add(30, "MEP"), d = p.Add(40, "MEP");
                foreach (PanelRevit r in new[] { a, b }) { r.Elements[101] = WallUid; }
                foreach (PanelRevit r in new[] { c, d }) { r.Elements[202] = PipeUid; }
                ShowRequest request = Ask(Target("ARC.rvt", 101), Target("MEP.rvt", 202));
                ShowOutcome o = p.Run(request);
                Equal("10,20", string.Join(",", o.Choices.Select(x => x.Pid)), "choices");
                Equal("ARC, Revit 2022 (process 20)", o.Choices[1].Label, "label");
                o = p.Run(request, 20);
                Equal("30,40", string.Join(",", o.Choices.Select(x => x.Pid)), "the other model is asked about too");
                Equal(0, a.Selects.Count + b.Selects.Count, "nothing selected before the answer");
                o = p.Run(request, 20, 30);
                Has(o, "Selected 2 of 2");
                True(a.Selects.Count == 0 && b.Selects.Count == 1 && c.Selects.Count == 1 && d.Selects.Count == 0, "the picked windows");
            });

            Add("show in revit: elements without ids and the limit are said plainly", () =>
            {
                var p = new PanelHarness();
                p.Add(10, "ARC").Elements[101] = WallUid;
                var request = Ask(Target("ARC.rvt", 101));
                request.Total = 250;
                request.NoId = 3;
                ShowOutcome o = p.Run(request);
                Has(o, "3 elements without a Revit element id.");
                Has(o, "Only the first 1 of 250 elements were looked for.");
                Has(p.Run(new ShowRequest { NoId = 2 }), "no Revit element id");
                Equal(0, p.H.Factory.Links.Count(l => !l.Disposed), "closed");
            });

            Add("client: a silent pipe is told apart from a closed one", () =>
            {
                True(new LinkClosedException("x", true).TimedOut, "timed out");
                True(!new LinkClosedException("x").TimedOut, "closed");
            });
        }
    }
}
