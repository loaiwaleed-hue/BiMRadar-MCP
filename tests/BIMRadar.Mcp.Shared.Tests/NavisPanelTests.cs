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
                Equal("Supply Air 6 against structural framing", g.Title, "title");
                Equal("Level 2, 2 clashes", g.Subtitle, "resolved and approved are not counted");
                Equal(120.0, g.DepthMm.Value, "deepest of the open ones");
                True(g.Priority == null && g.Reason == null, "no rules, no priority");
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
                Equal("Basic Wall against floors", PanelGrouping.Build(new[]
                {
                    PClash("r", PSide("w", "Basic Wall", "Walls"), PSide("f", "Slab", "Floors"), 1),
                    PClash("s", PSide("w", "Basic Wall", "Walls"), PSide("g", "Slab 2", "Floors"), 1)
                }).Single().Title, "the element in more clashes leads");
            });

            Add("panel: without rules there is no priority and the biggest group comes first", () =>
            {
                PanelSide<Node> duct = PSide("d1", "Duct", "Ducts", "Supply Air 1");
                PanelSide<Node> pipe = PSide("p1", "Pipe", "Pipes", "Water 1");
                var groups = PanelGrouping.Build(new[]
                {
                    PClash("r1", duct, PSide("b1", "IPE", "Structural Framing"), 900),
                    PClash("r2", pipe, PSide("w1", "Wall", "Walls"), 1),
                    PClash("r3", pipe, PSide("w2", "Wall", "Walls"), 1)
                });
                Equal("Water 1 through walls|Supply Air 1 against structural framing", string.Join("|", groups.Select(x => x.Title)), "by count, not depth");
                True(groups.All(x => x.Priority == null && x.Reason == null), "nothing built in");
                var list = new PanelList<Node>();
                list.Set(groups);
                Equal("2 groups", list.Summary, "no attention count");
                Equal(2, list.Rows.Count, "no heading, nothing folded");
                True(typeof(PanelGrouping).Assembly.GetTypes().All(t => t.Name != "PriorityRules" && t.Name != "PanelPriority"), "old rules gone");
            });

            Add("panel: list keeps the No rule section visible and steps through all", () =>
            {
                var high = new ClashPriority { Name = "A", NeedsAttention = true };
                var low = new ClashPriority { Name = "C", Order = 1 };
                Func<string, ClashPriority, PanelGroup<Node>> group = (k, p) => new PanelGroup<Node> { Key = k, Title = k, Priority = p };
                var list = new PanelList<Node>();
                list.Set(new[] { group("h", high), group("l", low), group("n1", null), group("n2", null) }, true, true);
                Equal(5, list.Rows.Count, "four cards and one heading");
                True(list.Rows[2].Group == null && list.Rows[3].Group.Key == "n1", "heading before the cards without a rule");
                Equal("No rule (2 groups)", list.NoRuleText, "heading");
                Equal("4 groups, 1 needs attention", list.Summary, "summary");
                Equal("h", list.Step(1).Key, "first");
                Equal("h", list.Step(-1).Key, "stays at the top");
                list.Step(1);
                Equal("n1", list.Step(1).Key, "across the heading");
                Equal(3, list.OpenRow, "row");
                list.Set(new[] { group("l", low) }, true, true);
                True(list.OpenKey == null, "a group that is gone is closed");
                Equal("1 group, none need attention", list.Summary, "marked, none open");
                list.Set(new[] { group("l", low) }, true, false);
                Equal("1 group", list.Summary, "the file marks nothing as needing attention");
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
                True(groups.Count > 0 && groups.Count <= 40 * 5 && groups.All(g => g.Title.StartsWith("Supply Air ") && g.Title.EndsWith(" against structural framing")), "by system and level: " + groups.Count);
                True(groups.Zip(groups.Skip(1), (a, b) => a.Clashes.Count >= b.Clashes.Count).All(x => x), "biggest first");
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
