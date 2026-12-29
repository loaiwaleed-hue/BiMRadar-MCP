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
        private static FeedClash Single(string id, string status = "New", string assigned = "")
        {
            return new FeedClash { Id = id, Name = "Clash " + id, Status = status, Assigned = assigned };
        }

        private static ModelCard Card(string key, string title, FeedElement[] here, params FeedClash[] items)
        {
            var card = new FeedCard { Key = key, Title = title, FirstNames = "Duct 300", SecondNames = "Beam B1", Clashes = items.Length, Items = items.ToList() };
            return new ModelCard { Card = card, Here = here.ToList() };
        }

        private static FeedElement Here(bool first, long id, string uid = null) { return new FeedElement { First = first, ElementId = id, UniqueId = uid }; }

        private static ModelTest TestOf(string key, string name, params ModelCard[] cards)
        {
            var t = new ModelTest { Key = key, Name = name };
            t.Cards.AddRange(cards);
            return t;
        }

        private static ClashAnswer Given(string kind, string value, params FeedClash[] items)
        {
            return ClashAnswer.Create(@"C:\j\all.nwf", "t1", "Test 1", new FeedCard { Items = items.ToList() }, kind, value, "ann", new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc));
        }

        private sealed class NavisLink : IRevitLink
        {
            internal string Path = @"C:\j\all.nwf";
            internal bool Writes = true;
            internal bool Pictures;
            internal Dictionary<string, object> ReportArgs;
            internal string FailAt;     // "preview" or "apply"
            internal Exception Failure;
            internal readonly Dictionary<string, string> Now = new Dictionary<string, string>();
            internal readonly List<Dictionary<string, object>> Applied = new List<Dictionary<string, object>>();

            public string Send(string line)
            {
                var request = (Dictionary<string, object>)Json.Parse(line);
                var p = (Dictionary<string, object>)request["params"];
                object result = new Dictionary<string, object>();
                if ((string)request["method"] == "tools/list")
                {
                    result = new Dictionary<string, object>
                    {
                        { "tools", new[] { "get_document_info", "set_clash_status", "assign_clash", "comment_clash", "export_clash_report" }
                            .Select(n => (object)new Dictionary<string, object>
                            {
                                { "name", n },
                                { "inputSchema", new Dictionary<string, object> { { "properties", Pictures && n == "export_clash_report"
                                    ? new Dictionary<string, object> { { "pictures", new Dictionary<string, object>() } } : new Dictionary<string, object>() } } }
                            }).ToList() }
                    };
                }
                else if ((string)request["method"] == "tools/call")
                {
                    var name = (string)p["name"];
                    var args = (Dictionary<string, object>)p["arguments"];
                    if (name == "get_document_info") { result = new Dictionary<string, object> { { "path", Path }, { "title", "all.nwf" } }; }
                    else if (name == "export_clash_report") { ReportArgs = args; result = new Dictionary<string, object> { { "path", @"C:\r\report.html" }, { "written", 1L } }; }
                    else
                    {
                        bool dry = (bool)args["dry_run"];
                        if (FailAt == (dry ? "preview" : "apply")) { throw Failure; }
                        if (!dry) { Applied.Add(args); }
                        result = new Dictionary<string, object>
                        {
                            { "applyEnabled", Writes },
                            {
                                "items", ((List<object>)args["result_ids"]).Select(id =>
                                {
                                    string before;
                                    return (object)new Dictionary<string, object> { { "id", id }, { "before", Now.TryGetValue((string)id, out before) ? before : "New" } };
                                }).ToList()
                            }
                        };
                    }
                }
                return Json.Serialize(new Dictionary<string, object> { { "id", request["id"] }, { "result", result } });
            }

            public void Dispose() { }
        }

        private sealed class NavisLinks : ILinkFactory, ISessionCatalog, ILog
        {
            internal readonly Dictionary<int, NavisLink> Windows = new Dictionary<int, NavisLink>();
            public IRevitLink Connect(SessionInfo s) { return Windows[s.Pid]; }
            public IList<SessionInfo> ReadLive()
            {
                return Windows.Keys.Select(pid => new SessionInfo { Pid = pid, App = SessionInfo.NavisworksApp, AppYear = "2025", PipeName = "p", Token = "t", ActiveDocTitle = "all.nwf" }).ToList();
            }
            public void Info(string message) { }
            public void Error(string message) { }

            internal AnswerSender Sender(bool open = true) { return new AnswerSender(new HostClient(this, this, this, pid => true, AppProfile.Navisworks), () => open); }
        }

        private static void RegisterRevitReplies()
        {
            Add("revit search: text finds tests, cards, element and clash names; a number is an element id of this model", () =>
            {
                ModelCard duct = Card("a", "Supply Air through walls", new[] { Here(true, 11) }, Single("1"));
                ModelCard pipe = Card("b", "Pipe against columns", new[] { Here(true, 22) }, Single("2"), Single("3", "Approved"));
                ModelTest one = TestOf("1", "Ducts vs walls", duct), two = TestOf("2", "Pipes", pipe);
                Func<string, string> tests = text => string.Join(",", ClashSearch.Tests(new[] { one, two }, new SearchText(text), null).Select(t => t.Key));
                Equal("1,2", tests(""), "as many open clashes: as given");
                Equal("1", tests("WALLS"), "title and test name");
                Equal("2", tests("clash 3"), "clash name");
                Equal("1,2", tests("beam"), "element name");
                Equal("2", tests(" 22 "), "element id");
                Equal("", tests("2"), "a number is only an id");
                Equal("b", ClashSearch.Cards(two, new SearchText("pipes")).Single().Card.Key, "only the test name matches: all its cards");
                Equal(0, ClashSearch.Cards(two, new SearchText("11")).Count, "not this id");
                Equal("2,1", string.Join(",", ClashSearch.Tests(new[] { two, one }, new SearchText("zz"), "2").Select(t => t.Key).Concat(new[] { "1" })), "the selected test stays listed");
                two.Cards.Add(Card("c", "More", new[] { Here(true, 1) }, Single("4"), Single("5")));
                Equal("2,1", tests(""), "most open clashes first");
                Equal(3, two.OpenClashes, "approved is not open");
            });

            Add("revit show all: each element once, red wins, the first ones up to the limit, and it says so", () =>
            {
                ModelCard a = Card("a", "x", new[] { Here(true, 1, "u1"), Here(false, 2, "u2"), Here(false, 3) }, Single("1"));
                ModelCard b = Card("b", "y", new[] { Here(true, 2), Here(false, 1, "u1"), Here(false, 4) }, Single("2"));
                ShowAllElements all = ShowAllElements.Of(new[] { a, b }, 100);
                Equal("u1,u2", string.Join(",", all.First), "red: also the one that is item 2 elsewhere");
                Equal("3,4", string.Join(",", all.Second), "green");
                Equal(4, all.Total, "each element once");
                Equal("Showing all 4 elements. 2 are item 1 in one clash and item 2 in another: they are red.", all.Text, "said");
                ShowAllElements cut = ShowAllElements.Of(new[] { a, b }, 3);
                Equal(3, cut.Shown, "limit");
                True(cut.Text.StartsWith("Showing the first 3 of 4 elements.", StringComparison.Ordinal), cut.Text);
                double[] left = { 0, 0, 0, 1, 1, 1 }, right = { 0.5, 0, 0, 9, 1, 1 };
                Equal("0,0,0,9,1,1", string.Join(",", ClashBox.Choose(new double[0][], new[] { left }, new[] { right }, 1, true)), "all, not only where they meet");
                Equal("0.5,0,0,1,1,1", string.Join(",", ClashBox.Choose(new double[0][], new[] { left }, new[] { right }, 1)), "one clash as before");
            });

            Add("priority colours: most important first, each element once, item 2 lighter, nothing without priorities", () =>
            {
                ModelCard a = Card("a", "x", new[] { Here(true, 1), Here(false, 2) }, Single("1"));
                ModelCard b = Card("b", "y", new[] { Here(true, 2), Here(false, 3) }, Single("2"));
                ModelCard c = Card("c", "z", new[] { Here(true, 4) }, Single("3"));
                Equal(0, PriorityColors.Of(new[] { a, b, c }).Count, "no priorities");
                a.Card.Priority = "B"; a.Card.PriorityColor = "#0000FF";
                b.Card.Priority = "A"; b.Card.PriorityColor = "#FF0000";
                Equal("#FF0000=2 #FF7F7F=3 #0000FF=1 #E6E9ED=4", string.Join(" ", PriorityColors.Of(new[] { a, b, c }).Select(g => g.Color + "=" + string.Join(",", g.Ids))), "groups");
                True(!PriorityColors.IsColor("red") && !PriorityColors.IsColor(null), "not a colour");
            });

            Add("clash window: only another clash of the user counts, once it is the same twice", () =>
            {
                var host = new BIMRadar.Mcp.Navisworks.Pure.HostSelection();
                Equal(null, host.See("a", false), "what was selected before");
                Equal(null, host.See("b", false), "just clicked");
                Equal("b", host.See("b", false), "stays");
                Equal(null, host.See("b", false), "once");
                host.Own("c");
                Equal(null, host.See("c", false), "ours");
                Equal(null, host.See(null, false), "nothing");
                Equal(null, host.See(null, false), "nothing, twice");
                Equal(null, host.See("c", false), "back");
                Equal("c", host.See("c", false), "clicked again after nothing");
                Equal(null, host.See("c", true), "into the window");
                Equal(null, host.See("c", true), "a moment later");
                Equal("c", host.See("c", true), "the same clash is shown again");
                Equal(null, host.See("c", true), "once");
                Equal(null, host.See("c", false), "out");
                Equal(null, host.See("c", true), "in");
                host.Own("d");
                Equal(null, host.See("d", true), "our own card came first");
                Equal(null, host.See("d", true), "nothing more");
            });

            Add("answers: one file each, oldest first, unseen by the clash lists, replaced by a newer value, held while applied", () =>
            {
                string root = TempDir();
                try
                {
                    var store = new AnswerStore(root);
                    ClashAnswer first = Given(ClashAnswer.StatusKind, "Reviewed", Single("1"), Single("2"));
                    ClashAnswer note = Given(ClashAnswer.CommentKind, " moved ", Single("1"));
                    note.TimeUtc = first.TimeUtc.AddMinutes(1);
                    store.Save(note);
                    store.Save(first);
                    var problems = new List<string>();
                    List<ClashAnswer> read = store.Load(@"c:\J\ALL.nwf", problems);
                    Equal("status Reviewed|comment 'moved'", string.Join("|", read.Select(a => a.Change)), "oldest first, per document");
                    Equal("1 Clash 1 New ", read[0].Clashes[0].Id + " " + read[0].Clashes[0].Name + " " + read[0].Clashes[0].SeenStatus + " " + read[0].Clashes[0].SeenAssigned, "what was seen");
                    Equal(first.TimeUtc, read[0].TimeUtc, "time");
                    var lists = new ClashFeedStore(root);
                    Equal("", lists.Stamp(), "not a clash list");
                    lists.Prune(first.Document, new string[0]);
                    Equal(2, store.LoadAll(problems).Count, "and not pruned");

                    string before = store.Stamp();
                    ClashAnswer newer = Given(ClashAnswer.StatusKind, "Approved", Single("1"));
                    store.Supersede(newer);
                    True(store.Stamp() != before, "seen as a change");
                    Equal("2", string.Join(",", store.Load(first.Document, problems)[0].Clashes.Select(c => c.Id)), "the newer value takes clash 1");
                    store.Supersede(Given(ClashAnswer.CommentKind, "again", Single("1")));
                    Equal(2, store.Load(first.Document, problems).Count, "comments all stay");

                    ClashAnswer held = store.Load(first.Document, problems)[0];
                    using (IDisposable claim = store.Claim(held))
                    {
                        True(claim != null, "claimed");
                        True(store.Claim(held) == null, "not twice");
                    }
                    True(store.Remove(held) && store.Claim(held) == null, "removed");
                    File.WriteAllText(Path.Combine(root, "x.answer"), "{");
                    Equal(1, store.LoadAll(problems).Count, "a broken one is left out");
                    Equal(1, problems.Count, "and named");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("answers: the comment says who typed it in Revit when that is somebody else", () =>
            {
                Equal("moved", Given(ClashAnswer.CommentKind, "moved", Single("1")).CommentFor("ANN"), "same user");
                Equal("moved (ann, from Revit)", Given(ClashAnswer.CommentKind, "moved", Single("1")).CommentFor("bob"), "another");
                True(Given(ClashAnswer.CommentKind, new string('x', 2000), Single("1")).CommentFor("bob").Length == 2000, "fits the tool");
            });

            Add("answers: a clash that is gone or was changed meanwhile is set aside, later answers meet earlier ones", () =>
            {
                ClashAnswer status = Given(ClashAnswer.StatusKind, "Reviewed", Single("1"), Single("2"), Single("3"), Single("4"));
                ClashAnswer late = Given(ClashAnswer.StatusKind, "Approved", Single("1"));
                ClashAnswer comment = Given(ClashAnswer.CommentKind, "hi", Single("2"), Single("3"));
                var now = new Dictionary<string, ClashNow>
                {
                    { "1", new ClashNow { Status = "New", Assigned = "" } }, { "2", new ClashNow { Status = "Active", Assigned = "" } },
                    { "4", new ClashNow { Status = "reviewed", Assigned = "" } }
                };
                List<AnswerLine> lines = AnswerCheck.Lines(new[] { status, late, comment }, (test, ids) => now);
                Equal("Apply 2 clashes|Keep Clash 2|Keep Clash 3|Keep Clash 1|Apply Clash 2|Keep Clash 3", string.Join("|", lines.Select(l => l.Choice + " " + l.What)), "lines");
                Equal("Changed: Revit showed New, Navisworks has Active", lines[1].Note, "both values");
                Equal("No longer in Navisworks", lines[2].Note, "gone");
                Equal(AnswerProblem.Changed, lines[3].Problem, "answer two did not see answer one");
            });

            Add("answers: the cards show what was sent until a newer list is saved", () =>
            {
                FeedCard card = FeedCardOf("k");
                card.Items.AddRange(new[] { Single("1"), Single("2") });
                ClashFeed feed = Feed(@"C:\j\all.nwf", "t1", "Test 1", 5, card);
                var sent = new SentAnswers();
                sent.Add(Given(ClashAnswer.StatusKind, "Approved", Single("1")), feed.SavedUtc.AddMinutes(1));
                sent.Add(Given(ClashAnswer.AssignKind, "Structure", Single("1")), feed.SavedUtc.AddMinutes(1));
                sent.ApplyTo(new[] { feed });
                Equal("1 New, 1 Approved", card.Status, "status line");
                Equal("Structure (1 not assigned)", card.Assigned, "assigned line");
                card.Items[0].Status = "Active";
                feed.SavedUtc = feed.SavedUtc.AddMinutes(2);
                sent.ApplyTo(new[] { feed });
                Equal("Active", card.Items[0].Status, "the newer list wins");
            });

            Add("answers: applying writes through the panel's path, keeps what was not chosen and what failed", () =>
            {
                string root = TempDir();
                try
                {
                    var files = new AnswerStore(root);
                    var store = new FakeClashStore { Units = "Meters" };
                    ClashTestEntry test = store.Test("t1", "Test 1");
                    store.Add(test, "1");
                    store.Add(test, "2", "Active");
                    store.Add(test, "3").Details.AssignedTo = null;
                    files.Save(Given(ClashAnswer.StatusKind, "Reviewed", Single("1"), Single("2")));
                    ClashAnswer assign = Given(ClashAnswer.AssignKind, "Structure", Single("3"));
                    assign.TimeUtc = assign.TimeUtc.AddMinutes(1);
                    files.Save(assign);
                    Func<List<AnswerLine>> read = () => AnswerCheck.Lines(files.Load(assign.Document, new List<string>()), (t, ids) => AnswerApply.Read(store, t, ids));
                    var runner = new WriteRunner<IClashStore<Node>>(() => McpSettings.AllOn(null), new NoAudit(), new Answer(), () => "u", "Navisworks");
                    var off = new WriteRunner<IClashStore<Node>>(() => new McpSettings(false, false, false, false, null, "s.json"), new NoAudit(), new Answer(), () => "u", "Navisworks");

                    AnswerResult refused = AnswerApply.Run(read(), files, off, store, new FakeUndo(), "doc", "bob");
                    Equal("0 2 2", refused.Applied + " " + refused.Failures.Count + " " + files.LoadAll(new List<string>()).Count, "switched off: all stays");

                    int before = ClashEdits.Changes;
                    AnswerResult done = AnswerApply.Run(read(), files, runner, store, new FakeUndo(), "doc", "bob");
                    Equal(2, done.Applied, "the clean ones");
                    Equal("Structure", done.Names.Single(), "to remember");
                    Equal("status 1,assign 3", string.Join(",", store.Calls), "writes, oldest first");
                    Equal("1|3", string.Join("|", ClashEdits.Since(before)["t1"].OrderBy(x => x)), "the panel hears of it");
                    Equal("2", files.LoadAll(new List<string>()).Single().Clashes.Single().Id, "the changed one waits");

                    List<AnswerLine> lines = read();
                    lines.Single().Choice = AnswerChoice.Drop;
                    Equal(1, AnswerApply.Run(lines, files, runner, store, new FakeUndo(), "doc", "bob").Dropped, "dropped");
                    Equal(0, files.LoadAll(new List<string>()).Count, "nothing waits");
                    Equal("Active", store.Clashes["t1"][1].Entry.Status, "and it was not overwritten");
                }
                finally { Directory.Delete(root, true); }
            });

            Add("answers: sent to the window with the same file, once; changed clashes wait", () =>
            {
                var links = new NavisLinks();
                Equal("Navisworks is not open." + AnswerSender.Waits, links.Sender(false).Run(Given(ClashAnswer.StatusKind, "Reviewed", Single("1")), "ann").Message, "closed");
                var other = links.Windows[1] = new NavisLink { Path = @"D:\other\all.nwf" };
                SendOutcome none = links.Sender().Run(Given(ClashAnswer.StatusKind, "Reviewed", Single("1")), "ann");
                Equal(1, none.Keep.Count, "another file of the same name is never taken");
                Equal(0, other.Applied.Count, "not written");

                var right = links.Windows[2] = new NavisLink();
                right.Now["2"] = "Active";
                SendOutcome sent = links.Sender().Run(Given(ClashAnswer.StatusKind, "Reviewed", Single("1"), Single("2")), "ann");
                Equal("1|2", string.Join("", sent.Sent.Select(c => c.Id)) + "|" + string.Join("", sent.Keep.Select(c => c.Id)), "sent and kept");
                Equal("t1 Reviewed", right.Applied.Single()["test"] + " " + right.Applied.Single()["status"], "the call");
                True(sent.Message.Contains("1 clash was changed in Navisworks"), sent.Message);

                right.Applied.Clear();
                links.Sender().Run(Given(ClashAnswer.CommentKind, "hi", Single("1")), "bob");
                Equal("hi (ann, from Revit)", (string)right.Applied.Single()["comment"], "comment");

                right.Writes = false;
                SendOutcome off = links.Sender().Run(Given(ClashAnswer.AssignKind, "x", Single("1")), "ann");
                True(off.Keep.Count == 1 && off.Message.Contains("does not allow changes"), off.Message);
                right.Writes = true;

                links.Windows[3] = new NavisLink();
                True(links.Sender().Run(Given(ClashAnswer.AssignKind, "x", Single("1")), "ann").Message.Contains("2 Navisworks windows"), "two windows: neither");
            });

            Add("report from Revit: pictures are asked for only when the Navisworks tool knows them", () =>
            {
                foreach (bool knows in new[] { true, false })
                {
                    var links = new NavisLinks();
                    var window = new NavisLink { Path = @"C:\m\all.nwf", Pictures = knows };
                    links.Windows[1] = window;
                    string why, other;
                    Equal(@"C:\r\report.html", links.Sender().Report(@"C:\m\all.nwf", "t1", out why, out other), "path");
                    Equal(knows, window.ReportArgs.ContainsKey("pictures"), "argument");
                }
            });

            Add("answers: large cards go in pieces of 500; an unknown outcome is not kept, what was never sent is", () =>
            {
                var links = new NavisLinks();
                var window = links.Windows[1] = new NavisLink { FailAt = "apply", Failure = new LinkClosedException("gone") };
                FeedClash[] many = Enumerable.Range(0, 1200).Select(i => Single("c" + i)).ToArray();
                SendOutcome lost = links.Sender().Run(Given(ClashAnswer.StatusKind, "Reviewed", many), "ann");
                Equal("0 700", lost.Sent.Count + " " + lost.Keep.Count, "first piece unknown, the rest waits");
                True(lost.Message.Contains("may or may not be changed"), lost.Message);
                window.FailAt = "preview";
                SendOutcome safe = links.Sender().Run(Given(ClashAnswer.StatusKind, "Reviewed", Single("1")), "ann");
                Equal(1, safe.Keep.Count, "a lost preview changed nothing");
                window.FailAt = null;
                Equal(1200, links.Sender().Run(Given(ClashAnswer.StatusKind, "Reviewed", many), "ann").Sent.Count, "all");
                Equal(3, window.Applied.Count, "three calls");
            });

            Add("answers: the same file by its whole path, a document never saved by its title; the report comes from it", () =>
            {
                True(AnswerSender.SameDocument(@"C:\j\all.nwf", "c:/j/ALL.nwf", "x"), "path");
                True(!AnswerSender.SameDocument(@"C:\j\all.nwf", @"C:\k\all.nwf", "all.nwf") && !AnswerSender.SameDocument(@"C:\j\all.nwf", "", "all.nwf"), "never another file");
                True(AnswerSender.SameDocument("Untitled", "", "untitled") && !AnswerSender.SameDocument("Untitled", @"C:\Untitled", "Untitled"), "title only without a path");
                True(AnswerSender.SameDocument("Untitled.nwf", "", "Untitled"), "an unsaved file with and without the extension");
                var links = new NavisLinks();
                string why, other;
                True(links.Sender().Report(@"C:\j\all.nwf", "t1", out why, out other) == null && why.EndsWith("Open this file in Navisworks to make the report.", StringComparison.Ordinal), why);
                links.Windows[1] = new NavisLink();
                Equal(@"C:\r\report.html", links.Sender().Report(@"C:\j\all.nwf", "t1", out why, out other), "report");
                True(links.Sender().Report(@"C:\old\Untitled.nwf", "t1", out why, out other) == null && other == "all.nwf", "says what is open instead: " + other);
                Equal(@"C:\r\report.html", links.Sender().Report(null, null, out why, out other), "the report of the open file");
                True(!links.Windows[1].ReportArgs.ContainsKey("test"), "all tests");
            });
        }
    }
}
