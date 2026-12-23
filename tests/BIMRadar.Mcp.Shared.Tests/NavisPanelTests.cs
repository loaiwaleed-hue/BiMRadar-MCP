using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class ToggleTarget
        {
            public bool Visible { get; set; }
            public string Last;
            public void Paint(IEnumerable<string> items, double amount) { Last = string.Join(",", items) + " " + amount; }
            public void Paint(string nothing) { Last = "one"; }
            public void Fail() { throw new InvalidOperationException("no"); }
        }

        private static PanelSide<Node> PSide(string key, string name, string category, string system = null, string level = null, long id = 0)
        {
            return new PanelSide<Node>
            {
                Element = new ElementInfo<Node>
                {
                    Key = key, Name = name, Category = category, SourceFile = "mep.rvt",
                    Revit = id == 0 ? null : new RevitIdentity { ElementId = id }
                },
                SystemName = system, Level = level
            };
        }

        private static PanelClash<Node> PClash(string id, PanelSide<Node> a, PanelSide<Node> b, double? depth, string status = "New", string who = null)
        {
            return new PanelClash<Node> { Id = id, First = a, Second = b, DepthMm = depth, Status = status, AssignedTo = who };
        }

        private static List<PanelClash<Node>> ManyClashes(int count)
        {
            var list = new List<PanelClash<Node>>(count);
            var beams = Enumerable.Range(0, 500).Select(i => PSide("b" + i, "Beam " + i, "Structural Framing", null, "Level " + i % 5, 1000 + i)).ToList();
            var ducts = Enumerable.Range(0, 2000).Select(i => PSide("d" + i, "Duct", "Ducts", "Supply Air " + i % 40, "Level " + i % 5, 5000 + i)).ToList();
            for (int i = 0; i < count; i++)
            {
                // the structure is item 1 here on purpose: the run must still be found
                list.Add(PClash("r" + i, beams[i % 500], ducts[i % 2000], i % 130, i % 10 == 0 ? "Resolved" : "New"));
            }
            return list;
        }

        private static void RegisterNavisworksPanel()
        {
            Add("panel: a run through structure makes one card per level with a plain title", () =>
            {
                PanelSide<Node> duct1 = PSide("d1", "Rectangular Duct", "Ducts", "Supply Air 6", "Level 2", 11);
                PanelSide<Node> duct2 = PSide("d2", "Rectangular Duct", "Ducts", "Supply Air 6", "Level 2", 12);
                PanelSide<Node> beam1 = PSide("b1", "IPE 300", "Structural Framing", null, "Level 2", 21);
                PanelSide<Node> beam2 = PSide("b2", "IPE 300", "Structural Framing", null, "Level 2", 22);
                var groups = PanelGrouping.Build(new[]
                {
                    PClash("r1", beam1, duct1, 120, "New", "Sara"), PClash("r2", duct2, beam2, 10, "Active"),
                    PClash("r3", duct2, beam1, 5, "Resolved"), PClash("r4", duct2, beam2, 500, "Approved")
                });
                PanelGroup<Node> g = groups.Single();
                Equal("Supply Air 6 through structural framing", g.Title, "title");
                Equal("Level 2, 2 clashes", g.Subtitle, "resolved and approved are not counted");
                Equal(2, g.Pairs, "pairs");
                Equal(120.0, g.DepthMm.Value, "deepest of the open ones");
                Equal(PanelPriority.High, g.Priority, "priority");
                True(g.Reason.Contains("120 mm"), g.Reason);
                Equal("1 New, 1 Active", g.StatusText, "status");
                Equal("Sara (1 not assigned)", g.AssignedText, "assigned");
                Equal("IPE 300, Rectangular Duct", g.Names(true, 4), "item 1 side, as the clash test has it");
                Equal("r1,r2", string.Join(",", g.Ids), "ids");
            });

            Add("panel: missing names, levels and categories are never invented", () =>
            {
                var groups = PanelGrouping.Build(new[]
                {
                    PClash("r1", PSide("a", "", null), PSide("b", "Mesh 7", null), null),
                    PClash("r2", PSide("c", "Basic Wall", "Walls", null, null, 5), null, 1),
                    PClash("r3", null, null, null)
                });
                string titles = string.Join("|", groups.Select(x => x.Title).OrderBy(x => x, StringComparer.Ordinal));
                Equal("Basic Wall (second item not reported)|Unnamed item (second item not reported)|Unnamed item against Mesh 7", titles, "titles");
                True(groups.All(x => x.Level == null && x.Subtitle.StartsWith("1 clash")), "no level");
                Equal("not known", groups.First(x => x.Title.Contains("Mesh 7")).DepthText, "depth");
                True(groups.First(x => x.Title.Contains("Mesh 7")).Reason.Contains("depth not known"), "reason");
                Equal("Basic Wall against floors", PanelGrouping.Build(new[]
                {
                    PClash("r", PSide("w", "Basic Wall", "Walls"), PSide("f", "Slab", "Floors"), 1),
                    PClash("s", PSide("w", "Basic Wall", "Walls"), PSide("g", "Slab 2", "Floors"), 1)
                }).Single().Title, "the element in more clashes leads");
            });

            Add("panel: the priority rules", () =>
            {
                string why;
                Equal(PanelPriority.High, PriorityRules.Decide(false, 100, 1, out why), "very deep");
                Equal(PanelPriority.High, PriorityRules.Decide(true, 25, 1, out why), "structure and deep");
                Equal(PanelPriority.Medium, PriorityRules.Decide(true, 1, 1, out why), "touches structure");
                Equal(PanelPriority.Medium, PriorityRules.Decide(false, 25, 1, out why), "deep");
                Equal(PanelPriority.Medium, PriorityRules.Decide(false, 0, 10, out why), "many pairs");
                Equal(PanelPriority.Low, PriorityRules.Decide(true, 0, 1, out why), "clearance");
                Equal(PanelPriority.Low, PriorityRules.Decide(false, 24, 9, out why), "small");
                True(PriorityRules.IsStructural("structural columns") && !PriorityRules.IsStructural("Walls") && !PriorityRules.IsStructural(null), "categories");
            });

            Add("panel: list shows High and Medium, collapses Low, steps through all", () =>
            {
                Func<string, PanelPriority, PanelGroup<Node>> group = (k, p) => new PanelGroup<Node> { Key = k, Title = k, Priority = p };
                var list = new PanelList<Node>();
                list.Set(new[] { group("h", PanelPriority.High), group("m", PanelPriority.Medium), group("l1", PanelPriority.Low), group("l2", PanelPriority.Low) });
                Equal(3, list.Rows.Count, "two cards and the low line");
                True(list.Rows[2].Group == null, "low line");
                Equal("Show 2 lower priority groups", list.LowText, "text");
                Equal("4 groups, 1 needs attention", list.Summary, "summary");
                Equal("h", list.Step(1).Key, "first");
                Equal("h", list.Step(-1).Key, "stays at the top");
                list.Step(1);
                Equal("l1", list.Step(1).Key, "into low");
                True(list.LowExpanded && list.Rows.Count == 5 && list.OpenRow == 3, "expanded");
                list.ToggleLow();
                True(list.OpenKey == null && list.Rows.Count == 3, "collapsing closes a hidden card");
                list.Select("m");
                list.Set(new[] { group("h", PanelPriority.High) });
                True(list.OpenKey == null, "a group that is gone is closed");
                list.Set(new List<PanelGroup<Node>>());
                True(list.Step(1) == null && list.Summary.StartsWith("No open"), "empty");
            });

            Add("panel: only the visible rows are looked at", () =>
            {
                var rows = new RowStack();
                rows.Set(Enumerable.Range(0, 100000).Select(i => i % 2 == 0 ? 100 : 60).ToList());
                Equal(8000000, rows.Height, "height");
                Equal(0, rows.RowAt(0), "first");
                Equal(1, rows.RowAt(100), "boundary");
                Equal(99999, rows.RowAt(7999999), "last");
                Equal(-1, rows.RowAt(8000000), "below");
                Equal(160 - 100, rows.ScrollToShow(1, 0, 100), "bottom aligned");
                Equal(0, rows.ScrollToShow(0, 500, 300), "scrolls up to the top");
                Equal(7999700, rows.ScrollToShow(99999, 0, 300), "last row");
                rows.Set(new List<int>());
                True(rows.RowAt(0) == -1 && rows.Clamp(50, 300) == 0, "empty");
            });

            Add("panel: 10,000 results group quickly, resolved ones left out", () =>
            {
                List<PanelClash<Node>> many = ManyClashes(10000);
                var watch = Stopwatch.StartNew();
                var groups = PanelGrouping.Build(many);
                var list = new PanelList<Node>();
                list.Set(groups);
                watch.Stop();
                True(watch.ElapsedMilliseconds < 5000, "took " + watch.ElapsedMilliseconds + " ms");
                Equal(many.Count(c => c.Open), groups.Sum(g => g.Clashes.Count), "every open result once");
                True(groups.Count > 0 && groups.Count <= 40 * 5 && groups.All(g => g.Title.StartsWith("Supply Air ") && g.Title.EndsWith(" through structural framing")), "by system and level: " + groups.Count);
                True(groups.Zip(groups.Skip(1), (a, b) => a.Priority <= b.Priority).All(x => x), "High first");
            });

            Add("panel: results are read in slices, pieces of an element are one element", () =>
            {
                FakeModel m;
                FakeClashStore store = LayeredClashes(out m);
                var reader = new PanelReader<Node>(store, m, store.Tests()[0]);
                Equal(4, reader.Total, "total");
                reader.Read(() => false);
                Equal(1, reader.Done, "one slice");
                True(!reader.Finished, "not yet");
                reader.Read(() => true);
                True(reader.Finished && reader.Clashes.Count == 4, "all");
                Equal(10.0, reader.Clashes[0].DepthMm.Value, "metres to mm");
                Equal("Level 2", reader.Clashes[0].First.Level, "level");
                True(ReferenceEquals(reader.Clashes[0].First, reader.Clashes[1].First), "two layers, one wall");
                Equal(2, PanelGrouping.Build(reader.Clashes).Sum(g => g.Elements(true).Count + g.Elements(false).Count) / 2, "elements");
            });

            Add("panel: a change of more than 500 results is one undo step, and obeys the settings", () =>
            {
                var store = new FakeClashStore { Units = "Meters" };
                ClashTestEntry test = store.Test("t1", "T");
                for (int i = 0; i < 1201; i++) { store.Add(test, "r" + i); }
                var ids = Enumerable.Range(0, 1201).Select(i => "r" + i).ToList();
                var undo = new FakeUndo();
                var runner = new WriteRunner<IClashStore<Node>>(() => McpSettings.AllOn(null), new NoAudit(), new Answer(), () => "u", "Navisworks");
                PanelActions.Run(runner, store, undo, "doc", () => new SetClashStatusOp<Node>(), "t1", ids, "status", "Reviewed");
                Equal(1, undo.Groups, "one undo step");
                Equal(1201, store.Calls.Count, "all changed");
                var off = new WriteRunner<IClashStore<Node>>(() => new McpSettings(false, false, false, false, null, "s.json"), new NoAudit(), new Answer(), () => "u", "Navisworks");
                RpcException ex = Throws<RpcException>(() => PanelActions.Run(off, store, undo, "doc", () => new AssignClashOp<Node>(), "t1", ids, "assigned_to", "x"));
                Equal(ErrorCodes.Disabled, ex.Code, "switch respected");
                Equal(1201, store.Calls.Count, "nothing more");
            });

            Add("panel: host members called by name", () =>
            {
                var t = new ToggleTarget();
                LooseCall.Set(t, "Visible", true);
                Equal(true, LooseCall.Get(t, "Visible"), "set and get");
                LooseCall.Invoke(t, "Paint", new List<string> { "a", "b" }, 0.5);
                Equal("a,b 0.5", t.Last, "overload by argument types");
                Throws<MissingMethodException>(() => LooseCall.Invoke(t, "Paint", 1, 2, 3));
                Throws<MissingMethodException>(() => LooseCall.Set(t, "Nope", 1));
                Throws<InvalidOperationException>(() => LooseCall.Invoke(t, "Fail"));
            });
        }
    }
}
