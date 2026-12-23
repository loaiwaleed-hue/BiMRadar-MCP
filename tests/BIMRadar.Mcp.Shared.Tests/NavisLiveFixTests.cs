using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        // Stand-ins for the two possible shapes of Comment.CreationDate, and for a hidden base property.
        private sealed class PlainDateComment { public string Body { get { return "b"; } } public DateTime CreationDate { get { return new DateTime(2026, 1, 2); } } }
        private sealed class NullableDateComment { public DateTime? CreationDate { get; set; } }
        private class BaseNamed { public object Body { get { return "base"; } } }
        private sealed class HidingNamed : BaseNamed { public new string Body { get { return "derived"; } } }
        private sealed class ThrowingComment { public string Body { get { throw new MissingMethodException("get_Body"); } } }

        private const string ElementUniqueId = "232b8f66-e673-40e0-8a74-34d25d485807-00532459";
        private const string TypeUniqueId = "9a1b2c3d-e673-40e0-8a74-34d25d485807-00000111";

        private sealed class NoCommentsStore : IClashStore<Node>
        {
            private readonly FakeClashStore _inner;
            internal NoCommentsStore(FakeClashStore inner) { _inner = inner; }
            public string Units { get { return _inner.Units; } }
            public IList<ClashTestEntry> Tests() { return _inner.Tests(); }
            public IEnumerable<ClashResultEntry> Results(ClashTestEntry t) { return _inner.Results(t); }
            public ClashDetails<Node> Details(ClashResultEntry r) { return _inner.Details(r); }
            public IList<ClashComment> Comments(ClashResultEntry r) { throw new CommentsUnavailableException("Comments could not be read"); }
            public string GridName(ClashResultEntry r) { return null; }
            public void RunTest(ClashTestEntry test) { }
            public void SetStatus(ClashResultEntry r, string s) { }
            public void Assign(ClashResultEntry r, string s) { }
            public void AddComment(ClashResultEntry r, string s) { }
            public void MoveIntoGroup(ClashTestEntry t, string g, IList<ClashResultEntry> r) { }
        }

        /// <summary>A wall with two layers and a floor, as a real export nests them: ids on the element, pieces below.</summary>
        private static FakeClashStore LayeredClashes(out FakeModel model)
        {
            model = new FakeModel();
            var file = new Node { Name = "arch", Guid = Guid.NewGuid() };
            model.RootList.Add(file);
            var level = file.Add("Level 2");
            level.Rows.Add(new PropertyRow("Level", "Name", "Level 2"));
            Node wall = Element(level, "Basic Wall", "Walls", "101");
            Node floor = Element(level, "Floor 200", "Floors", "202");
            Node coreA = wall.Add("Concrete", false), coreB = wall.Add("Plaster");
            var store = new FakeClashStore { Units = "Meters" };
            ClashTestEntry test = store.Test("t1", "Walls vs Floors");
            Pair(store, test, "r1", coreA, floor, -0.010);
            Pair(store, test, "r2", coreB, floor, -0.030, "Active");
            Pair(store, test, "r3", floor, coreB, -0.005);
            Pair(store, test, "r4", wall.Add("Brick"), Element(level, "Floor 300", "Floors", "303"), -0.200);
            return store;
        }

        private static Node Element(Node parent, string name, string category, string elementId)
        {
            Node n = parent.Add(name);
            n.Rows.Add(new PropertyRow("Element", "Category", category));
            n.Rows.Add(new PropertyRow("Element ID", "Value", elementId, true));
            return n;
        }

        private static void Pair(FakeClashStore store, ClashTestEntry test, string id, Node a, Node b, double distance, string status = "New")
        {
            FakeClash c = store.Add(test, id, status);
            c.Details = new ClashDetails<Node> { Distance = distance, Item1 = a, Item2 = b };
        }

        private static void RegisterNavisworksLiveFixes()
        {
            Add("live: a date property is read whether it is DateTime or DateTime?", () =>
            {
                object v;
                string problem;
                True(LooseMember.TryRead(new PlainDateComment(), "CreationDate", out v, out problem), "plain");
                Equal(new DateTime(2026, 1, 2), LooseMember.AsDate(v).Value, "plain value");
                True(LooseMember.TryRead(new NullableDateComment { CreationDate = new DateTime(2026, 3, 4) }, "CreationDate", out v, out problem), "nullable");
                Equal(new DateTime(2026, 3, 4), LooseMember.AsDate(v).Value, "nullable value");
                True(LooseMember.TryRead(new NullableDateComment(), "CreationDate", out v, out problem) && LooseMember.AsDate(v) == null, "null");
                True(LooseMember.TryRead(new HidingNamed(), "Body", out v, out problem), "hidden base property");
                Equal("derived", v, "most derived wins");
                True(!LooseMember.TryRead(new PlainDateComment(), "Author", out v, out problem) && problem.Contains("Author"), "missing");
                True(!LooseMember.TryRead(new ThrowingComment(), "Body", out v, out problem) && problem.Contains("MissingMethodException"), "throwing");
                var once = new OnceOnly();
                True(once.First("a") && !once.First("a") && once.First("b"), "logged once");
            });

            Add("live: unreadable comments are reported, never shown as none", () =>
            {
                FakeModel m;
                var store = new NoCommentsStore(SampleClashes(out m));
                var r = Dicts(ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1"), Unlimited()), "results")[0];
                True(!r.ContainsKey("comments"), "no empty list");
                True(((string)r["commentsError"]).Contains("could not be read"), "error");
                var op = new CommentClashOp<Node>();
                var plan = op.BuildPlan(store, CA("result_ids", L("r1"), "comment", "x"));
                Equal("comments cannot be read", plan.Items[0].Before, "preview says so");
            });

            Add("live: unknown arguments are refused for every tool schema, also inside conditions", () =>
            {
                RpcException ex = Throws<RpcException>(() => ArgumentCheck.Check(ReadSchemas.ItemProperties(), A("item_id", "x", "category", "Element")));
                Equal(ErrorCodes.InvalidParams, ex.Code, "code");
                Equal("Unknown argument 'category'. Expected: item_id, categories, limit, offset.", ex.Message, "message");
                ArgumentCheck.Check(ReadSchemas.ItemProperties(), A("item_id", "x", "categories", L("Element"), "limit", 5L));
                ex = Throws<RpcException>(() => ArgumentCheck.Check(SetSchemas.CreateSearch(), A("name", "n", "conditions", L(A("category", "c", "prop", "p")))));
                True(ex.Message.StartsWith("Unknown argument 'conditions[0].prop'. Expected: category, property, op, value"), ex.Message);
                ArgumentCheck.Check(SetSchemas.CreateSearch(), A("name", "n", "or_groups", L(L(A("category", "c", "property", "p", "op", "exists")))));
                Throws<RpcException>(() => ArgumentCheck.Check(SetSchemas.CreateSearch(), A("name", "n", "or_groups", L(L(A("nope", 1L))))));
                Throws<RpcException>(() => ArgumentCheck.Check(ClashSchemas.Between(), A("name", "n", "a", L(A("vaule", 1L)), "b", "set")));
                Throws<RpcException>(() => ArgumentCheck.Check(ClashSchemas.Between(), A("name", "n", "a", "set", "b", L(L(A("vaule", 1L))))));
                ArgumentCheck.Check(ClashSchemas.Between(), A("name", "n", "a", "set", "b", "set", "results", 3L, "group_by_element", true, "folder", "f", "dry_run", false));
                ArgumentCheck.Check(ClashSchemas.CreateTest(), A("name", "n", "selection_a", L("path:0"), "selection_b", "s", "run", true));
                Throws<RpcException>(() => ArgumentCheck.Check(ClashSchemas.ListTests(), A("test", "x")));
                ArgumentCheck.Check(ReadSchemas.CurrentSelection(), null);
            });

            Add("live: get_item_properties categories filter pages the filtered list and keeps the revit ids", () =>
            {
                FakeModel m = SampleModel();
                Node wall = m.RootList[0].Kids[0].Kids[0];
                wall.Rows.Add(new PropertyRow("Dimensions", "Length", "5"));
                wall.Rows.Add(new PropertyRow("Dimensions", "Area", "9"));
                var r = ReadTools<Node>.ItemProperties(m, new PathCache(), A("item_id", wall.Guid.ToString("D"), "categories", L("dimensions"), "limit", 1L), Unlimited());
                Equal(2, r["total"], "filtered total");
                Equal(1, r["returned"], "paged");
                Equal("Dimensions", Rows(r, "categories").Single()["category"], "only it");
                Equal(316065L, ((Dictionary<string, object>)r["revit"])["elementId"], "ids regardless");
                Throws<RpcException>(() => ReadTools<Node>.ItemProperties(m, new PathCache(), A("item_id", "path:0", "categories", L()), Unlimited()));
            });

            Add("live: UniqueId comes from Element Properties; a type's UniqueId is never used", () =>
            {
                var both = new RevitIdentity();
                RevitIds.Find(new[] { new PropertyRow("WallType", "UniqueId", TypeUniqueId), new PropertyRow("Element Properties", "UniqueId", ElementUniqueId) }, both);
                Equal(ElementUniqueId, both.UniqueId, "element's");
                Equal("Element Properties/UniqueId", both.UniqueIdSource, "source");
                var typeOnly = new RevitIdentity();
                RevitIds.Find(new[] { new PropertyRow("WallType", "UniqueId", TypeUniqueId) }, typeOnly);
                True(typeOnly.UniqueId == null, "type's is ignored");
            });

            Add("live: group_by_element collapses layers into element pairs, deepest first", () =>
            {
                FakeModel m;
                FakeClashStore store = LayeredClashes(out m);
                var r = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group_by_element", true), Unlimited());
                Equal(4, r["resultTotal"], "raw");
                Equal(2, r["pairTotal"], "pairs");
                var pairs = Rows(r, "pairs");
                Equal("r4", ((List<object>)pairs[0]["resultIds"]).Single(), "deepest first");
                Equal(3, pairs[1]["resultCount"], "layers and swapped order merged");
                Equal(-30.0, pairs[1]["distanceMm"], "deepest of the pair");
                Equal("Level 2", pairs[1]["level"], "level");
                var wall = (Dictionary<string, object>)pairs[1]["item1"];
                Equal("Basic Wall", wall["name"], "element, not layer");
                Equal("Walls", wall["category"], "category");
                Equal(101L, wall["elementId"], "id");
                Equal("arch.rvt", wall["sourceFile"], "file");
                var statuses = (Dictionary<string, object>)pairs[1]["statuses"];
                Equal(2, statuses["New"], "new");
                Equal(1, statuses["Active"], "active");
                var page = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group_by_element", true, "limit", 1L, "offset", 1L), Unlimited());
                Equal(1, Rows(page, "pairs").Count, "paged by pair");
                var cut = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group_by_element", true), new ScanBudget(2, long.MaxValue, () => 0));
                Equal(false, cut["complete"], "cut short is said");
                Equal(2, cut["resultsExamined"], "examined");
                Throws<RpcException>(() => ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group_by_element", "yes"), Unlimited()));
            });

            Add("live: element pairs keep the same element id in two files apart, and use the item without ids", () =>
            {
                var m = new FakeModel();
                var store = new FakeClashStore { Units = "Meters" };
                ClashTestEntry test = store.Test("t1", "T");
                var other = new Node { Name = "other", Guid = Guid.NewGuid() };
                Node plain = other.Add("Mesh"), plain2 = other.Add("Mesh 2");
                var a = new Node { Name = "a", Guid = Guid.NewGuid() };
                var b = new Node { Name = "b", Guid = Guid.NewGuid() };
                m.RootList.Add(a); m.RootList.Add(b); m.RootList.Add(other);
                Pair(store, test, "r1", Element(a, "W", "Walls", "7"), plain, -1);
                Pair(store, test, "r2", Element(b, "W", "Walls", "7"), plain, -1);
                Pair(store, test, "r3", a.Kids[0], plain2, -1);
                var r = ClashQueries<Node>.GetResults(store, m, new PathCache(), CA("test", "t1", "group_by_element", true), Unlimited());
                Equal(3, r["pairTotal"], "nothing merged");
            });

            Add("live: clash_between group_by_element returns pairs and keeps raw ids", () =>
            {
                FakeModel m = SampleModel();
                var sets = new FakeSets();
                var store = new FakeTestStore { ResultsPerRun = 7 };
                var done = RunTestOp(store, Between(sets, m), A("name", "G", "a", L(Cond("Category", "equals", "A")), "b", L(Cond("Category", "equals", "B")),
                    "results", 5L, "group_by_element", true, "dry_run", false));
                Equal(7, done["resultCount"], "raw");
                Equal(5, ((List<object>)done["resultIds"]).Count, "ids as before");
                Equal(5, ((List<object>)done["pairs"]).Count, "pairs (no items here, so one per result, capped)");
                Equal(7, done["pairCount"], "pair count");
                True(!done.ContainsKey("results"), "no raw rows");
            });
        }
    }
}
