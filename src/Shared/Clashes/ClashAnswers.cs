using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BIMRadar.Mcp.Shared.Clashes
{
    /// <summary>One clash of an answer, with what Revit showed for it when the user answered.</summary>
    public sealed class AnswerClash
    {
        public string Id;
        public string Name;
        public string SeenStatus;
        /// <summary>"" when nobody.</summary>
        public string SeenAssigned;
    }

    /// <summary>A status, an assignment or a comment given in Revit to the clashes of one card.</summary>
    public sealed class ClashAnswer
    {
        public const string StatusKind = "status", AssignKind = "assign", CommentKind = "comment";
        /// <summary>As Navisworks names them.</summary>
        public static readonly string[] Statuses = { "New", "Active", "Reviewed", "Approved", "Resolved" };
        /// <summary>Above this many clashes the user is asked first.</summary>
        public const int ConfirmAbove = 50;
        public const int MaxName = 200;
        /// <summary>The tool takes 2000; some room is kept for "(name, from Revit)".</summary>
        public const int MaxComment = 1800;
        private const int ToolMaxComment = 2000;
        private const int Format = 1;

        /// <summary>The name of the waiting file; null before it is saved.</summary>
        public string Id;
        /// <summary>The Navisworks document, as the clash list names it.</summary>
        public string Document;
        public string TestId;
        public string Test;
        public string Kind;
        public string Value;
        /// <summary>The Revit user.</summary>
        public string User;
        public DateTime TimeUtc;
        public List<AnswerClash> Clashes = new List<AnswerClash>();

        /// <summary>For all clashes of a card. The value is trimmed; "" as assignee clears.</summary>
        public static ClashAnswer Create(string document, string testId, string test, FeedCard card, string kind, string value, string user, DateTime utcNow)
        {
            var answer = new ClashAnswer { Document = document, TestId = testId, Test = test, Kind = kind, Value = (value ?? "").Trim(), User = user, TimeUtc = utcNow };
            foreach (FeedClash c in card.Items)
            {
                answer.Clashes.Add(new AnswerClash { Id = c.Id, Name = c.Name, SeenStatus = c.Status, SeenAssigned = c.Assigned ?? "" });
            }
            return answer;
        }

        /// <summary>What sets the clashes back to how they were seen before this answer; none for a comment, which stays.</summary>
        public List<ClashAnswer> Undo(string user, DateTime utcNow)
        {
            var back = new List<ClashAnswer>();
            if (Kind == CommentKind) { return back; }
            bool status = Kind == StatusKind;
            foreach (var same in Clashes.Where(c => (status ? c.SeenStatus : c.SeenAssigned ?? "") != Value).GroupBy(c => status ? c.SeenStatus : c.SeenAssigned ?? ""))
            {
                back.Add(new ClashAnswer
                {
                    Document = Document, TestId = TestId, Test = Test, Kind = Kind, Value = same.Key, User = user, TimeUtc = utcNow,
                    Clashes = same.Select(c => new AnswerClash
                    {
                        Id = c.Id, Name = c.Name, SeenStatus = status ? Value : c.SeenStatus, SeenAssigned = status ? c.SeenAssigned : Value
                    }).ToList()
                });
            }
            return back;
        }

        public ClashAnswer With(IEnumerable<AnswerClash> clashes)
        {
            return new ClashAnswer { Id = Id, Document = Document, TestId = TestId, Test = Test, Kind = Kind, Value = Value, User = User, TimeUtc = TimeUtc, Clashes = clashes.ToList() };
        }

        /// <summary>"status Approved", "assigned to Structure", "comment 'moved'".</summary>
        public string Change
        {
            get
            {
                if (Kind == StatusKind) { return "status " + Value; }
                if (Kind == AssignKind) { return Value.Length == 0 ? "assigned to nobody" : "assigned to " + Value; }
                return "comment '" + (Value.Length <= 60 ? Value : Value.Substring(0, 60) + "\u2026") + "'";
            }
        }

        /// <summary>The comment as it is written: Navisworks does not know who typed it in Revit.</summary>
        public string CommentFor(string navisworksUser)
        {
            if (string.IsNullOrEmpty(User) || string.Equals(User, navisworksUser, StringComparison.OrdinalIgnoreCase)) { return Value; }
            string by = " (" + User + ", from Revit)";
            return (Value.Length + by.Length <= ToolMaxComment ? Value : Value.Substring(0, Math.Max(0, ToolMaxComment - by.Length))) + by;
        }

        public string ToJson()
        {
            return Json.Serialize(new Dictionary<string, object>
            {
                { "format", Format }, { "document", Document }, { "testId", TestId }, { "test", Test }, { "kind", Kind }, { "value", Value }, { "user", User },
                { "timeUtc", TimeUtc.ToString("o", CultureInfo.InvariantCulture) },
                {
                    "clashes", Clashes.Select(c => (object)new Dictionary<string, object>
                    {
                        { "id", c.Id }, { "name", c.Name }, { "status", c.SeenStatus }, { "assigned", c.SeenAssigned }
                    }).ToList()
                }
            });
        }

        /// <summary>Null when the text is not a complete answer of this version.</summary>
        public static ClashAnswer FromJson(string text)
        {
            var d = Json.Parse(text) as Dictionary<string, object>;
            object v;
            if (d == null || !d.TryGetValue("format", out v) || !(v is long) || (long)v != Format) { return null; }
            Func<Dictionary<string, object>, string, string> get = (from, key) =>
            {
                object o;
                return from.TryGetValue(key, out o) ? o as string : null;
            };
            var answer = new ClashAnswer
            {
                Document = get(d, "document"), TestId = get(d, "testId"), Test = get(d, "test"), Kind = get(d, "kind"), Value = get(d, "value"), User = get(d, "user")
            };
            DateTime time;
            if (DateTime.TryParse(get(d, "timeUtc"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time)) { answer.TimeUtc = time; }
            foreach (Dictionary<string, object> c in (d.TryGetValue("clashes", out v) ? v as List<object> ?? new List<object>() : new List<object>()).OfType<Dictionary<string, object>>())
            {
                answer.Clashes.Add(new AnswerClash { Id = get(c, "id"), Name = get(c, "name"), SeenStatus = get(c, "status"), SeenAssigned = get(c, "assigned") ?? "" });
            }
            bool kind = answer.Kind == StatusKind || answer.Kind == AssignKind || answer.Kind == CommentKind;
            return kind && answer.Document != null && answer.TestId != null && answer.Value != null && answer.Clashes.Count > 0 && answer.Clashes.All(c => c.Id != null)
                ? answer : null;
        }
    }

    /// <summary>
    /// Answers waiting for Navisworks: one folder per Navisworks document beside the clash lists, one file per answer,
    /// so that several Revit windows never write the same file.
    /// </summary>
    public sealed class AnswerStore
    {
        private const string Extension = ".answer";
        private readonly string _root;

        public AnswerStore(string root) { _root = root; }

        public static string DefaultRoot()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMRadar", "Mcp", "clash-answers");
        }

        private string Folder(string document) { return Path.Combine(_root, ClashFeedStore.Hash(document)); }

        private string PathOf(ClashAnswer answer) { return Path.Combine(Folder(answer.Document), answer.Id + Extension); }

        /// <summary>Writes a new answer, or replaces the file of one that was saved before.</summary>
        public void Save(ClashAnswer answer)
        {
            if (answer.Id == null) { answer.Id = answer.TimeUtc.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8); }
            Directory.CreateDirectory(Folder(answer.Document));
            string path = PathOf(answer), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, answer.ToJson(), new UTF8Encoding(false));
                if (File.Exists(path)) { File.Replace(temp, path, null); }
                else { File.Move(temp, path); }
            }
            finally
            {
                if (File.Exists(temp)) { File.Delete(temp); }
            }
        }

        /// <summary>Holds the file while it is applied, so that nobody else applies it. Null when it is gone or held.</summary>
        public IDisposable Claim(ClashAnswer answer)
        {
            try { return new FileStream(PathOf(answer), FileMode.Open, FileAccess.Read, FileShare.None); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>False when the file is in use.</summary>
        public bool Remove(ClashAnswer answer)
        {
            try
            {
                File.Delete(PathOf(answer));
                return true;
            }
            catch (DirectoryNotFoundException) { return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>A newer status or assignment replaces what still waits for the same clashes. Comments all stay.</summary>
        public void Supersede(ClashAnswer newer)
        {
            if (newer.Kind == ClashAnswer.CommentKind) { return; }
            var ids = new HashSet<string>(newer.Clashes.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
            foreach (ClashAnswer old in Load(newer.Document, new List<string>()))
            {
                if (old.Id == newer.Id || old.Kind != newer.Kind || !string.Equals(old.TestId, newer.TestId, StringComparison.OrdinalIgnoreCase)) { continue; }
                List<AnswerClash> left = old.Clashes.Where(c => !ids.Contains(c.Id)).ToList();
                if (left.Count == old.Clashes.Count) { continue; }
                using (IDisposable claim = Claim(old))
                {
                    if (claim == null) { continue; } // being applied: Navisworks compares the values then
                }
                if (left.Count == 0) { Remove(old); }
                else { Save(old.With(left)); }
            }
        }

        /// <summary>The waiting answers of one document, oldest first.</summary>
        public List<ClashAnswer> Load(string document, IList<string> problems) { return Read(Folder(document), SearchOption.TopDirectoryOnly, problems); }

        /// <summary>All waiting answers, oldest first.</summary>
        public List<ClashAnswer> LoadAll(IList<string> problems) { return Read(_root, SearchOption.AllDirectories, problems); }

        /// <summary>Changes when an answer was added, changed or removed.</summary>
        public string Stamp()
        {
            var sb = new StringBuilder();
            foreach (string file in Files(_root, SearchOption.AllDirectories))
            {
                sb.Append(file).Append('|').Append(File.GetLastWriteTimeUtc(file).Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return sb.ToString();
        }

        private static IEnumerable<string> Files(string folder, SearchOption option)
        {
            if (!Directory.Exists(folder)) { return new string[0]; }
            return Directory.GetFiles(folder, "*" + Extension, option).Where(f => f.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal);
        }

        private static List<ClashAnswer> Read(string folder, SearchOption option, IList<string> problems)
        {
            var answers = new List<ClashAnswer>();
            foreach (string file in Files(folder, option))
            {
                try
                {
                    ClashAnswer answer = ClashAnswer.FromJson(File.ReadAllText(file, Encoding.UTF8));
                    if (answer == null) { problems.Add(file + ": not an answer of this version."); continue; }
                    answer.Id = Path.GetFileNameWithoutExtension(file);
                    answers.Add(answer);
                }
                catch (FileNotFoundException) { } // applied or removed meanwhile
                catch (Exception ex) { problems.Add(file + ": " + ex.Message); }
            }
            return answers.OrderBy(a => a.TimeUtc).ThenBy(a => a.Id, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>The status and assignment lines of a card, the same in both programs.</summary>
    public static class CardText
    {
        public static bool IsOpen(string status)
        {
            return !string.Equals(status, "Resolved", StringComparison.OrdinalIgnoreCase) && !string.Equals(status, "Approved", StringComparison.OrdinalIgnoreCase);
        }

        public static string Status(IEnumerable<string> statuses)
        {
            List<string> all = statuses.ToList();
            var parts = new List<string>();
            foreach (string status in ClashAnswer.Statuses)
            {
                int n = all.Count(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase));
                if (n > 0) { parts.Add(n + " " + status); }
            }
            return parts.Count == 0 ? "not known" : string.Join(", ", parts);
        }

        public static string Assigned(IEnumerable<string> assigned)
        {
            var names = new List<string>();
            int nobody = 0;
            foreach (string name in assigned)
            {
                if (string.IsNullOrEmpty(name)) { nobody++; }
                else if (!names.Contains(name)) { names.Add(name); }
            }
            if (names.Count == 0) { return "nobody"; }
            string text = string.Join(", ", names.Take(3)) + (names.Count > 3 ? " and others" : "");
            return nobody > 0 ? text + " (" + nobody + " not assigned)" : text;
        }
    }

    /// <summary>
    /// What was sent to Navisworks but is not in a saved clash list yet, so that the cards show it at once. A list
    /// saved after the answer was sent wins.
    /// </summary>
    public sealed class SentAnswers
    {
        private readonly List<KeyValuePair<DateTime, ClashAnswer>> _sent = new List<KeyValuePair<DateTime, ClashAnswer>>();

        public void Add(ClashAnswer sent, DateTime utcNow) { _sent.Add(new KeyValuePair<DateTime, ClashAnswer>(utcNow, sent)); }

        public void ApplyTo(IEnumerable<ClashFeed> feeds)
        {
            foreach (ClashFeed feed in feeds)
            {
                foreach (var sent in _sent)
                {
                    ClashAnswer a = sent.Value;
                    // Lists keep whole seconds.
                    if (a.Kind == ClashAnswer.CommentKind || feed.SavedUtc >= sent.Key || !string.Equals(feed.Document, a.Document, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(feed.TestId, a.TestId, StringComparison.OrdinalIgnoreCase)) { continue; }
                    var ids = new HashSet<string>(a.Clashes.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
                    foreach (FeedCard card in feed.Cards.Concat(feed.Closed))
                    {
                        bool any = false;
                        foreach (FeedClash c in card.Items.Where(c => ids.Contains(c.Id)))
                        {
                            any = true;
                            if (a.Kind == ClashAnswer.StatusKind) { c.Status = a.Value; }
                            else { c.Assigned = a.Value; }
                        }
                        if (!any) { continue; }
                        card.Status = CardText.Status(card.Items.Select(c => c.Status));
                        card.Assigned = CardText.Assigned(card.Items.Select(c => c.Assigned));
                    }
                }
            }
        }
    }

    /// <summary>A clash as Navisworks has it now.</summary>
    public sealed class ClashNow
    {
        public string Status;
        public string Assigned;
    }

    public enum AnswerProblem { None, Changed, Gone }

    public enum AnswerChoice { Apply, Keep, Drop }

    /// <summary>One line of the list in Navisworks: clashes of one answer that can go together.</summary>
    public sealed class AnswerLine
    {
        public ClashAnswer Answer;
        public readonly List<AnswerClash> Clashes = new List<AnswerClash>();
        public AnswerProblem Problem;
        public AnswerChoice Choice;
        /// <summary>For a changed clash: what Revit showed and what Navisworks has.</summary>
        public string Seen, Now;

        public string What
        {
            get { return Clashes.Count == 1 ? Clashes[0].Name : Clashes.Count.ToString("N0", CultureInfo.InvariantCulture) + " clashes"; }
        }

        public string Note
        {
            get
            {
                if (Problem == AnswerProblem.Gone) { return "No longer in Navisworks"; }
                if (Problem == AnswerProblem.None) { return ""; }
                Func<string, string> say = v => string.IsNullOrEmpty(v) ? "nobody" : v;
                return "Changed: Revit showed " + say(Seen) + ", Navisworks has " + say(Now);
            }
        }
    }

    /// <summary>Which waiting answers can be applied as they are, and which the user has to decide.</summary>
    public static class AnswerCheck
    {
        private static bool Same(string kind, string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), kind == ClashAnswer.StatusKind ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        /// <summary>True when the value is neither what the user saw nor already what the user wants.</summary>
        public static bool Conflicts(ClashAnswer answer, AnswerClash clash, string now)
        {
            if (answer.Kind == ClashAnswer.CommentKind) { return false; }
            string seen = answer.Kind == ClashAnswer.StatusKind ? clash.SeenStatus : clash.SeenAssigned;
            return !Same(answer.Kind, now, seen) && !Same(answer.Kind, now, answer.Value);
        }

        /// <param name="answers">Oldest first.</param>
        /// <param name="read">The clashes of a test with these ids as they are now; ids that are gone are left out.</param>
        public static List<AnswerLine> Lines(IList<ClashAnswer> answers, Func<string, ICollection<string>, IDictionary<string, ClashNow>> read)
        {
            var now = new Dictionary<string, IDictionary<string, ClashNow>>(StringComparer.OrdinalIgnoreCase);
            foreach (var test in answers.GroupBy(a => a.TestId, StringComparer.OrdinalIgnoreCase))
            {
                now[test.Key] = read(test.Key, new HashSet<string>(test.SelectMany(a => a.Clashes).Select(c => c.Id), StringComparer.OrdinalIgnoreCase));
            }
            var lines = new List<AnswerLine>();
            foreach (ClashAnswer answer in answers)
            {
                var clean = new AnswerLine { Answer = answer, Choice = AnswerChoice.Apply };
                var gone = new AnswerLine { Answer = answer, Problem = AnswerProblem.Gone, Choice = AnswerChoice.Keep };
                var changed = new List<AnswerLine>();
                foreach (AnswerClash clash in answer.Clashes)
                {
                    ClashNow current;
                    if (!now[answer.TestId].TryGetValue(clash.Id, out current)) { gone.Clashes.Add(clash); continue; }
                    string value = answer.Kind == ClashAnswer.StatusKind ? current.Status : current.Assigned;
                    if (Conflicts(answer, clash, value))
                    {
                        var line = new AnswerLine
                        {
                            Answer = answer, Problem = AnswerProblem.Changed, Choice = AnswerChoice.Keep, Now = value,
                            Seen = answer.Kind == ClashAnswer.StatusKind ? clash.SeenStatus : clash.SeenAssigned
                        };
                        line.Clashes.Add(clash);
                        changed.Add(line);
                        continue;
                    }
                    clean.Clashes.Add(clash);
                    // A later answer of this round meets the value this one will write.
                    if (answer.Kind == ClashAnswer.StatusKind) { current.Status = answer.Value; }
                    else if (answer.Kind == ClashAnswer.AssignKind) { current.Assigned = answer.Value; }
                }
                if (clean.Clashes.Count > 0) { lines.Add(clean); }
                lines.AddRange(changed);
                if (gone.Clashes.Count > 0) { lines.Add(gone); }
            }
            return lines;
        }
    }
}
