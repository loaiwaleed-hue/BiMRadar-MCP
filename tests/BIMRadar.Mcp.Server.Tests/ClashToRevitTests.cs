using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private const string WallUid = "11111111-2222-3333-4444-555555555555-000000aa";
        private const string PipeUid = "99999999-2222-3333-4444-555555555555-000000bb";

        private static Dictionary<string, object> D(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) { d[(string)pairs[i]] = pairs[i + 1]; }
            return d;
        }

        private static List<object> List(params object[] items) { return items.ToList(); }

        /// <summary>A scripted Navisworks: two clash tools and the model list.</summary>
        private sealed class FakeClashes
        {
            public readonly List<Dictionary<string, object>> Models = new List<Dictionary<string, object>>();
            public readonly List<Dictionary<string, object>> Results = new List<Dictionary<string, object>>();
            public readonly Dictionary<string, string> ItemSourceFile = new Dictionary<string, string>();
            public int PageSize = 500;

            public void Model(string sourcePath, string path = null)
            {
                Models.Add(D("index", (long)Models.Count, "sourcePath", sourcePath, "path", path ?? sourcePath));
            }

            public static Dictionary<string, object> Item(int model, long? elementId, string uniqueId = null, string id = "item")
            {
                var item = D("id", id, "pathId", "path:" + model + "/0/1", "name", "Item " + elementId);
                if (elementId.HasValue || uniqueId != null)
                {
                    var revit = new Dictionary<string, object>();
                    if (elementId.HasValue) { revit["elementId"] = elementId.Value; }
                    if (uniqueId != null) { revit["uniqueId"] = uniqueId; }
                    item["revit"] = revit;
                }
                return item;
            }

            public void Clash(string id, Dictionary<string, object> item1, Dictionary<string, object> item2)
            {
                Results.Add(D("id", id, "name", "Clash " + id, "status", "New", "item1", item1, "item2", item2));
            }

            public object Handle(string tool, Dictionary<string, object> args)
            {
                if (tool == "list_models") { return D("models", Models.Cast<object>().ToList()); }
                if (tool == "get_item_properties")
                {
                    string source;
                    ItemSourceFile.TryGetValue((string)args["item_id"], out source);
                    return D("categories", List(D("category", "Item", "properties", List(D("name", "Source File", "value", source ?? "")))));
                }
                // Like an older plugin: result_ids is ignored and the test is paged.
                int offset = (int)(long)args["offset"];
                var page = Results.Skip(offset).Take(PageSize).Cast<object>().ToList();
                var d = D("testId", "t1", "test", "Walls vs Pipes", "results", page);
                if (offset + page.Count < Results.Count) { d["nextOffset"] = (long)(offset + page.Count); }
                return d;
            }
        }

        /// <summary>A scripted Revit session with one active document.</summary>
        private sealed class FakeDoc
        {
            public string Title;
            public string Path;
            public readonly Dictionary<long, string> Elements = new Dictionary<long, string>(); // id -> uniqueId
            public readonly List<string> Links = new List<string>();
            public readonly List<KeyValuePair<string, Dictionary<string, object>>> Calls = new List<KeyValuePair<string, Dictionary<string, object>>>();
            public readonly List<string> ViewNames = new List<string>();
            public string FailTool;
            public FakeRevit Session;

            public Dictionary<string, object> Last(string tool) { return Calls.Last(c => c.Key == tool).Value; }
            public int Count(string tool) { return Calls.Count(c => c.Key == tool); }

            public object Handle(string tool, Dictionary<string, object> args)
            {
                Calls.Add(new KeyValuePair<string, Dictionary<string, object>>(tool, args));
                if (tool == FailTool) { throw new RpcException(ErrorCodes.Disabled, tool + " is disabled."); }
                switch (tool)
                {
                    case "get_project_info": return D("title", Title, "path", Path);
                    case "query_elements":
                        return D("elements", Links.Select(l => (object)D("label", "RVT Links: " + l + " : 1 : location <Not Shared>")).ToList());
                    case "get_element":
                        object wanted = args["element"];
                        foreach (var e in Elements)
                        {
                            if (wanted is long ? (long)wanted == e.Key : (string)wanted == e.Value)
                            {
                                return D("id", e.Key, "uniqueId", e.Value, "isType", false, "category", "Walls", "name", "Basic Wall");
                            }
                        }
                        throw new RpcException(ErrorCodes.ToolFailed, "Element " + wanted + " was not found in the active document (wrong ID, deleted, or another document).");
                    case "create_3d_view":
                        bool taken = ViewNames.Contains((string)args["name"]);
                        return D("items", List(taken ? D("error", "A view named 'x' already exists.") : D()), "dryRun", args["dry_run"]);
                    default: return D("ok", true);
                }
            }
        }

        private static readonly string[] RevitClashTools =
            { "get_project_info", "get_element", "query_elements", "select_elements", "create_3d_view", "override_color", "batch" };

        private static FakeClashes AddClashes(Harness h, int pid = 900)
        {
            var clashes = new FakeClashes();
            var session = h.AddNavisworks(pid);
            session.ToolNames = new List<string> { "get_clash_results", "list_models", "get_item_properties" };
            session.Handler = clashes.Handle;
            return clashes;
        }

        private static FakeDoc AddDoc(Harness h, int pid, string title, string path = null)
        {
            var doc = new FakeDoc { Title = title, Path = path ?? "C:\\work\\" + title + ".rvt" };
            doc.Session = h.AddRevit(pid, title, RevitClashTools);
            doc.Session.Handler = doc.Handle;
            return doc;
        }

        private static Dictionary<string, object> ClashCall(Harness h, params object[] extra)
        {
            var args = D("test", "Walls vs Pipes", "result_ids", List("c1"));
            for (int i = 0; i < extra.Length; i += 2) { args[(string)extra[i]] = extra[i + 1]; }
            return h.Call("clash_to_revit", args)[0];
        }

        private static Dictionary<string, object> SideOf(Dictionary<string, object> response, int clash, string side)
        {
            return Obj(Obj(((List<object>)Structured(response)["clashes"])[clash])[side]);
        }

        /// <summary>Wall (item1) in ARC, pipe (item2) in MEP, both open.</summary>
        private static Harness TwoModels(out FakeDoc arc, out FakeDoc mep, out FakeClashes clashes)
        {
            var h = new Harness();
            clashes = AddClashes(h);
            clashes.Model("D:\\export\\ARC.rvt", "D:\\export\\ARC.nwc");
            clashes.Model("D:\\export\\MEP.rvt", "D:\\export\\MEP.nwc");
            clashes.Clash("c1", FakeClashes.Item(0, 101), FakeClashes.Item(1, 202, PipeUid));
            arc = AddDoc(h, 10, "ARC_detached");
            arc.Elements[101] = WallUid;
            mep = AddDoc(h, 20, "MEP");
            mep.Elements[202] = PipeUid;
            return h;
        }

        private static void RegisterClashToRevit()
        {
            Add("names: extensions, detached, view suffix and local copy", () =>
            {
                Equal(DocumentNames.SameName, DocumentNames.Match("C:\\a\\Model.nwc", "Model", null, "me"), "nwc");
                Equal(DocumentNames.SameName, DocumentNames.Match("Model.rvt", "model.RVT", null, "me"), "rvt and case");
                Equal(DocumentNames.SameAfterCleanup, DocumentNames.Match("Model.rvt", "Model_detached", null, "me"), "detached title");
                Equal(DocumentNames.SameAfterCleanup, DocumentNames.Match("Model_detached.nwc", "Model", null, "me"), "detached source");
                Equal(DocumentNames.SameAfterCleanup, DocumentNames.Match("Model - 3D View - Navis.nwc", "Model", null, "me"), "view suffix");
                Equal(DocumentNames.SameAfterCleanup, DocumentNames.Match("Model.rvt", "Model_me", null, "me"), "local copy");
                Equal(DocumentNames.SamePath, DocumentNames.Match("C:/a/Model.rvt", "Model", "c:\\a\\model.rvt", "me"), "path");
                Equal(DocumentNames.NoMatch, DocumentNames.Match("Tower.rvt", "Tower_A", null, "me"), "other suffix");
                Equal(DocumentNames.NoMatch, DocumentNames.Match("Hospital - Block A.nwc", "Hospital", null, "me"), "other dash");
                Equal(DocumentNames.NoMatch, DocumentNames.Match("Model - 3D View.rvt", "Model", null, "me"), "view suffix only on exports");
                True(DocumentNames.LooksSimilar("Tower.rvt", "Tower_jdoe"), "similar");
                True(!DocumentNames.LooksSimilar("Tower.rvt", "Towers"), "not similar");
                Equal("Arch.rvt", DocumentNames.LinkFileName("RVT Links: Arch.rvt : 2 : location <Not Shared>"), "link");
                Equal("Arch.rvt", DocumentNames.LinkFileName("Arch.rvt : 2 : location A"), "link without category");
                Equal("BIMRadar Clash - a_b +3", DocumentNames.ViewName(new[] { "a:b", "c", "d", "e" }), "view name");
            });

            Add("clash_to_revit: listed as a server tool", () =>
            {
                True(Harness.ToolNames(new Harness().Send("tools/list")[0]).Contains("clash_to_revit"), "listed");
            });

            Add("clash_to_revit find: both sides, in two sessions, attachment unchanged", () =>
            {
                FakeDoc arc, mep; FakeClashes clashes;
                Harness h = TwoModels(out arc, out mep, out clashes);
                h.Call("attach_session", Args("pid", 20L));
                var r = ClashCall(h);
                True(!Harness.IsError(r), Harness.Text(r));
                var wall = SideOf(r, 0, "item1");
                Equal("found", wall["status"], "wall");
                Equal("ARC_detached", wall["revitDocument"], "doc");
                Equal("elementId", wall["matchedBy"], "by");
                Equal("Walls: Basic Wall", wall["label"], "label");
                Equal(WallUid, wall["uniqueId"], "uid");
                var pipe = SideOf(r, 0, "item2");
                Equal("uniqueId", pipe["matchedBy"], "by uid");
                Equal(20L, pipe["revitPid"], "pid");
                Equal(20, h.Client.Attached.Pid, "attachment kept");
                Equal(0, arc.Count("select_elements") + arc.Count("batch") + arc.Count("create_3d_view"), "find changes nothing");
                True(h.Factory.Links.Count(l => l.Disposed) >= 1, "temporary connection closed");
            });

            Add("clash_to_revit: statuses document_not_open, linked_model_not_open and not_found", () =>
            {
                var h = new Harness();
                var clashes = AddClashes(h);
                clashes.Model("D:\\x\\Host.rvt");
                clashes.Model("D:\\x\\Linked.rvt");
                clashes.Model("D:\\x\\Other.rvt");
                clashes.Clash("c1", FakeClashes.Item(1, 5), FakeClashes.Item(2, 6));
                clashes.Clash("c2", FakeClashes.Item(0, 7), FakeClashes.Item(0, null));
                var host = AddDoc(h, 10, "Host");
                host.Links.Add("Linked.rvt");
                var r = ClashCall(h, "result_ids", List("c1", "c2"));
                Equal("linked_model_not_open", SideOf(r, 0, "item1")["status"], "link");
                Equal("Host", SideOf(r, 0, "item1")["revitDocument"], "host");
                Equal("document_not_open", SideOf(r, 0, "item2")["status"], "closed");
                Equal("not_found", SideOf(r, 1, "item1")["status"], "deleted");
                True(((string)SideOf(r, 1, "item1")["reason"]).Contains("Linked.rvt"), "link hint");
                Equal("not_found", SideOf(r, 1, "item2")["status"], "no ids");
                Equal(2L, Obj(Structured(r)["summary"])["not_found"], "summary");
            });

            Add("clash_to_revit: no element id fallback in a document that does not match; a UniqueId hit is flagged", () =>
            {
                var h = new Harness();
                var clashes = AddClashes(h);
                clashes.Model("Tower.rvt");
                clashes.Clash("c1", FakeClashes.Item(0, 101), FakeClashes.Item(0, 202, PipeUid));
                var doc = AddDoc(h, 10, "Tower_A");
                doc.Elements[101] = WallUid;
                doc.Elements[202] = PipeUid;
                var r = ClashCall(h);
                Equal("document_not_open", SideOf(r, 0, "item1")["status"], "element id not trusted");
                True(((string)SideOf(r, 0, "item1")["reason"]).Contains("document_map"), "hint");
                Equal("found", SideOf(r, 0, "item2")["status"], "uid");
                Equal(false, SideOf(r, 0, "item2")["documentMatched"], "flag");

                var mapped = ClashCall(h, "document_map", D("Tower.rvt", "Tower_A"));
                Equal("found", SideOf(mapped, 0, "item1")["status"], "mapped");
                Equal(true, SideOf(mapped, 0, "item2")["documentMatched"], "mapped uid");
            });

            Add("clash_to_revit: the item's Source File property is used when the model file does not match", () =>
            {
                var h = new Harness();
                var clashes = AddClashes(h);
                clashes.Model("D:\\x\\Federated.nwd");
                clashes.Clash("c1", FakeClashes.Item(0, 101, null, "a"), FakeClashes.Item(0, 101, null, "a"));
                clashes.ItemSourceFile["a"] = "C:\\proj\\ARC.rvt";
                AddDoc(h, 10, "ARC").Elements[101] = WallUid;
                var r = ClashCall(h);
                Equal("found", SideOf(r, 0, "item1")["status"], "found");
                Equal("found", SideOf(r, 0, "item2")["status"], "found");
            });

            Add("clash_to_revit: pages an older plugin, keeps the order asked, refuses unknown ids and more than 50", () =>
            {
                FakeDoc arc, mep; FakeClashes clashes;
                Harness h = TwoModels(out arc, out mep, out clashes);
                clashes.Clash("c2", FakeClashes.Item(0, 101), null);
                clashes.PageSize = 1;
                var r = ClashCall(h, "result_ids", List("c2", "c1"));
                Equal("c2", Obj(((List<object>)Structured(r)["clashes"])[0])["id"], "order");
                Equal("not_found", SideOf(r, 0, "item2")["status"], "no item");
                True(Harness.Text(ClashCall(h, "result_ids", List("nope"))).Contains("nope"), "unknown");
                var many = Enumerable.Range(0, 51).Select(i => (object)("r" + i)).ToList();
                True(Harness.Text(ClashCall(h, "result_ids", many)).Contains("at most 50"), "limit");
                True(Harness.IsError(ClashCall(h, "action", "delete")), "action");
                True(Harness.IsError(ClashCall(h, "dry_run", "false")), "dry_run type");
            });

            Add("clash_to_revit select: applies with UniqueIds unless dry_run is true", () =>
            {
                FakeDoc arc, mep; FakeClashes clashes;
                Harness h = TwoModels(out arc, out mep, out clashes);
                ClashCall(h, "action", "select", "dry_run", true);
                Equal(0, arc.Count("select_elements"), "held back");
                var r = ClashCall(h, "action", "select");
                Equal(WallUid, ((List<object>)arc.Last("select_elements")["elements"]).Single(), "arc");
                Equal(PipeUid, ((List<object>)mep.Last("select_elements")["elements"]).Single(), "mep");
                Equal(2, ((List<object>)Structured(r)["actions"]).Count, "two documents");
            });

            Add("clash_to_revit color: preview by default; red and yellow in one batch", () =>
            {
                var h = new Harness();
                var clashes = AddClashes(h);
                clashes.Model("ARC.rvt");
                clashes.Clash("c1", FakeClashes.Item(0, 101), FakeClashes.Item(0, 202));
                clashes.Clash("c2", FakeClashes.Item(0, 101), FakeClashes.Item(0, 101));
                var doc = AddDoc(h, 10, "ARC");
                doc.Elements[101] = WallUid;
                doc.Elements[202] = PipeUid;
                ClashCall(h, "action", "color", "result_ids", List("c1", "c2"));
                Equal(true, doc.Last("batch")["dry_run"], "preview");
                ClashCall(h, "action", "color", "result_ids", List("c1", "c2"), "dry_run", false);
                Equal(false, doc.Last("batch")["dry_run"], "apply");
                var calls = ((List<object>)doc.Last("batch")["calls"]).Select(c => Obj(Obj(c)["arguments"])).ToList();
                Equal("#E60000", calls[0]["color"], "red");
                Equal(WallUid, ((List<object>)calls[0]["elements"]).Single(), "wall once, red");
                Equal("#FFD600", calls[1]["color"], "yellow");
                Equal(PipeUid, ((List<object>)calls[1]["elements"]).Single(), "pipe");
                Equal(4, doc.Count("get_element"), "each element looked up once per call (two calls)");
            });

            Add("clash_to_revit show_3d: previews, avoids a taken name, applies once per call", () =>
            {
                FakeDoc arc, mep; FakeClashes clashes;
                Harness h = TwoModels(out arc, out mep, out clashes);
                arc.ViewNames.Add("BIMRadar Clash - Clash c1");
                ClashCall(h, "action", "show_3d");
                True(arc.Calls.Where(c => c.Key == "create_3d_view").All(c => (bool)c.Value["dry_run"]), "preview only");
                ClashCall(h, "action", "show_3d", "dry_run", false);
                var applied = arc.Calls.Where(c => c.Key == "create_3d_view" && !(bool)c.Value["dry_run"]).ToList();
                Equal(1, applied.Count, "one apply");
                Equal("BIMRadar Clash - Clash c1 (2)", applied[0].Value["name"], "name");
                Equal(WallUid, ((List<object>)applied[0].Value["section_box_elements"]).Single(), "box");
                Equal("BIMRadar Clash - Clash c1", mep.Last("create_3d_view")["name"], "other doc");
            });

            Add("clash_to_revit: a refused Revit change is reported per document and marks the call failed", () =>
            {
                FakeDoc arc, mep; FakeClashes clashes;
                Harness h = TwoModels(out arc, out mep, out clashes);
                arc.FailTool = "batch";
                var r = ClashCall(h, "action", "color", "dry_run", false);
                True(Harness.IsError(r), "failed");
                var actions = ((List<object>)Structured(r)["actions"]).Select(Obj).ToList();
                True(actions.Any(a => a.ContainsKey("error")) && actions.Any(a => a.ContainsKey("result")), "per document");
            });

            Add("clash_to_revit: no Revit session, a busy session, and Navisworks without clash tools", () =>
            {
                var h = new Harness();
                var clashes = AddClashes(h);
                clashes.Model("ARC.rvt");
                clashes.Clash("c1", FakeClashes.Item(0, 101), FakeClashes.Item(0, 101));
                Equal("document_not_open", SideOf(ClashCall(h), 0, "item1")["status"], "none");

                var doc = AddDoc(h, 10, "ARC");
                doc.Session.BusyForConnect = true;
                var busy = ClashCall(h);
                Equal("error", SideOf(busy, 0, "item1")["status"], "busy");

                var h2 = new Harness();
                h2.AddNavisworks(20).ToolsNote = "clash tools need Manage";
                True(Harness.Text(ClashCall(h2)).Contains("clash tools need Manage"), "simulate");
            });
        }
    }
}
