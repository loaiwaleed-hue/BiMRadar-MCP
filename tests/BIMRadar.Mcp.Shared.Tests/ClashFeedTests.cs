using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static ClashFeed Feed(string document, string id, string test, int day, params FeedCard[] cards)
        {
            var run = new DateTime(2026, 12, day, 14, 50, 0);
            var f = new ClashFeed { Document = document, TestId = id, Test = test, LastRun = run, SavedUtc = run };
            f.Cards.AddRange(cards);
            return f;
        }

        private static FeedElement InFile(bool first, long id, string uid, params string[] files)
        {
            return new FeedElement { First = first, ElementId = id, UniqueId = uid, Sources = files.ToList() };
        }

        private static FeedCard FeedCardOf(string key, params FeedElement[] elements)
        {
            return new FeedCard { Key = key, Title = "Wall against stairs", Subtitle = "Level 1, 2 clashes", Clashes = 2, Elements = elements.ToList() };
        }

        private static void RegisterClashFeed()
        {
            Add("clash list: a card keeps both sides, its files and the box around its points", () =>
            {
                var model = new FakeModel();
                var arc = new Node { Name = "arc" };
                model.RootList.Add(arc);
                PanelClash<Node> one = Pair(Element("w", arc.Add("Wall"), 11, WallUniqueId, "arc.rvt"), Element("s", arc.Add("Stair"), 12, null, "arc.rvt"));
                PanelClash<Node> two = Pair(one.First.Element, one.Second.Element);
                PanelClash<Node> unknown = Pair(one.First.Element, one.Second.Element);
                one.PointMm = new[] { 100.0, 50, 0 };
                two.PointMm = new[] { -20.0, 80, 3000 };
                List<PanelGroup<Node>> cards = PanelGrouping.Build(new[] { one, two, unknown });
                cards[0].Priority = new ClashPriority { Name = "A", Color = "#E05000" };
                var test = new ClashTestEntry { Id = "t1", Name = "Test 1", LastRun = new DateTime(2026, 12, 27, 14, 50, 18) };

                ClashFeed made = ClashFeedBuilder.Build(@"C:\j\all.nwf", test, cards, model, new DateTime(2026, 12, 27, 11, 51, 0));
                made.Names.Add("Structure");
                ClashFeed f = ClashFeed.FromJson(made.ToJson());
                Equal("Structure", string.Join(",", f.Names), "names to assign to");
                Equal(3, f.Cards[0].Items.Count, "single clashes");
                Equal(string.Join("|", cards[0].Clashes.Select(x => x.Id + x.Name + x.Status + x.AssignedTo)),
                    string.Join("|", f.Cards[0].Items.Select(x => x.Id + x.Name + x.Status + x.Assigned)), "what each clash says");
                Equal(test.LastRun.Value, f.LastRun.Value, "last run");
                FeedCard c = f.Cards.Single();
                Equal(3, c.Clashes, "count");
                Equal("A #E05000", c.Priority + " " + c.PriorityColor, "priority");
                Equal("-20,50,0", string.Join(",", c.MinMm), "min of the known points");
                Equal("100,80,3000", string.Join(",", c.MaxMm), "max");
                Equal("True 11 " + WallUniqueId, c.Elements[0].First + " " + c.Elements[0].ElementId + " " + c.Elements[0].UniqueId, "item 1");
                Equal("False 12 ", c.Elements[1].First + " " + c.Elements[1].ElementId + " " + c.Elements[1].UniqueId, "item 2");
                Equal(@"C:\j\arc.rvt|C:\j\arc.nwc|arc.rvt", string.Join("|", c.Elements[1].Sources), "files");
                Equal(made.Cards[0].Title, c.Title, "title");
                True(ClashFeed.FromJson("{\"format\":99}") == null && ClashFeed.FromJson("[]") == null, "another version is not read");
            });

            Add("clash list: one file per test, replaced by a new run, removed with its test; a broken one is named, not fatal", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "bimradar-feed-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var store = new ClashFeedStore(root);
                    Equal("", store.Stamp(), "no folder yet");
                    ClashFeed first = Feed("a.nwf", "t1", "One", 1);
                    True(!store.Has("a.nwf", "t1", first.LastRun), "not saved");
                    store.Save(first);
                    store.Save(Feed("a.nwf", "t2", "Two", 2));
                    True(store.Has("A.NWF", "t1", first.LastRun) && !store.Has("b.nwf", "t1", first.LastRun), "per document, ignoring case");
                    string before = store.Stamp();
                    ClashFeed rerun = Feed("a.nwf", "t1", "One", 3);
                    store.Save(rerun);
                    store.Save(rerun);
                    True(store.Stamp() != before, "a new run is seen");
                    True(!store.Has("a.nwf", "t1", first.LastRun), "the old run is gone");
                    var problems = new List<string>();
                    Equal("One,Two", string.Join(",", store.LoadAll(problems).Select(f => f.Test)), "newest first");
                    store.Prune("a.nwf", new[] { "t1" });
                    File.WriteAllText(Path.Combine(root, "broken.json"), "{");
                    Equal("One", store.LoadAll(problems).Single().Test, "t2 no longer exists");
                    Equal(1, problems.Count, "the broken file is named");
                }
                finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
            });

            Add("clash list: Revit shows only the cards that touch the open model, and says where the other side is", () =>
            {
                FeedCard mixed = FeedCardOf("mixed", InFile(true, 11, WallUniqueId, @"D:\x\STR.nwc", "STR.rvt"), InFile(false, 12, null, @"D:\x\MEP.nwc"));
                FeedCard other = FeedCardOf("other", InFile(true, 11, null, "ARC.rvt"), InFile(false, 12, null, "MEP.rvt"));
                FeedCard own = FeedCardOf("own", InFile(true, 21, null, "STR.rvt"), InFile(false, 22, null, "STR.rvt"));
                var feeds = new[] { Feed("a.nwf", "t1", "Test 1", 5, mixed, other, own), Feed("a.nwf", "t2", "MEP only", 4, other), Feed(@"C:\j\b.nwf", "t9", "test 1", 3, own) };

                List<ModelTest> found = ClashesForModel.Find(feeds, "STR_detached", "", "me");
                Equal("Test 1 (a.nwf),test 1 (b.nwf)", string.Join(",", found.Select(t => t.Name)), "tests about this model; the same name is told apart");
                Equal("mixed,own", string.Join(",", found[0].Cards.Select(c => c.Card.Key)), "cards");
                ModelCard card = found[0].Cards[0];
                Equal(WallUniqueId, card.Ids(true).Single(), "red: this model's element");
                Equal(0, card.Ids(false).Count, "green is in the other model");
                Equal("MEP.nwc", card.OtherFiles.Single(), "and it is named");
                Equal(22L, found[0].Cards[1].Ids(false).Single(), "element id when there is no unique id");
                Equal(4, found[0].Clashes, "clashes");
                Equal("Last run in Navisworks: 5 Dec 2026 14:50", ClashesForModel.LastRunText(found[0]), "last run");
                Equal(0, ClashesForModel.Find(feeds, "Tower", null, "me").Count, "another model");
            });

            Add("clash view: cut at the clash points when they lie at the elements, else where the elements meet", () =>
            {
                double[] wall = { 0, 0, 0, 20, 1, 3 }, stair = { 18, -5, 0, 30, 5, 3 };
                double[] point = { 19, 0.5, 1, 19, 0.5, 1 }, shared = { 900000, 5, 1, 900000, 5, 1 };
                Func<double[], string> text = b => string.Join(",", b);
                Equal(text(point), text(ClashBox.Choose(new[] { shared, point }, new[] { wall }, new[] { stair }, 10)), "the reading that fits");
                Equal("18,0,0,20,1,3", text(ClashBox.Choose(new[] { shared }, new[] { wall }, new[] { stair }, 10)), "where they overlap");
                Equal("0,0,0,20,1,3", text(ClashBox.Choose(new double[0][], new[] { wall }, new double[0][], 10)), "one side only");
                Equal("0,-5,0,60,5,3", text(ClashBox.Choose(new double[0][], new[] { wall }, new[] { new double[] { 50, -5, 0, 60, 5, 3 } }, 10)), "apart: both");
                Equal("-2,-2,-1,22,3,4", text(ClashBox.Grow(wall, 2, 1)), "margin");
                Equal("-1,0,0,0,20,3", text(ClashBox.Transform(wall, (x, y, z) => new[] { 0 - y, x, z })), "a turned box");
                True(ClashBox.Choose(new double[0][], new double[0][], new double[0][], 1) == null, "nothing");
            });
        }
    }
}
