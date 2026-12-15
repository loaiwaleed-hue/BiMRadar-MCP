using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private static RoutineDefinition SampleRoutine(string id)
        {
            var d = new RoutineDefinition
            {
                Id = id,
                Name = "Renumber doors",
                Description = "Numbers doors per level.\nSecond line.",
                Group = "Doors",
                Author = "loay",
                ModifiesModel = true,
                EngineVersion = "1+roslyn4.8",
                TemplateVersion = "1",
                Code = "var n = Param<int>(\"start\", 1);\r\nreturn n;\n"
            };
            d.Parameters.Add(new RoutineParameter { Name = "prefix", Type = RoutineParamType.String, Default = "D-", Description = "Text before the number" });
            d.Parameters.Add(new RoutineParameter { Name = "start", Type = RoutineParamType.Integer, Default = 1L, Min = 0, Max = 9999, Required = true });
            d.Parameters.Add(new RoutineParameter { Name = "gap", Type = RoutineParamType.LengthMm, Default = 150L });
            d.Parameters.Add(new RoutineParameter { Name = "ratio", Type = RoutineParamType.Number, Default = 0.5 });
            d.Parameters.Add(new RoutineParameter { Name = "dry", Type = RoutineParamType.Bool, Default = false });
            d.Parameters.Add(new RoutineParameter { Name = "one", Type = RoutineParamType.ElementId });
            d.Parameters.Add(new RoutineParameter { Name = "many", Type = RoutineParamType.ElementIds, Default = new List<object> { 11L, 22L } });
            d.Parameters.Add(new RoutineParameter { Name = "mode", Type = RoutineParamType.Choice, Options = new List<string> { "Level", "Room" }, Default = "Level" });
            return d;
        }

        private static RoutineStore NewStore(string root, string label, bool create, Func<DateTime> clock = null)
        {
            return new RoutineStore(root, label, create, clock ?? (() => new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc)));
        }

        private static void RegisterRoutines()
        {
            // ---------------------------------------------------------------- format

            Add("routines format: routine.json round trip keeps every field, code is separate", () =>
            {
                RoutineDefinition a = SampleRoutine("renumber-doors");
                a.Created = "2026-12-01T08:00:00Z";
                a.Updated = "2026-12-02T09:00:00Z";
                a.Icon = "door";
                string json = RoutineJson.ToJson(a);
                True(!json.Contains("Param<int>"), "code is not in routine.json");
                True(json.Contains("\"format_version\": 1"), "format version written");
                True(json.IndexOf("\"id\"", StringComparison.Ordinal) < json.IndexOf("\"parameters\"", StringComparison.Ordinal), "stable key order");
                RoutineDefinition b = RoutineJson.FromJson(json, a.Code);
                Equal(a.Id, b.Id, "id"); Equal(a.Name, b.Name, "name"); Equal(a.Description, b.Description, "description");
                Equal(a.Group, b.Group, "group"); Equal(a.Author, b.Author, "author"); Equal(a.ModifiesModel, b.ModifiesModel, "modifies_model");
                Equal(a.Created, b.Created, "created"); Equal(a.Updated, b.Updated, "updated");
                Equal(a.EngineVersion, b.EngineVersion, "engine"); Equal(a.TemplateVersion, b.TemplateVersion, "template"); Equal("door", b.Icon, "icon");
                Equal(a.Code, b.Code, "code verbatim (line endings kept)");
                Equal(a.Parameters.Count, b.Parameters.Count, "parameter count");
                for (int i = 0; i < a.Parameters.Count; i++)
                {
                    RoutineParameter x = a.Parameters[i], y = b.Parameters[i];
                    Equal(x.Name, y.Name, "param name"); Equal(x.Type, y.Type, "param type " + x.Name); Equal(x.Required, y.Required, "required " + x.Name);
                    Equal(x.Description, y.Description, "description " + x.Name); Equal(x.Min, y.Min, "min " + x.Name); Equal(x.Max, y.Max, "max " + x.Name);
                    Equal(string.Join("|", x.Options), string.Join("|", y.Options), "options " + x.Name);
                    Equal(Json.Serialize(x.Default), Json.Serialize(y.Default), "default " + x.Name);
                }
                Equal(json, RoutineJson.ToJson(b), "writing again gives the identical text");
                True(RoutineValidation.Validate(b).Count == 0, "valid");
            });

            Add("routines format: unreadable or newer files give a clear message, never another exception", () =>
            {
                string[] bad = { "", "{", "[]", "{\"id\":\"a\"}", "{\"format_version\":\"1\"}", "{\"format_version\":1,\"modifies_model\":\"yes\"}",
                    "{\"format_version\":1,\"parameters\":{}}", "{\"format_version\":1,\"parameters\":[{\"name\":\"a\",\"type\":\"color\"}]}",
                    "{\"format_version\":1,\"parameters\":[{\"type\":\"string\"}]}", "{\"format_version\":0}" };
                foreach (string b in bad) { Throws<RoutineException>(() => RoutineJson.FromJson(b, "return 1;")); }
                var ex = Throws<RoutineException>(() => RoutineJson.FromJson("{\"format_version\":2,\"id\":\"a\"}", "x"));
                True(ex.Message.Contains("newer"), "newer format named");
                var unknown = RoutineJson.FromJson("{\"format_version\":1,\"id\":\"a\",\"name\":\"A\",\"future_key\":{\"x\":1}}", "return 1;");
                Equal("a", unknown.Id, "unknown keys are ignored");
            });

            // ---------------------------------------------------------------- slugs, names, traversal

            Add("routines slugs: valid and invalid ids", () =>
            {
                foreach (string ok in new[] { "a", "renumber-doors", "x1", "2d-3d", new string('a', 64) }) { True(RoutineValidation.IsValidSlug(ok), "valid: " + ok); }
                string[] bad = { "", "A", "Renumber", "-a", "a-", "a--b", "a b", "a_b", "a.b", ".trash", "..", ".", "a/b", "a\\b", "C:", "c:x", "../x", "..\\x",
                    "con", "nul", "aux", "com1", "lpt9", new string('a', 65), "caf\u00e9", "\u0645\u0631\u062d\u0628\u0627", "a\0b", "a\nb" };
                foreach (string b in bad) { True(!RoutineValidation.IsValidSlug(b), "invalid: " + b.Replace("\0", "\\0").Replace("\n", "\\n")); }
            });

            Add("routines slugs: Slugify makes ids from names and gives empty when nothing is usable", () =>
            {
                Equal("renumber-doors", RoutineValidation.Slugify("Renumber Doors"), "words");
                Equal("fix-wall-s-2-0", RoutineValidation.Slugify("  Fix  wall's / 2.0 "), "punctuation collapses");
                Equal("", RoutineValidation.Slugify("\u062a\u0631\u0642\u064a\u0645"), "Arabic only has no slug");
                Equal("", RoutineValidation.Slugify("CON"), "reserved name");
                True(RoutineValidation.Slugify(new string('a', 100)).Length <= 64, "length capped");
            });

            Add("routines slugs: traversal ids never reach the file system", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = NewStore(Path.Combine(dir, "r"), "personal", true);
                    foreach (string bad in new[] { "..", "../evil", "..\\evil", "a/../../b", "/abs", "C:\\x", ".trash" })
                    {
                        Throws<RoutineException>(() => store.FolderFor(bad));
                        Throws<RoutineException>(() => store.Read(bad));
                        Throws<RoutineException>(() => store.MoveToTrash(bad));
                        var d = SampleRoutine("ok"); d.Id = bad;
                        Throws<RoutineException>(() => store.Save(d, true));
                    }
                    True(!Directory.Exists(Path.Combine(dir, "evil")) && !File.Exists(Path.Combine(dir, "evil")), "nothing outside the store");
                    Equal(Path.GetFullPath(Path.Combine(dir, "r", "good")), store.FolderFor("good"), "a good id is a direct child");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines validation: names, limits, duplicates, defaults", () =>
            {
                True(RoutineValidation.Validate(SampleRoutine("a")).Count == 0, "sample is valid");
                Func<Action<RoutineDefinition>, string> problems = edit =>
                {
                    RoutineDefinition d = SampleRoutine("a"); edit(d);
                    return string.Join(" | ", RoutineValidation.Validate(d).ToArray());
                };
                True(problems(d => d.Name = " ").Contains("name"), "empty name");
                True(problems(d => d.Name = "a\nb").Contains("name"), "multi-line name");
                True(problems(d => d.Name = new string('x', 81)).Contains("name"), "long name");
                True(problems(d => d.Code = "  ").Contains("code"), "empty code");
                True(problems(d => d.Created = "yesterday").Contains("created"), "bad timestamp");
                True(problems(d => d.Parameters[0].Name = "1abc").Contains("parameter name"), "name starts with a digit");
                True(problems(d => d.Parameters[0].Name = "a b").Contains("parameter name"), "name with a space");
                True(problems(d => d.Parameters[1].Name = "PREFIX").Contains("twice"), "duplicate ignoring case");
                True(problems(d => d.Parameters[7].Options.Clear()).Contains("option"), "choice without options");
                True(problems(d => d.Parameters[7].Default = "Floor").Contains("default"), "default not among the options");
                True(problems(d => d.Parameters[1].Default = 100000L).Contains("default"), "default above max");
                True(problems(d => d.Parameters[0].Min = 1).Contains("min"), "min on a string");
                True(problems(d => { d.Parameters[1].Min = 5; d.Parameters[1].Max = 1; }).Contains("larger"), "min above max");
                True(problems(d => d.Parameters[0].Options.Add("x")).Contains("options"), "options on a string");
            });

            // ---------------------------------------------------------------- store

            Add("routines store: save writes two files, reads back, leaves no temp folder", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = NewStore(Path.Combine(dir, "r"), "personal", true);
                    RoutineEntry e = store.Save(SampleRoutine("renumber-doors"), false);
                    True(e.IsValid, "valid after save: " + e.Error);
                    string folder = Path.Combine(dir, "r", "renumber-doors");
                    True(File.Exists(Path.Combine(folder, "routine.json")) && File.Exists(Path.Combine(folder, "code.cs")), "two files");
                    Equal(2, Directory.GetFiles(folder).Length, "only those two");
                    Equal("var n = Param<int>(\"start\", 1);\r\nreturn n;\n", File.ReadAllText(Path.Combine(folder, "code.cs")), "code verbatim");
                    True(!File.ReadAllBytes(Path.Combine(folder, "code.cs")).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), "no BOM");
                    Equal("2026-12-15T10:00:00Z", e.Definition.Created, "created");
                    Equal("2026-12-15T10:00:00Z", e.Definition.Updated, "updated");
                    Equal(0, Directory.GetDirectories(Path.Combine(dir, "r"), ".tmp-*").Length, "no temp folder left");
                    Equal(1, store.List().Count, "listed");
                    RoutineEntry again = store.Read("renumber-doors");
                    Equal("Renumber doors", again.Definition.Name, "read back");
                    True(store.Read("nothing-here") == null, "unknown id is null");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines store: overwrite needs the flag, keeps created, moves the old version to .trash", () =>
            {
                string dir = TempDir();
                try
                {
                    DateTime now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
                    var store = NewStore(Path.Combine(dir, "r"), "personal", true, () => now);
                    store.Save(SampleRoutine("a"), false);
                    var ex = Throws<RoutineException>(() => store.Save(SampleRoutine("a"), false));
                    True(ex.Message.Contains("overwrite"), "message names the flag");
                    now = now.AddDays(3);
                    RoutineDefinition v2 = SampleRoutine("a"); v2.Code = "return 2;"; v2.Created = "";
                    RoutineEntry e = store.Save(v2, true);
                    Equal("2026-12-15T10:00:00Z", e.Definition.Created, "created kept");
                    Equal("2026-12-18T10:00:00Z", e.Definition.Updated, "updated moved");
                    Equal("return 2;", File.ReadAllText(Path.Combine(dir, "r", "a", "code.cs")), "new code");
                    string[] trash = Directory.GetDirectories(Path.Combine(dir, "r", ".trash"));
                    Equal(1, trash.Length, "old version kept");
                    True(File.ReadAllText(Path.Combine(trash[0], "code.cs")).Contains("Param<int>"), "old code intact in the trash");
                    Equal(1, store.List().Count, ".trash is not listed as a routine");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines store: an invalid routine is refused and nothing is written", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = NewStore(Path.Combine(dir, "r"), "personal", true);
                    RoutineDefinition d = SampleRoutine("a"); d.Name = "";
                    Throws<RoutineException>(() => store.Save(d, false));
                    Equal(0, store.List().Count, "nothing saved");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines store: corrupt routines are listed with an error, never thrown", () =>
            {
                string dir = TempDir();
                try
                {
                    string root = Path.Combine(dir, "r");
                    var store = NewStore(root, "personal", true);
                    store.Save(SampleRoutine("good"), false);
                    Directory.CreateDirectory(Path.Combine(root, "bad-json")); File.WriteAllText(Path.Combine(root, "bad-json", "routine.json"), "{ nope"); File.WriteAllText(Path.Combine(root, "bad-json", "code.cs"), "return 1;");
                    Directory.CreateDirectory(Path.Combine(root, "no-code")); File.WriteAllText(Path.Combine(root, "no-code", "routine.json"), RoutineJson.ToJson(SampleRoutine("no-code")));
                    Directory.CreateDirectory(Path.Combine(root, "empty"));
                    Directory.CreateDirectory(Path.Combine(root, "Not A Slug")); File.WriteAllText(Path.Combine(root, "Not A Slug", "routine.json"), "{}");
                    Directory.CreateDirectory(Path.Combine(root, "renamed")); File.WriteAllText(Path.Combine(root, "renamed", "routine.json"), RoutineJson.ToJson(SampleRoutine("other"))); File.WriteAllText(Path.Combine(root, "renamed", "code.cs"), "return 1;");
                    Directory.CreateDirectory(Path.Combine(root, "invalid")); var inv = SampleRoutine("invalid"); inv.Name = ""; File.WriteAllText(Path.Combine(root, "invalid", "routine.json"), RoutineJson.ToJson(inv)); File.WriteAllText(Path.Combine(root, "invalid", "code.cs"), "return 1;");
                    Directory.CreateDirectory(Path.Combine(root, ".hidden"));
                    File.WriteAllText(Path.Combine(root, "stray-file.txt"), "x");

                    IList<RoutineEntry> all = store.List();
                    Equal(7, all.Count, "good + 6 broken, hidden folder and stray file ignored");
                    Dictionary<string, RoutineEntry> by = all.ToDictionary(x => x.Id);
                    True(by["good"].IsValid, "good is valid");
                    True(by["bad-json"].Error.Contains("not valid JSON"), "bad json: " + by["bad-json"].Error);
                    True(by["no-code"].Error.Contains("code.cs"), "missing code");
                    True(by["empty"].Error.Contains("routine.json"), "missing meta");
                    True(by["Not A Slug"].Error.Contains("folder name"), "bad folder name");
                    True(by["renamed"].Error.Contains("does not match"), "id mismatch");
                    True(by["invalid"].Error.Contains("name"), "validation problem reported");
                    True(store.Read("bad-json").Error != null, "Read also returns the error");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines store: delete moves the folder to .trash with a timestamp, twice in one second is fine", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = NewStore(Path.Combine(dir, "r"), "personal", true);
                    store.Save(SampleRoutine("a"), false);
                    string t1 = store.MoveToTrash("a");
                    True(!Directory.Exists(Path.Combine(dir, "r", "a")), "gone from the store");
                    True(Directory.Exists(t1) && t1.Contains(".trash"), "in the trash");
                    True(Path.GetFileName(t1).StartsWith("a-20261215-100000", StringComparison.Ordinal), "timestamped: " + Path.GetFileName(t1));
                    True(File.Exists(Path.Combine(t1, "routine.json")) && File.Exists(Path.Combine(t1, "code.cs")), "contents intact");
                    Equal(0, store.List().Count, "not listed any more");
                    store.Save(SampleRoutine("a"), false);
                    string t2 = store.MoveToTrash("a");
                    True(t1 != t2 && Directory.Exists(t1) && Directory.Exists(t2), "both versions kept");
                    Throws<RoutineException>(() => store.MoveToTrash("a"));
                }
                finally { Directory.Delete(dir, true); }
            });

            // ---------------------------------------------------------------- stores: team, merge, labels, read-only

            Add("routines catalog: same id in both stores is listed twice with labels, personal never overrides team", () =>
            {
                string dir = TempDir();
                try
                {
                    var personal = NewStore(Path.Combine(dir, "p"), "personal", true);
                    var team = NewStore(Path.Combine(dir, "t"), "team", false);
                    Directory.CreateDirectory(team.Root);
                    RoutineDefinition mine = SampleRoutine("shared-id"); mine.Name = "Mine"; mine.Group = "B";
                    RoutineDefinition theirs = SampleRoutine("shared-id"); theirs.Name = "Theirs"; theirs.Group = "A";
                    RoutineDefinition only = SampleRoutine("only-team"); only.Name = "Only team"; only.Group = "A";
                    personal.Save(mine, false); team.Save(theirs, false); team.Save(only, false);
                    var cat = new RoutineCatalog(personal, team, null);

                    IList<RoutineEntry> all = cat.List();
                    Equal(3, all.Count, "three entries");
                    Equal(2, all.Count(x => x.Id == "shared-id"), "both copies of the shared id");
                    Equal("team", all.Single(x => x.Definition.Name == "Theirs").Store, "labelled team");
                    Equal("personal", all.Single(x => x.Definition.Name == "Mine").Store, "labelled personal");
                    Equal("Only team", all[0].Definition.Name, "sorted by group then name (A: Only team, Theirs; B: Mine)");

                    var ex = Throws<RoutineException>(() => cat.Find("shared-id", null));
                    True(ex.Message.Contains("both"), "ambiguous without a store");
                    Equal("Mine", cat.Find("shared-id", "personal").Definition.Name, "personal on request");
                    Equal("Theirs", cat.Find("shared-id", "team").Definition.Name, "team on request");
                    Equal("Only team", cat.Find("only-team", null).Definition.Name, "unique id needs no store");
                    True(cat.Find("missing", null) == null, "missing is null");
                    Throws<RoutineException>(() => cat.StoreByName("cloud"));
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines catalog: no team folder configured, or the folder is missing", () =>
            {
                string dir = TempDir();
                try
                {
                    var personal = NewStore(Path.Combine(dir, "p"), "personal", true);
                    var none = new RoutineCatalog(personal, null, null);
                    Equal(0, none.Notes().Count, "no notes without a team folder");
                    Throws<RoutineException>(() => none.StoreByName("team"));

                    var missing = NewStore(Path.Combine(dir, "nope"), "team", false);
                    var cat = new RoutineCatalog(personal, missing, null);
                    Equal(0, cat.List().Count, "listing a missing team folder does not throw");
                    True(cat.Notes().Single().Contains("not found"), "a note says so");
                    string reason;
                    True(!missing.IsWritable(out reason) && reason.Contains("does not exist"), "not writable: " + reason);
                    True(!Directory.Exists(missing.Root), "a team folder is never created for you");
                    Throws<RoutineException>(() => missing.Save(SampleRoutine("a"), false));
                    True(new RoutineCatalog(personal, null, "teamRoutinesFolder must be a text").Notes().Count == 1, "settings problem is a note");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines catalog: read-only team folder is detected, readable, and refuses save and delete", () =>
            {
                if (OperatingSystem.IsWindows()) { return; }   // the Unix permission bits used below do not exist on Windows; Windows ACLs use the same probe
                string dir = TempDir();
                string teamRoot = Path.Combine(dir, "t");
                try
                {
                    var writable = NewStore(teamRoot, "team", false);
                    Directory.CreateDirectory(teamRoot);
                    writable.Save(SampleRoutine("a"), false);
                    True(writable.IsWritable(), "writable at first");
                    Equal(1, writable.List().Count, "one routine");

                    File.SetUnixFileMode(teamRoot, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                    var ro = NewStore(teamRoot, "team", false);
                    if (ro.IsWritable()) { return; }   // running as root: permission bits do not apply, nothing to prove here
                    string reason;
                    True(!ro.IsWritable(out reason) && reason.Contains("no write access"), "probe says read-only: " + reason);
                    IList<RoutineEntry> list = ro.List();
                    Equal(1, list.Count, "still readable");
                    True(!list[0].StoreWritable, "entries say the store is read-only");
                    Throws<RoutineException>(() => ro.Save(SampleRoutine("b"), false));
                    Throws<RoutineException>(() => ro.Save(SampleRoutine("a"), true));
                    Throws<RoutineException>(() => ro.MoveToTrash("a"));
                    True(Directory.Exists(Path.Combine(teamRoot, "a")), "routine untouched");
                    Equal(0, Directory.GetFiles(teamRoot, ".write-test-*").Length, "probe leaves no file");
                }
                finally
                {
                    try { File.SetUnixFileMode(teamRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch (Exception) { }
                    Directory.Delete(dir, true);
                }
            });

            Add("routines catalog: personal store is created on first use, probe leaves nothing behind", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = NewStore(Path.Combine(dir, "a", "b", "routines"), "personal", true);
                    True(!store.RootExists, "not there yet");
                    Equal(0, store.List().Count, "empty list does not create it");
                    True(store.IsWritable(), "probe creates the folder");
                    Equal(0, Directory.GetFileSystemEntries(store.Root).Length, "probe file removed");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("routines catalog: FromSettings picks the personal root and the team folder", () =>
            {
                string dir = TempDir();
                try
                {
                    var s = new McpSettings(false, false, false, false, null, "P", Path.Combine(dir, "team"), null);
                    var cat = RoutineCatalog.FromSettings(s, Path.Combine(dir, "mine"), null);
                    Equal(Path.Combine(dir, "mine"), cat.Personal.Root, "personal root");
                    Equal(Path.Combine(dir, "team"), cat.TeamStore.Root, "team root");
                    True(!RoutineCatalog.FromSettings(new McpSettings(false, false, false, false, null, "P"), dir, null).HasTeam, "no team without the setting");
                    True(RoutineStore.DefaultPersonalRoot().EndsWith(Path.Combine("BIMRadar", "Mcp", "routines"), StringComparison.Ordinal), "default personal path");
                }
                finally { Directory.Delete(dir, true); }
            });

            // ---------------------------------------------------------------- settings

            Add("routines settings: teamRoutinesFolder is optional and old files behave as before", () =>
            {
                string dir = TempDir();
                try
                {
                    string path = Path.Combine(dir, "settings.json");
                    File.WriteAllText(path, "{\"allowWrites\":true,\"allowDelete\":false,\"allowRunCode\":true,\"allowExportOverwrite\":false}");
                    McpSettings old = new SettingsStore(path).Load();
                    True(old.AllowWrites && old.AllowRunCode && old.Problem == null, "old file loads as before");
                    True(old.TeamRoutinesFolder == null && old.TeamFolderProblem == null, "no team folder");

                    File.WriteAllText(path, "{\"allowRunCode\":true,\"teamRoutinesFolder\":\"\\\\\\\\server\\\\share\\\\routines\"}");
                    McpSettings s = new SettingsStore(path).Load();
                    Equal("\\\\server\\share\\routines", s.TeamRoutinesFolder, "path read");
                    True(s.Describe().Contains("teamRoutinesFolder"), "status text shows it");

                    File.WriteAllText(path, "{\"allowRunCode\":true,\"teamRoutinesFolder\":\"  \"}");
                    True(new SettingsStore(path).Load().TeamRoutinesFolder == null, "blank means none");

                    File.WriteAllText(path, "{\"allowRunCode\":true,\"teamRoutinesFolder\":5}");
                    McpSettings bad = new SettingsStore(path).Load();
                    True(bad.AllowRunCode, "a bad team folder does not close the gates");
                    True(bad.TeamRoutinesFolder == null && bad.TeamFolderProblem != null, "problem reported");
                }
                finally { Directory.Delete(dir, true); }
            });

            // ---------------------------------------------------------------- parameter conversion

            Add("routines parameters: values are converted per type", () =>
            {
                RoutineDefinition d = SampleRoutine("a");
                var given = new Dictionary<string, object>
                {
                    { "prefix", "X-" }, { "start", 5.0 }, { "gap", "300" }, { "ratio", 2L }, { "dry", "TRUE" },
                    { "one", "123" }, { "many", "1, 2;3" }, { "mode", "room" }
                };
                BindResult r = ParameterBinder.Bind(d.Parameters, given);
                True(r.Ok, string.Join("; ", r.Errors.ToArray()));
                Equal("X-", r.Values["prefix"], "string");
                True(r.Values["start"] is long && (long)r.Values["start"] == 5, "integer from a whole double");
                True(r.Values["ratio"] is double && (double)r.Values["ratio"] == 2.0, "number is double");
                Equal(true, r.Values["dry"], "bool from text");
                Equal(123L, r.Values["one"], "element id from text");
                Equal("1,2,3", string.Join(",", ((List<object>)r.Values["many"]).Select(x => x.ToString()).ToArray()), "id list from text");
                Equal("Room", r.Values["mode"], "choice returns the canonical option");
                Equal(300.0 / 304.8, (double)r.Values["gap"], "length_mm arrives in feet");
                True(r.Defaulted.Count == 0, "nothing defaulted");
            });

            Add("routines parameters: defaults fill in, required ones must be given, unknown names are refused", () =>
            {
                RoutineDefinition d = SampleRoutine("a");
                BindResult r = ParameterBinder.Bind(d.Parameters, new Dictionary<string, object>());
                True(r.Ok, "defaults satisfy everything: " + string.Join("; ", r.Errors.ToArray()));
                Equal("D-", r.Values["prefix"], "default string");
                Equal(1L, r.Values["start"], "default integer");
                Equal(150.0 / 304.8, (double)r.Values["gap"], "default length converted too");
                Equal(2, ((List<object>)r.Values["many"]).Count, "default id list");
                True(!r.Values.ContainsKey("one"), "no value and no default: left out");
                True(r.Defaulted.Contains("prefix"), "reported as defaulted");

                d.Parameters[1].Default = null;   // start is required
                BindResult missing = ParameterBinder.Bind(d.Parameters, null);
                True(!missing.Ok && missing.Errors.Single().Contains("required parameter 'start'"), "required missing: " + string.Join("; ", missing.Errors.ToArray()));
                BindResult nullGiven = ParameterBinder.Bind(d.Parameters, new Dictionary<string, object> { { "start", null } });
                True(!nullGiven.Ok, "null counts as not given");

                BindResult unknown = ParameterBinder.Bind(d.Parameters, new Dictionary<string, object> { { "start", 1L }, { "strat", 2L } });
                True(!unknown.Ok && unknown.Errors.Any(e => e.Contains("unknown parameter 'strat'")), "typo caught");
                BindResult none = ParameterBinder.Bind(new List<RoutineParameter>(), new Dictionary<string, object> { { "x", 1L } });
                True(!none.Ok && none.Errors[0].Contains("no parameters"), "routine without parameters");
            });

            Add("routines parameters: bad values are rejected with the parameter name", () =>
            {
                RoutineDefinition d = SampleRoutine("a");
                Action<string, object, string> bad = (name, value, expect) =>
                {
                    BindResult r = ParameterBinder.Bind(d.Parameters, new Dictionary<string, object> { { name, value } });
                    True(!r.Ok, name + " = " + value + " must fail");
                    True(r.Errors.Any(e => e.Contains("'" + name + "'") && e.Contains(expect)), name + ": " + string.Join("; ", r.Errors.ToArray()));
                };
                bad("start", 1.5, "whole number");
                bad("start", "abc", "whole number");
                bad("start", -1L, "at least 0");
                bad("start", 10000L, "at most 9999");
                bad("ratio", "NaN", "number");
                bad("ratio", true, "number");
                bad("gap", "tall", "millimetres");
                bad("dry", "yes", "true or false");
                bad("dry", 1L, "true or false");
                bad("one", "12x", "element id");
                bad("one", 1.5, "element id");
                bad("many", new List<object> { 1L, "x" }, "element ids");
                bad("many", new Dictionary<string, object>(), "list of element ids");
                bad("mode", "Floor", "not one of: Level, Room");
                bad("mode", 3L, "one of");
                bad("prefix", new List<object>(), "text");
                True(!ParameterBinder.Bind(d.Parameters, new Dictionary<string, object> { { "ratio", "1,5" } }).Ok, "comma is not a decimal separator");
                True(ParameterBinder.Bind(d.Parameters, new Dictionary<string, object> { { "ratio", "1.5" } }).Ok, "dot is");
            });

            Add("routines parameters: several errors are reported together", () =>
            {
                RoutineDefinition d = SampleRoutine("a");
                BindResult r = ParameterBinder.Bind(d.Parameters, new Dictionary<string, object> { { "start", "x" }, { "dry", "maybe" }, { "zzz", 1L } });
                Equal(3, r.Errors.Count, "start, dry and the unknown name");
            });
        }
    }
}
