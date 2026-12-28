using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static FeedCard Saved(string key, string status, int first, int second)
        {
            var c = new FeedCard { Key = key, Title = "Duct against walls", FirstNames = "Duct", SecondNames = "Wall W1", Clashes = 1 };
            if (first >= 0) { c.Elements.Add(new FeedElement { First = true, ElementId = 11, UniqueId = "u11", Sources = { "a.rvt" } }); }
            if (second >= 0) { c.Elements.Add(new FeedElement { First = false, ElementId = 22, UniqueId = "u22", Sources = { "a.rvt" } }); }
            c.Items.Add(new FeedClash { Id = "c1", Name = "Clash1", Status = status, Assigned = "", First = first, Second = second });
            return c;
        }

        private static void RegisterLiveUse()
        {
            Add("closed cards: kept in the list, and an element that was deleted is remembered from the list before", () =>
            {
                var before = new ClashFeed { Document = "d", TestId = "t", Test = "T" };
                before.Cards.Add(Saved("k", "Active", 0, 1));
                before = ClashFeed.FromJson(before.ToJson());
                var now = new ClashFeed { Document = "d", TestId = "t", Test = "T", ClosedClashes = 1 };
                now.Closed.Add(Saved("closed\nk", "Resolved", 0, -1));
                now.Closed[0].Title = "Duct (second item not reported)";
                now.Closed[0].SecondNames = "nothing reported";
                now.KeepElements(before);
                now = ClashFeed.FromJson(now.ToJson());
                FeedCard card = now.Closed.Single();
                Equal("Duct against walls|Wall W1", card.Title + "|" + card.SecondNames, "names");
                Equal("u22", card.Elements[card.Items[0].Second].UniqueId, "element");
                Equal(1, now.ClosedClashes, "count");
                now.KeepElements(null);
                ModelTest test = ClashesForModel.Find(new[] { now }, "a.rvt", @"C:\a.rvt", "u").Single();
                Equal("0 1", test.Cards.Count + " " + test.Closed.Count, "closed only");
            });

            Add("closed cards: an answer moves the card at once, and back again with Undo", () =>
            {
                var feed = new ClashFeed { Document = "d", TestId = "t", Test = "T", SavedUtc = new DateTime(2026, 1, 1) };
                feed.Cards.Add(Saved("k", "Active", 0, 1));
                var sent = new SentAnswers();
                ClashAnswer a = ClashAnswer.Create("d", "t", "T", feed.Cards[0], ClashAnswer.StatusKind, "Resolved", "u", DateTime.UtcNow);
                sent.Add(a, DateTime.UtcNow);
                sent.ApplyTo(new[] { feed });
                Equal(1, ClashesForModel.Find(new[] { feed }, "a.rvt", @"C:\a.rvt", "u").Single().Closed.Count, "closed");
                ClashAnswer back = a.Undo("u", DateTime.UtcNow).Single();
                Equal("Active Resolved c1", back.Value + " " + back.Clashes[0].SeenStatus + " " + back.Clashes[0].Id, "back");
                sent.Add(back, DateTime.UtcNow);
                sent.ApplyTo(new[] { feed });
                Equal(1, ClashesForModel.Find(new[] { feed }, "a.rvt", @"C:\a.rvt", "u").Single().Cards.Count, "open again");
            });

            Add("undo of an answer: clashes that differed before go back in groups; a comment stays", () =>
            {
                var card = new FeedCard { Items = { Single("1", "New"), Single("2", "Active"), Single("3", "Reviewed"), Single("4", "New") } };
                List<ClashAnswer> back = ClashAnswer.Create("d", "t", "T", card, ClashAnswer.StatusKind, "Reviewed", "u", DateTime.UtcNow).Undo("u", DateTime.UtcNow);
                Equal("New:1,4|Active:2", string.Join("|", back.Select(b => b.Value + ":" + string.Join(",", b.Clashes.Select(c => c.Id)))), "groups");
                Equal(0, ClashAnswer.Create("d", "t", "T", card, ClashAnswer.CommentKind, "x", "u", DateTime.UtcNow).Undo("u", DateTime.UtcNow).Count, "comment");
            });

            Add("overview in Revit: open by status, priority and person; tests with most open clashes first", () =>
            {
                ModelTest a = TestOf("a", "A", Card("1", "x", new FeedElement[0], Single("1"), Single("2", "Active", "Ann"))), b = TestOf("b", "B",
                    Card("2", "y", new FeedElement[0], Single("3", "Reviewed"), Single("4"), Single("5"), Single("6", "Resolved")));
                a.Cards[0].Card.Priority = "High";
                b.Closed.Add(Card("3", "z", new FeedElement[0], Single("7", "Approved")));
                ModelOverview o = ModelOverview.Of(new[] { a, b });
                Equal("5 2", o.Open + " " + o.Closed, "open and closed");
                Equal("New 3,Active 1,Reviewed 1", string.Join(",", o.ByStatus.Select(s => s.Name + " " + s.Clashes)), "status");
                Equal("High 2,No priority 3", string.Join(",", o.ByPriority.Select(s => s.Name + " " + s.Clashes)), "priority");
                Equal("Ann 1,Nobody 4", string.Join(",", o.ByPerson.Select(s => s.Name + " " + s.Clashes)), "person");
                Equal("B,A", string.Join(",", o.Tests.Select(t => t.Name)), "tests");
            });

            Add("members of the host's windows: hidden, on an interface, or an extension; a missing one is said", () =>
            {
                var w = new HostWindow();
                HostMember.Set(w, "Current", "a");
                Equal("a", HostMember.Get(w, "Current"), "explicit interface");
                Equal("hidden", HostMember.Get(w, "Inner"), "not public");
                Equal("found x", HostMember.Call(w, "Look", "x"), "method");
                Equal("ext x", HostMember.Call(w, "LookFrom", "x"), "extension");
                HostMember.SetStatic("BIMRadar.Mcp.Shared.Tests.HostWindow", "Issue", "i");
                Equal("i", HostWindow.Issue, "static");
                Throws<MissingMemberException>(() => HostMember.Get(w, "Nothing"));
                Throws<MissingMemberException>(() => HostMember.SetStatic("No.Such", "Issue", null));
            });

            Add("matrix probe: the property that holds the codes is found by its values; one code alone is a coincidence", () =>
            {
                Func<string[], string> detected = values =>
                {
                    var probe = new MatrixProbe<int>(Loaded("a.nwc"), new[] { "X" }, new[] { "Element" },
                        (model, tab, property) => property == "Category" ? Enumerable.Range(0, 1000) : new int[0],
                        i => new List<PropertyRow> { new PropertyRow("Revit Type", "Own Code", i < 900 ? "" : values[i / 3 % values.Length], false), new PropertyRow("Item", "Name", "AA.01", false) },
                        new[] { "AA.01", "AA.02", null });
                    while (probe.Step()) { }
                    return probe.Detected;
                };
                Equal("Own Code", detected(new[] { "aa.01", "AA.02 ", "ZZ" }), "found late in the model");
                Equal(null, detected(new[] { "AA.01" }), "only one code");
            });

            Add("matrix sets: a remembered parameter that no model has gives way to the one they have", () =>
            {
                List<MatrixModel> models = Loaded("a.nwc");
                models[0].Tabs["Own Code"] = "Revit Type";
                var element = new BIMRadar.Mcp.Shared.Matrix.MatrixElement { Label = "AA.01", Code = "AA.01" };
                var suggested = new MatrixFind { Parameter = "Own Code", Models = models };
                Equal("Own Code", MatrixSuggestions.Remembered(new MatrixFind { Parameter = "Gone" }, suggested, element).Parameter, "missing one replaced");
                models[0].Tabs["Mine"] = "Element";
                Equal("Mine", MatrixSuggestions.Remembered(new MatrixFind { Parameter = "Mine" }, suggested, element).Parameter, "existing choice kept");
            });

            Add("matrix names written together: split at capitals", () =>
            {
                var m = new BIMRadar.Mcp.Shared.Matrix.ClashMatrix();
                foreach (string n in new[] { "MechanicalEquipment", "PressurizedPipes", "GravityPipes", "SanitaryFittings-Fixtures", "Caseworks-FixedFurniture" }) { m.Elements.Add(new BIMRadar.Mcp.Shared.Matrix.MatrixElement { Label = n, Name = n }); }
                var matcher = new BIMRadar.Mcp.Shared.Matrix.MatrixMatcher(m);
                Equal("0,-1,3,4", string.Join(",", new[] { "Mechanical Equipment", "Pipes", "Plumbing Fixtures", "Casework" }.Select(c => matcher.Suggest(c))), "suggested; pipes fit two");
            });

            Add("priorities: used ones are those of a rule or of a test that is there", () =>
            {
                var r = new ClashRuleSet();
                foreach (string p in new[] { "Old", "A", "R" }) { r.Priorities.Add(new ClashPriority { Name = p }); }
                r.Tests.Add(new ClashTestOverride { Test = "gone", Priority = "Old" });
                r.Tests.Add(new ClashTestOverride { Test = "here", Priority = "A" });
                r.Rules.Add(new ClashRule { Priority = "R" });
                Equal("A,R", string.Join(",", r.UsedPriorities(new[] { "HERE" }).OrderBy(x => x)), "used");
            });
        }
    }

    internal interface IHostWindow { string Current { get; set; } }

    internal sealed class HostWindow : IHostWindow
    {
        string IHostWindow.Current { get; set; }
        private string Inner { get { return "hidden"; } }
        internal static string Issue { get; set; }
        internal string Look(string s) { return "found " + s; }
    }

    internal static class HostWindowExtensions
    {
        internal static string LookFrom(this IHostWindow w, string s) { return "ext " + s; }
    }
}
