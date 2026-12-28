using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class Node
        {
            public string Name;
            public string Class;
            public Guid Guid;
            public Node Parent;
            public readonly List<Node> Kids = new List<Node>();
            public readonly List<PropertyRow> Rows = new List<PropertyRow>();

            public Node Add(string name, bool withGuid = true)
            {
                var child = new Node { Name = name, Parent = this, Guid = withGuid ? Guid.NewGuid() : Guid.Empty };
                Kids.Add(child);
                return child;
            }
        }

        private sealed class FakeModel : INavisModel<Node>
        {
            public readonly List<Node> RootList = new List<Node>();
            public List<Node> Selected = new List<Node>();
            public bool NativeSearch = true;
            public int ChildReads;

            public IEnumerable<Node> Roots { get { return RootList; } }
            public IEnumerable<Node> Children(Node item) { ChildReads++; return item.Kids; }
            public Node Parent(Node item) { return item.Parent; }
            public Guid InstanceGuid(Node item) { return item.Guid; }
            public bool Same(Node a, Node b) { return ReferenceEquals(a, b); }
            public IList<ModelEntry<Node>> Models
            {
                get { return RootList.Select(r => new ModelEntry<Node> { FileName = @"C:\j\" + r.Name + ".nwc", SourceFileName = @"C:\j\" + r.Name + ".rvt", Root = r }).ToList(); }
            }
            public string DisplayName(Node item) { return item.Name; }
            public string ClassName(Node item) { return item.Class ?? "Class"; }
            public IList<PropertyRow> Properties(Node item) { return item.Rows; }
            public IEnumerable<Node> FindHavingProperty(string category, string property)
            {
                return NativeSearch ? All(RootList).Where(n => n.Rows.Any(r => r.Category == category && r.Name == property)) : null;
            }
            public int SelectionCount { get { return Selected.Count; } }
            public IEnumerable<Node> Selection { get { return Selected; } }
            public void Select(IList<Node> items) { Selected = items.ToList(); }

            private static IEnumerable<Node> All(IEnumerable<Node> nodes)
            {
                return nodes.SelectMany(n => new[] { n }.Concat(All(n.Kids)));
            }
        }

        private const string WallUniqueId = "0f8fad5b-d9cb-469f-a165-70867728950e-0004d2a1";

        /// <summary>arch: Level 1 (Wall with geometry below, Door); mep: Pipe (no GUIDs).</summary>
        private static FakeModel SampleModel()
        {
            var m = new FakeModel();
            var arch = new Node { Name = "arch", Guid = Guid.NewGuid() };
            var level = arch.Add("Level 1");
            var wall = level.Add("Wall");
            wall.Rows.Add(new PropertyRow("Element", "Category", "Walls"));
            wall.Rows.Add(new PropertyRow("Element", "UniqueId", WallUniqueId));
            wall.Rows.Add(new PropertyRow("Element ID", "Value", "316065", true));
            wall.Add("Geometry", false);
            var door = level.Add("Door");
            door.Rows.Add(new PropertyRow("Element", "Category", "Doors"));
            door.Rows.Add(new PropertyRow("Element", "Width", "0.9", true));
            var mep = new Node { Name = "mep" };
            mep.Add("Pipe", false).Rows.Add(new PropertyRow("Element", "Category", "Pipes"));
            m.RootList.Add(arch);
            m.RootList.Add(mep);
            return m;
        }

        private static Dictionary<string, object> A(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) { d[(string)pairs[i]] = pairs[i + 1]; }
            return d;
        }

        private static List<Dictionary<string, object>> Rows(Dictionary<string, object> result, string key)
        {
            return ((List<object>)result[key]).Cast<Dictionary<string, object>>().ToList();
        }

        private static string Names(Dictionary<string, object> result)
        {
            return string.Join(",", Rows(result, "items").Select(i => (string)i["name"]));
        }

        private static ScanBudget Unlimited() { return new ScanBudget(int.MaxValue, long.MaxValue, () => 0); }

        private static void RegisterNavisworksRead()
        {
            Add("nw ids: GUID and path round trip, anything else is refused", () =>
            {
                var g = Guid.NewGuid();
                Equal(g, ItemId.Parse(" " + ItemId.FromGuid(g).ToUpperInvariant()).Guid, "guid");
                Equal("path:1/0/25", ItemId.FromPath(new[] { 1, 0, 25 }), "format");
                Equal("1,0,25", string.Join(",", ItemId.Parse("PATH:1/0/25").Path), "parse");
                foreach (string bad in new[] { null, "", "path:", "path:1//2", "path:-1", "path:a", "12345", Guid.Empty.ToString() })
                {
                    Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => ItemId.Parse(bad)).Code, "bad id " + bad);
                }
            });

            Add("nw tree: default depth lists the model roots; deeper is pre-order with ids and paths", () =>
            {
                var m = SampleModel();
                var top = ReadTools<Node>.SelectionTree(m, new PathCache(), A(), Unlimited());
                Equal("arch,mep", Names(top), "roots");
                Equal("path:1", Rows(top, "items")[1]["id"], "root without GUID gets a path id");
                var deep = ReadTools<Node>.SelectionTree(m, new PathCache(), A("depth", 10L), Unlimited());
                Equal("arch,Level 1,Wall,Geometry,Door,mep,Pipe", Names(deep), "pre-order");
                Equal("path:0/0/0/0", Rows(deep, "items")[3]["id"], "geometry path");
                Equal("path:1/0", Rows(deep, "items")[6]["pathId"], "path continues after climbing back");
                Equal(true, deep["complete"], "complete");
            });

            Add("nw tree: paging from an item, total counts all, limits are validated", () =>
            {
                var m = SampleModel();
                var r = ReadTools<Node>.SelectionTree(m, new PathCache(), A("item_id", "path:0/0", "depth", 2L, "limit", 1L, "offset", 2L), Unlimited());
                Equal("Door", Names(r), "third below Level 1");
                Equal(3, r["total"], "total");
                Equal(false, r["truncated"], "last page");
                Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => ReadTools<Node>.SelectionTree(m, new PathCache(), A("depth", 11L), Unlimited())).Code, "depth");
                Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => ReadTools<Node>.SelectionTree(m, new PathCache(), A("limit", 1001L), Unlimited())).Code, "limit");
            });

            Add("nw tree: an exhausted budget is reported, by item count and by time", () =>
            {
                var r = ReadTools<Node>.SelectionTree(SampleModel(), new PathCache(), A("depth", 10L), new ScanBudget(3, long.MaxValue, () => 0));
                Equal(false, r["complete"], "incomplete");
                Equal(3, r["total"], "only what was seen");
                long now = 0;
                var budget = new ScanBudget(100, 10, () => now);
                True(budget.Take(), "in time");
                now = 11;
                True(!budget.Take() && budget.Exhausted, "out of time");
            });

            Add("nw resolve: GUIDs are found by one walk, then from the cache; a stale cache entry is rechecked", () =>
            {
                var m = SampleModel();
                var level = m.RootList[0].Kids[0];
                var wall = level.Kids[0];
                var door = level.Kids[1];
                var cache = new PathCache();
                var locator = new ItemLocator<Node>(m, cache);
                var ids = new[] { door.Guid.ToString(), wall.Guid.ToString(), door.Guid.ToString() };
                Equal("Door,Wall,Door", string.Join(",", locator.Resolve(ids, Unlimited()).Select(f => f.Item.Name)), "order kept");
                var budget = Unlimited();
                locator.Resolve(ids, budget);
                Equal(0, budget.Used, "second time needs no walk");
                level.Kids.Reverse(); // model refreshed: cached positions now point at other items
                Equal("Wall", locator.Resolve(new[] { wall.Guid.ToString() }, Unlimited())[0].Item.Name, "found again");
            });

            Add("nw resolve: unknown ids and a too large model give different errors", () =>
            {
                var m = SampleModel();
                var locator = new ItemLocator<Node>(m, new PathCache());
                Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => locator.Resolve(new[] { Guid.NewGuid().ToString() }, Unlimited())).Code, "unknown");
                Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => locator.Resolve(new[] { "path:0/9" }, Unlimited())).Code, "bad path");
                Equal(ErrorCodes.ToolFailed, Throws<RpcException>(() => locator.Resolve(new[] { m.RootList[0].Kids[0].Guid.ToString() }, new ScanBudget(1, long.MaxValue, () => 0))).Code, "too large");
            });

            Add("nw revit ids: rules by category and property, ill-formed values are skipped", () =>
            {
                var id = new RevitIdentity();
                RevitIds.Find(new[]
                {
                    new PropertyRow("Item", "Id", "7"), new PropertyRow("Element", "Id", "200"),
                    new PropertyRow("element id", "VALUE", " 100 "), new PropertyRow("Revit", "UniqueId", "not-a-unique-id"),
                    new PropertyRow("Element ID", "UniqueId", WallUniqueId)
                }, id);
                Equal(100L, id.ElementId, "Element ID/Value wins over Element/Id");
                Equal(WallUniqueId, id.UniqueId, "unique id");
                Equal("Element ID/UniqueId", id.UniqueIdSource, "source");
                var none = new RevitIdentity();
                RevitIds.Find(new[] { new PropertyRow("Element ID", "Value", "abc"), new PropertyRow("Element", "Value", "5"), new PropertyRow("Revit", "Id", "-3") }, none);
                True(!none.ElementId.HasValue && none.UniqueId == null, "nothing");
            });

            Add("nw properties: grouped and paged; Revit ids come from the nearest ancestor", () =>
            {
                var m = SampleModel();
                var wall = m.RootList[0].Kids[0].Kids[0];
                var r = ReadTools<Node>.ItemProperties(m, new PathCache(), A("item_id", "path:0/0/0", "limit", 2L), Unlimited());
                Equal(3, r["total"], "properties");
                Equal(2, r["nextOffset"], "next page");
                Equal("Element", Rows(r, "categories")[0]["category"], "group");
                var revit = (Dictionary<string, object>)r["revit"];
                Equal(316065L, revit["elementId"], "element id found although not on this page");
                True(!revit.ContainsKey("foundOnAncestorId"), "own");
                var geo = ReadTools<Node>.ItemProperties(m, new PathCache(), A("item_id", "path:0/0/0/0"), Unlimited());
                var inherited = (Dictionary<string, object>)geo["revit"];
                Equal(WallUniqueId, inherited["uniqueId"], "inherited");
                Equal(wall.Guid.ToString(), inherited["foundOnAncestorId"], "from the wall");
                True(!ReadTools<Node>.ItemProperties(m, new PathCache(), A("item_id", "path:1/0"), Unlimited()).ContainsKey("revit"), "none");
            });

            Add("nw condition: equals, contains and exists; numbers compare as numbers only when stored so", () =>
            {
                var rows = new[] { new PropertyRow("C", "N", "0.9", true), new PropertyRow("C", "Mark", "007") };
                Func<string, SearchOp, string, bool> hit = (p, op, v) => new PropertyCondition("C", p, op, v).Matches(rows);
                True(hit("N", SearchOp.EqualTo, "0.90"), "numeric");
                True(!hit("Mark", SearchOp.EqualTo, "7"), "text stays text");
                True(hit("Mark", SearchOp.Contains, "07"), "contains");
                True(hit("Mark", SearchOp.Exists, null), "exists");
                True(!hit("mark", SearchOp.Exists, null), "names are exact");
                Throws<RpcException>(() => PropertyCondition.ParseOp("gt"));
            });

            Add("nw search: native and scan give the same items, paged with a total", () =>
            {
                foreach (bool native in new[] { true, false })
                {
                    var m = SampleModel();
                    m.NativeSearch = native;
                    var args = A("category", "Element", "property", "Category", "op", "contains", "value", "s", "limit", 2L);
                    var r = ReadTools<Node>.Search(m, new PathCache(), args, Unlimited());
                    Equal(native ? "search" : "scan", r["method"], "method");
                    Equal("Wall,Door", Names(r), "page");
                    Equal(3, r["total"], "total");
                    Equal("path:0/0/0", Rows(r, "items")[0]["pathId"], "path on results");
                    args["offset"] = 2L;
                    Equal("path:1/0", Rows(ReadTools<Node>.Search(m, new PathCache(), args, Unlimited()), "items")[0]["id"], "no GUID");
                }
                var one = ReadTools<Node>.Search(SampleModel(), new PathCache(), A("category", "Element", "property", "Width", "op", "equals", "value", 0.9d), Unlimited());
                Equal("Door", Names(one), "number argument");
                Equal(ErrorCodes.InvalidParams, Throws<RpcException>(() => ReadTools<Node>.Search(SampleModel(), new PathCache(), A("category", "Element", "property", "Width", "op", "equals"), Unlimited())).Code, "value required");
            });

            Add("nw selection: select by id, read back paged, a bad id changes nothing, empty clears", () =>
            {
                var m = SampleModel();
                var cache = new PathCache();
                var set = ReadTools<Node>.SelectItems(m, cache, A("item_ids", new List<object> { "path:0/0/1", "path:1/0" }), Unlimited());
                Equal(2, set["selected"], "selected");
                var page = ReadTools<Node>.CurrentSelection(m, cache, A("offset", 1L));
                Equal("Pipe", Names(page), "second");
                Equal(2, page["total"], "total");
                Throws<RpcException>(() => ReadTools<Node>.SelectItems(m, cache, A("item_ids", new List<object> { "path:0", "path:5" }), Unlimited()));
                Equal(2, m.SelectionCount, "unchanged");
                Equal(0, ReadTools<Node>.SelectItems(m, cache, A("item_ids", new List<object>()), Unlimited())["selected"], "cleared");
                Throws<RpcException>(() => ReadTools<Node>.SelectItems(m, cache, A(), Unlimited()));
                Throws<RpcException>(() => ReadTools<Node>.SelectItems(m, cache, A("item_ids", Enumerable.Repeat((object)"path:0", 501).ToList()), Unlimited()));
            });

            Add("nw models: file and source names with the root ids", () =>
            {
                var r = ReadTools<Node>.ListModels(SampleModel(), new PathCache(), A());
                var models = Rows(r, "models");
                Equal("arch.nwc", models[0]["fileName"], "file");
                Equal("arch.rvt", models[0]["sourceFileName"], "source");
                Equal("path:1", models[1]["rootItemId"], "root id");
                Equal(2, r["total"], "total");
            });
        }
    }
}
