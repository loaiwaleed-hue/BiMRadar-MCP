using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Tests
{
    /// <summary>T10: the Revit-free logic behind the Routines dropdown, the parameter dialog and the Manage window.</summary>
    internal static partial class Program
    {
        private static RoutineEntry MenuEntry(string store, string id, string name, string group, bool modifies = false, string description = "", int parameters = 0)
        {
            var d = new RoutineDefinition { Id = id, Name = name, Group = group, ModifiesModel = modifies, Description = description, Code = "return 1;" };
            for (int i = 0; i < parameters; i++) { d.Parameters.Add(new RoutineParameter { Name = "p" + i }); }
            return new RoutineEntry { Store = store, Id = id, Definition = d, StoreWritable = true };
        }

        private static string TextAt(RoutineMenu m, int i) { return m.Slots[i].Text; }

        private static void RegisterRoutineUi()
        {
            // ---------------------------------------------------------------- menu: slot assignment

            Add("menu: sorted by group then name, ignoring case; groups get heading rows; the pool is always full length", () =>
            {
                var list = new List<RoutineEntry>
                {
                    MenuEntry("personal", "z-last", "Zeta", "Walls"),
                    MenuEntry("personal", "b-doors", "beta doors", "Doors"),
                    MenuEntry("personal", "a-doors", "Alpha doors", "doors"),
                    MenuEntry("personal", "m", "Mid", "")
                };
                RoutineMenu m = RoutineMenuBuilder.Build(list, 50);
                Equal(50, m.Slots.Count, "pool length");
                // groups: Doors (2), General (1), Walls (1) -> 3 headings + 4 routines = 7 used
                Equal(MenuSlotKind.Header, m.Slots[0].Kind, "heading first");
                True(!m.Slots[0].Enabled, "headings are disabled");
                Equal("Alpha doors", TextAt(m, 1), "first doors routine");
                Equal("beta doors", TextAt(m, 2), "second doors routine");
                Equal(MenuSlotKind.Header, m.Slots[3].Kind, "General heading");
                Equal("Mid", TextAt(m, 4), "general routine");
                Equal(MenuSlotKind.Header, m.Slots[5].Kind, "Walls heading");
                Equal("Zeta", TextAt(m, 6), "walls routine");
                for (int i = 7; i < 50; i++) { Equal(MenuSlotKind.Empty, m.Slots[i].Kind, "slot " + i + " empty"); }
                Equal(4, m.ShownRoutines, "shown");
                Equal(0, m.NotShown, "none hidden");
                True(!m.ShowMore, "no More item");
            });

            Add("menu: one group only means no heading rows", () =>
            {
                RoutineMenu m = RoutineMenuBuilder.Build(new[] { MenuEntry("personal", "a", "A", ""), MenuEntry("personal", "b", "B", "general") }, 10);
                Equal(MenuSlotKind.Routine, m.Slots[0].Kind, "first row is a routine");
                Equal("A", TextAt(m, 0), "A");
                Equal("B", TextAt(m, 1), "B");
                Equal(MenuSlotKind.Empty, m.Slots[2].Kind, "rest empty");
            });

            Add("menu: same input in any order gives the same slots (stable across refreshes)", () =>
            {
                var list = new List<RoutineEntry>();
                for (int i = 0; i < 12; i++) { list.Add(MenuEntry(i % 3 == 0 ? "team" : "personal", "r" + i, "Routine " + (i % 5), i % 2 == 0 ? "Even" : "Odd")); }
                RoutineMenu first = RoutineMenuBuilder.Build(list, 50);
                var shuffled = list.OrderBy(e => e.Id.GetHashCode() * 31 + e.Id.Length).Reverse().ToList();
                RoutineMenu second = RoutineMenuBuilder.Build(shuffled, 50);
                RoutineMenu third = RoutineMenuBuilder.Build(list, 50);
                for (int i = 0; i < 50; i++)
                {
                    Equal(first.Slots[i].Key, second.Slots[i].Key, "slot " + i + " key after reorder");
                    Equal(first.Slots[i].Text, second.Slots[i].Text, "slot " + i + " text after reorder");
                    Equal(first.Slots[i].Key, third.Slots[i].Key, "slot " + i + " key on refresh");
                }
            });

            Add("menu: adding a routine moves only what sorts after it; a removed one frees its row", () =>
            {
                var a = MenuEntry("personal", "a", "Alpha", "");
                var c = MenuEntry("personal", "c", "Charlie", "");
                RoutineMenu before = RoutineMenuBuilder.Build(new[] { a, c }, 10);
                Equal("personal/a", before.Slots[0].Key, "a first");
                Equal("personal/c", before.Slots[1].Key, "c second");
                RoutineMenu added = RoutineMenuBuilder.Build(new[] { a, c, MenuEntry("personal", "b", "Bravo", "") }, 10);
                Equal("personal/a", added.Slots[0].Key, "a unchanged");
                Equal("personal/b", added.Slots[1].Key, "b inserted in order");
                Equal("personal/c", added.Slots[2].Key, "c shifted down");
                RoutineMenu removed = RoutineMenuBuilder.Build(new[] { c }, 10);
                Equal("personal/c", removed.Slots[0].Key, "c moves up");
                Equal(MenuSlotKind.Empty, removed.Slots[1].Kind, "freed row is empty");
                Equal(1, removed.Find("personal/c").Index + 1, "Find returns the slot");
                True(removed.Find("personal/a") == null, "removed routine is not found");
            });

            Add("menu: the same id (or name) in both stores is labelled with its store, unique ones are not", () =>
            {
                var list = new List<RoutineEntry>
                {
                    MenuEntry("personal", "doors", "Number doors", "Doors"),
                    MenuEntry("team", "doors", "Number doors", "Doors"),
                    MenuEntry("team", "other-id", "Number doors", "Doors"),
                    MenuEntry("team", "unique", "Only here", "Doors")
                };
                RoutineMenu m = RoutineMenuBuilder.Build(list, 20);
                var texts = m.Slots.Where(s => s.IsRoutine).Select(s => s.Text).ToList();
                True(texts.Contains("Number doors (personal)"), "personal copy labelled");
                True(texts.Contains("Number doors (team)"), "team copy labelled");
                True(texts.Contains("Only here"), "unique one has no label");
                Equal(2, texts.Count(t => t == "Number doors (team)"), "both team rows labelled (same name as the personal one)");
                Equal("personal/doors", m.Slots.First(s => s.IsRoutine).Key, "personal sorts before team");
            });

            Add("menu: damaged routines are not offered", () =>
            {
                var bad = new RoutineEntry { Store = "personal", Id = "broken", Error = "routine.json is missing" };
                RoutineMenu m = RoutineMenuBuilder.Build(new[] { bad, MenuEntry("personal", "ok", "Fine", "") }, 5);
                Equal(1, m.ShownRoutines, "only the valid one");
                Equal("Fine", TextAt(m, 0), "valid first");
            });

            Add("menu: more routines than slots shows what fits, counts the rest, never leaves a heading without a routine", () =>
            {
                var list = new List<RoutineEntry>();
                for (int i = 0; i < 9; i++) { list.Add(MenuEntry("personal", "a" + i, "A" + i, "Alpha")); }
                list.Add(MenuEntry("personal", "z", "Z", "Zulu"));
                // 10 routines, 2 groups: needs 12 rows. A pool of 11 fits 9 + heading + heading? Alpha heading + 9 = 10; Zulu heading + Z = 2 more (12) does not fit
                RoutineMenu m = RoutineMenuBuilder.Build(list, 11);
                Equal(9, m.ShownRoutines, "nine shown");
                Equal(1, m.NotShown, "one not shown");
                True(m.ShowMore, "More item shown");
                True(m.MoreText.Contains("1 not shown"), "More text says how many: " + m.MoreText);
                Equal(MenuSlotKind.Empty, m.Slots[10].Kind, "the lone heading row stays empty, not an orphan heading");
                RoutineMenu tight = RoutineMenuBuilder.Build(list, 3);
                Equal(2, tight.ShownRoutines, "a pool of 3: heading + 2 routines");
                Equal(8, tight.NotShown, "the rest counted");
            });

            Add("menu: fifty routines in one group fill exactly fifty slots and a fifty-first goes to More", () =>
            {
                var list = new List<RoutineEntry>();
                for (int i = 0; i < 51; i++) { list.Add(MenuEntry("personal", "r" + i.ToString("00"), "R" + i.ToString("00"), "")); }
                RoutineMenu m = RoutineMenuBuilder.Build(list, RoutineMenu.DefaultSlots);
                Equal(50, m.ShownRoutines, "pool full");
                Equal(1, m.NotShown, "one more");
                Equal("R49", TextAt(m, 49), "last slot");
            });

            Add("menu: long names are shortened, tooltips say read-only or changes the model and the store", () =>
            {
                string longName = new string('x', 80);
                RoutineMenu m = RoutineMenuBuilder.Build(new[]
                {
                    MenuEntry("personal", "a", longName, "", false, "Counts doors.", 2),
                    MenuEntry("team", "b", "Writer", "", true)
                }, 5);
                MenuSlot longRow = m.Slots.First(x => x.Id == "a");
                MenuSlot writer = m.Slots.First(x => x.Id == "b");
                True(longRow.Text.Length <= 60, "text shortened");
                True(longRow.Tooltip.Contains("Counts doors."), "description in tooltip");
                True(longRow.Tooltip.Contains("Read-only"), "read-only noted");
                True(longRow.Tooltip.Contains("2 value(s)"), "parameter count noted");
                True(writer.Tooltip.Contains("Changes the model"), "modifying noted");
                True(writer.ModifiesModel, "flag kept");
                True(writer.Tooltip.Contains("team"), "store noted");
            });

            Add("menu: slot lookup by index is bounds-safe", () =>
            {
                RoutineMenu m = RoutineMenu.Empty(3);
                True(m.At(-1) == null && m.At(3) == null, "outside the pool gives null");
                Equal(MenuSlotKind.Empty, m.At(2).Kind, "inside is an empty slot");
            });

            Add("menu: the generated command file has exactly one class per slot, numbered 00..N-1, each running its own slot", () =>
            {
                string dir = AppContext.BaseDirectory;
                string root = null;
                for (int i = 0; i < 12 && dir != null; i++, dir = Path.GetDirectoryName(dir))
                {
                    if (File.Exists(Path.Combine(dir, "CONTEXT.md"))) { root = dir; break; }
                }
                True(root != null, "repository root found from the test folder");
                string text = File.ReadAllText(Path.Combine(root, "src", "BIMRadar.Mcp.Revit", "UI", "Routines", "RoutineSlotCommands.cs"));
                var classes = System.Text.RegularExpressions.Regex.Matches(text, @"public sealed class RoutineSlot(\d\d) : IExternalCommand");
                Equal(RoutineMenu.DefaultSlots, classes.Count, "one command class per slot (run tools/gen_routine_slots.py after changing DefaultSlots)");
                for (int i = 0; i < classes.Count; i++)
                {
                    Equal(i.ToString("00"), classes[i].Groups[1].Value, "class " + i + " is numbered in order");
                    True(text.Contains("RoutineLauncher.RunSlot(commandData.Application, " + i + ");"), "class " + i + " runs slot " + i);
                    True(text.Contains("typeof(RoutineSlot" + i.ToString("00") + ")"), "class " + i + " is in the type pool");
                }
                True(text.Contains("[Transaction(TransactionMode.Manual)]"), "slot commands may open transactions");
            });

            // ---------------------------------------------------------------- manage: search

            Add("search: every word must match name, id, group, description, author, store or error, ignoring case", () =>
            {
                var a = MenuEntry("personal", "renumber-doors", "Renumber doors", "Doors", false, "Numbers by level");
                var b = MenuEntry("team", "wall-report", "Wall report", "Walls", false, "Lists walls by LEVEL");
                var broken = new RoutineEntry { Store = "personal", Id = "bad-one", Error = "code.cs is missing" };
                var all = new List<RoutineEntry> { a, b, broken };
                Equal(3, RoutineSearch.Filter(all, "").Count, "empty query lists everything");
                Equal(2, RoutineSearch.Filter(all, "level").Count, "description match");
                Equal(1, RoutineSearch.Filter(all, "level walls").Count, "all words must match");
                Equal(1, RoutineSearch.Filter(all, "TEAM").Count, "store matches");
                Equal(1, RoutineSearch.Filter(all, "missing").Count, "error text matches so a damaged routine can be found");
                Equal(0, RoutineSearch.Filter(all, "nothing like this").Count, "no match");
            });

            // ---------------------------------------------------------------- parameter input

            Add("input: numbers accept Arabic-Indic digits, an Arabic or comma decimal separator and a typographic minus", () =>
            {
                Equal("123", ParameterInput.NormalizeNumber("\u0661\u0662\u0663"), "Arabic-Indic digits");
                Equal("45", ParameterInput.NormalizeNumber("\u06F4\u06F5"), "Persian digits");
                Equal("1.5", ParameterInput.NormalizeNumber("1,5"), "decimal comma");
                Equal("1.5", ParameterInput.NormalizeNumber("\u0661\u066B\u0665"), "Arabic decimal separator");
                Equal("1500", ParameterInput.NormalizeNumber("1\u066C500"), "Arabic thousands separator dropped");
                Equal("-3", ParameterInput.NormalizeNumber("\u22123"), "typographic minus");
                Equal("1,500.5", ParameterInput.NormalizeNumber("1,500.5"), "a dot and a comma together are left alone (the binder then refuses it)");
                Equal("2.5", ParameterInput.NormalizeNumber("  2.5  "), "spaces trimmed");
            });

            Add("input: each type is read, converted and range-checked like run_routine does", () =>
            {
                var integer = new RoutineParameter { Name = "start", Type = RoutineParamType.Integer, Min = 1, Max = 9999 };
                var length = new RoutineParameter { Name = "gap", Type = RoutineParamType.LengthMm, Max = 5000 };
                var number = new RoutineParameter { Name = "ratio", Type = RoutineParamType.Number };
                var choice = new RoutineParameter { Name = "mode", Type = RoutineParamType.Choice, Options = new List<string> { "Level", "Room" } };
                var flag = new RoutineParameter { Name = "dry", Type = RoutineParamType.Bool };
                var ids = new RoutineParameter { Name = "ids", Type = RoutineParamType.ElementIds };
                var one = new RoutineParameter { Name = "one", Type = RoutineParamType.ElementId };
                object v; string e;

                True(ParameterInput.TryRead(integer, "\u0665", out v, out e) && "5".Equals(v), "integer from Arabic digit");
                True(!ParameterInput.TryRead(integer, "0", out v, out e) && e.Contains("at least 1"), "below the minimum: " + e);
                True(!ParameterInput.TryRead(integer, "2.5", out v, out e), "not a whole number");
                True(ParameterInput.TryRead(length, "300", out v, out e) && "300".Equals(v), "length stays text in mm for the binder");
                True(!ParameterInput.TryRead(length, "6000", out v, out e) && e.Contains("5000"), "length range in mm: " + e);
                True(ParameterInput.TryRead(number, "1,25", out v, out e) && "1.25".Equals(v), "decimal comma");
                True(ParameterInput.TryRead(choice, "room", out v, out e) && "room".Equals(v), "choice accepted case-insensitively (binder gives the canonical spelling)");
                True(!ParameterInput.TryRead(choice, "Wall", out v, out e) && e.Contains("Level"), "unknown option lists the options");
                True(ParameterInput.TryRead(flag, true, out v, out e) && true.Equals(v), "bool true");
                True(ParameterInput.TryRead(flag, false, out v, out e) && false.Equals(v), "bool false is a given value");
                True(ParameterInput.TryRead(ids, "11, 22;33\n44", out v, out e), "id list separators");
                True(ParameterInput.TryRead(ids, "\u0661\u0662\u060C \u0663", out v, out e), "Arabic digits and Arabic comma in id list");
                True(!ParameterInput.TryRead(ids, "11, x", out v, out e) && e.Contains("not an element id"), "bad id: " + e);
                True(ParameterInput.TryRead(one, "42", out v, out e), "single id");
                True(!ParameterInput.TryRead(one, "4 2", out v, out e), "two numbers are not one id");

                // the value the dialog passes on goes through the same binder as run_routine
                BindResult bound = ParameterBinder.Bind(new List<RoutineParameter> { length, ids }, new Dictionary<string, object> { { "gap", "300" }, { "ids", "11, 22" } });
                True(bound.Ok, "binder accepts the dialog's output");
                True(Math.Abs((double)bound.Values["gap"] - 300.0 / 304.8) < 1e-12, "mm converted to feet");
                Equal(2, ((List<object>)bound.Values["ids"]).Count, "two ids");
            });

            Add("input: an empty box is 'not given' for numbers and ids, an empty text for strings, and required ones must be filled", () =>
            {
                var text = new RoutineParameter { Name = "prefix", Type = RoutineParamType.String, Default = "D-" };
                var reqText = new RoutineParameter { Name = "must", Type = RoutineParamType.String, Required = true };
                var num = new RoutineParameter { Name = "n", Type = RoutineParamType.Integer, Default = 3L };
                var reqNum = new RoutineParameter { Name = "r", Type = RoutineParamType.Integer, Required = true };
                var reqChoice = new RoutineParameter { Name = "c", Type = RoutineParamType.Choice, Required = true, Options = new List<string> { "A" } };
                object v; string e;
                True(ParameterInput.TryRead(text, "", out v, out e) && "".Equals(v), "a default text can be cleared on purpose");
                True(!ParameterInput.TryRead(reqText, "  ", out v, out e) && e == "required", "required text");
                True(ParameterInput.TryRead(num, "", out v, out e) && v == null, "empty number: the default applies");
                True(!ParameterInput.TryRead(reqNum, "", out v, out e) && e == "required", "required number");
                True(!ParameterInput.TryRead(reqChoice, "", out v, out e) && e == "required", "required choice");

                Dictionary<string, object> given; Dictionary<string, string> errors;
                bool ok = ParameterInput.ReadAll(new List<RoutineParameter> { text, reqNum, num },
                    new Dictionary<string, object> { { "prefix", "X-" }, { "r", "" } }, out given, out errors);
                True(!ok, "one bad field fails the whole read");
                Equal(1, errors.Count, "one error");
                True(errors.ContainsKey("r"), "named by parameter");
                Equal("X-", given["prefix"], "good fields are still returned");
                True(!given.ContainsKey("n"), "an unfilled optional number is left out");
            });

            Add("input: initial field text comes from the saved value, else the default, and ignores a saved value that no longer fits", () =>
            {
                var integer = new RoutineParameter { Name = "start", Type = RoutineParamType.Integer, Default = 1L, Min = 1, Max = 10 };
                var length = new RoutineParameter { Name = "gap", Type = RoutineParamType.LengthMm, Default = 150.5 };
                var ids = new RoutineParameter { Name = "ids", Type = RoutineParamType.ElementIds, Default = new List<object> { 7L, 8L } };
                var flag = new RoutineParameter { Name = "dry", Type = RoutineParamType.Bool, Default = true };
                Equal("1", ParameterInput.InitialText(integer, null), "default");
                Equal("5", ParameterInput.InitialText(integer, "5"), "saved wins");
                Equal("1", ParameterInput.InitialText(integer, "50"), "saved but now out of range: default");
                Equal("150.5", ParameterInput.InitialText(length, null), "double default with a dot");
                Equal("7, 8", ParameterInput.InitialText(ids, null), "list default");
                True(ParameterInput.InitialBool(flag, null), "bool default true");
                True(!ParameterInput.InitialBool(flag, false), "saved false wins");
                Equal("mm, at most 5", ParameterInput.Hint(new RoutineParameter { Type = RoutineParamType.LengthMm, Max = 5 }), "hint");
                Equal("1, 2, 3", ParameterInput.IdsToText(new long[] { 1, 2, 3 }), "ids from the selection");
            });

            // ---------------------------------------------------------------- saved defaults

            Add("defaults: values are remembered per routine and reloaded; other routines are not affected", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = new RoutineDefaults(Path.Combine(dir, "sub", "routine-defaults.json"));
                    var defs = new List<RoutineParameter>
                    {
                        new RoutineParameter { Name = "prefix", Type = RoutineParamType.String },
                        new RoutineParameter { Name = "start", Type = RoutineParamType.Integer },
                        new RoutineParameter { Name = "dry", Type = RoutineParamType.Bool },
                        new RoutineParameter { Name = "gap", Type = RoutineParamType.LengthMm }
                    };
                    True(store.Load("personal/a", defs).Count == 0, "nothing saved yet, no file needed");
                    True(store.Save("personal/a", defs, new Dictionary<string, object> { { "prefix", "X-" }, { "start", "5" }, { "dry", true }, { "gap", "300" } }) == null, "saved");
                    True(store.Save("team/b", defs, new Dictionary<string, object> { { "prefix", "B-" } }) == null, "second routine saved");
                    Dictionary<string, object> a = store.Load("personal/a", defs);
                    Equal("X-", a["prefix"], "text"); Equal("5", a["start"], "number as typed"); Equal(true, a["dry"], "bool"); Equal("300", a["gap"], "length text");
                    Equal("B-", store.Load("team/b", defs)["prefix"], "other routine kept its own value");
                    True(!store.Load("team/b", defs).ContainsKey("start"), "no cross-talk");
                    True(!Directory.GetFiles(Path.Combine(dir, "sub")).Any(f => f.Contains(".tmp-")), "no temp file left");
                    string text = File.ReadAllText(store.Path);
                    True(text.Contains("\"format_version\": 1") && text.Contains("personal/a"), "readable file with a version");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("defaults: element ids are never remembered; values that no longer fit the definition are dropped on load", () =>
            {
                string dir = TempDir();
                try
                {
                    var store = new RoutineDefaults(Path.Combine(dir, "d.json"));
                    var defs = new List<RoutineParameter>
                    {
                        new RoutineParameter { Name = "ids", Type = RoutineParamType.ElementIds },
                        new RoutineParameter { Name = "one", Type = RoutineParamType.ElementId },
                        new RoutineParameter { Name = "n", Type = RoutineParamType.Integer, Max = 10 },
                        new RoutineParameter { Name = "mode", Type = RoutineParamType.Choice, Options = new List<string> { "A", "B" } },
                        new RoutineParameter { Name = "gone", Type = RoutineParamType.String }
                    };
                    store.Save("personal/x", defs, new Dictionary<string, object> { { "ids", "1, 2" }, { "one", "9" }, { "n", "7" }, { "mode", "B" }, { "gone", "old" } });
                    string file = File.ReadAllText(store.Path);
                    True(!file.Contains("\"ids\"") && !file.Contains("\"one\""), "ids not written");

                    // the routine changed: n now has max 5, mode lost option B, 'gone' was removed
                    var newDefs = new List<RoutineParameter>
                    {
                        new RoutineParameter { Name = "n", Type = RoutineParamType.Integer, Max = 5 },
                        new RoutineParameter { Name = "mode", Type = RoutineParamType.Choice, Options = new List<string> { "A", "C" } }
                    };
                    Equal(0, store.Load("personal/x", newDefs).Count, "nothing valid is left to reuse");
                    var sameDefs = new List<RoutineParameter> { new RoutineParameter { Name = "n", Type = RoutineParamType.Integer, Max = 10 } };
                    Equal("7", store.Load("personal/x", sameDefs)["n"], "a value that still fits comes back");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("defaults: a damaged or oversized file is treated as empty and replaced by the next save; Forget removes one routine", () =>
            {
                string dir = TempDir();
                try
                {
                    string path = Path.Combine(dir, "d.json");
                    File.WriteAllText(path, "{ this is not json");
                    var store = new RoutineDefaults(path);
                    var defs = new List<RoutineParameter> { new RoutineParameter { Name = "p", Type = RoutineParamType.String } };
                    Equal(0, store.Load("personal/a", defs).Count, "damaged file reads as empty");
                    True(store.Save("personal/a", defs, new Dictionary<string, object> { { "p", "v" } }) == null, "save replaces the damaged file");
                    Equal("v", store.Load("personal/a", defs)["p"], "works again");
                    store.Save("personal/b", defs, new Dictionary<string, object> { { "p", "w" } });
                    True(store.Forget("personal/a") == null, "forget");
                    Equal(0, store.Load("personal/a", defs).Count, "forgotten");
                    Equal("w", store.Load("personal/b", defs)["p"], "the other routine stays");
                    File.WriteAllText(path, "[1,2,3]");
                    Equal(0, store.Load("personal/b", defs).Count, "wrong shape reads as empty");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("defaults: two writers do not wipe each other (read-modify-write) and the file stays bounded", () =>
            {
                string dir = TempDir();
                try
                {
                    string path = Path.Combine(dir, "d.json");
                    var defs = new List<RoutineParameter> { new RoutineParameter { Name = "p", Type = RoutineParamType.String } };
                    var one = new RoutineDefaults(path);
                    var two = new RoutineDefaults(path);
                    one.Save("personal/a", defs, new Dictionary<string, object> { { "p", "1" } });
                    two.Save("personal/b", defs, new Dictionary<string, object> { { "p", "2" } });
                    Equal("1", one.Load("personal/a", defs)["p"], "first writer's entry survived the second save");

                    DateTime t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    var clocked = new RoutineDefaults(Path.Combine(dir, "big.json"), () => t = t.AddSeconds(1));
                    for (int i = 0; i < RoutineDefaults.MaxRoutines + 25; i++) { clocked.Save("personal/r" + i, defs, new Dictionary<string, object> { { "p", "v" } }); }
                    Equal(0, clocked.Load("personal/r0", defs).Count, "the oldest entries were pruned");
                    Equal("v", clocked.Load("personal/r" + (RoutineDefaults.MaxRoutines + 24), defs)["p"], "the newest is kept");
                }
                finally { Directory.Delete(dir, true); }
            });

            // ---------------------------------------------------------------- result text

            Add("result: counts, output cut for the dialog but kept whole for Copy, value shown, undo hint", () =>
            {
                string output = new string('o', 50);
                var data = new Dictionary<string, object>
                {
                    { "output", output },
                    { "value", new List<object> { 1L, 2L } },
                    { "changes", new Dictionary<string, object>
                        {
                            { "added", new Dictionary<string, object> { { "count", 1 } } },
                            { "modified", new Dictionary<string, object> { { "count", 3 } } },
                            { "deleted", new Dictionary<string, object> { { "count", 2 } } },
                            { "total", 6 }
                        } }
                };
                RoutineResultSummary r = RoutineResultText.Summarize("Renumber", true, null, data, 20);
                True(r.Ok, "ok");
                Equal("3 changed, 1 added, 2 deleted", r.Counts, "counts");
                True(r.OutputCut && r.Output.Contains("30 more characters"), "output cut with the amount: " + r.Output);
                Equal(output, r.FullOutput, "copy gets everything");
                Equal("[1,2]", r.Value, "value as JSON");
                True(r.Note.Contains("Ctrl+Z"), "undo hint when something changed");
                True(r.Headline.Contains("Renumber"), "headline names the routine");
                RoutineResultSummary whole = RoutineResultText.Summarize("R", true, null, data, 0);
                True(!whole.OutputCut, "no limit means no cut");
            });

            Add("result text: an applied run shows its output and value, which sit under 'result'", () =>
            {
                var data = new Dictionary<string, object>
                {
                    { "applied", true },
                    { "result", new Dictionary<string, object> { { "output", "3 doors numbered" }, { "value", 3L } } }
                };
                RoutineResultSummary r = RoutineResultText.Summarize("Number doors", true, null, data, 100);
                Equal("3 doors numbered", r.Output, "output");
                Equal("3", r.Value, "value");
                True(!data.ContainsKey("output"), "the run's own data is not changed");
            });

            Add("result: a read-only routine that tried to change something says its changes were discarded", () =>
            {
                var data = new Dictionary<string, object>
                {
                    { "output", "" }, { "discarded", true },
                    { "changes", new Dictionary<string, object> { { "added", new Dictionary<string, object> { { "count", 0 } } }, { "modified", new Dictionary<string, object> { { "count", 4 } } }, { "deleted", new Dictionary<string, object> { { "count", 0 } } } } }
                };
                RoutineResultSummary r = RoutineResultText.Summarize("Peek", true, null, data, 100);
                True(r.Note.Contains("discarded") && r.Note.Contains("4"), r.Note);
                var clean = new Dictionary<string, object> { { "output", "x" }, { "discarded", true } };
                True(RoutineResultText.Summarize("Peek", true, null, clean, 100).Note.Contains("not changed"), "plain read-only run");
            });

            Add("result: compile errors list every error with line and column; run-time errors give the line and its text", () =>
            {
                var compile = new Dictionary<string, object>
                {
                    { "stage", "compile" },
                    { "errors", new List<object>
                        {
                            new Dictionary<string, object> { { "id", "CS0103" }, { "line", 3 }, { "column", 9 }, { "message", "The name 'x' does not exist" }, { "lineText", "return x;" } },
                            new Dictionary<string, object> { { "id", "CS1002" }, { "line", 7 }, { "column", 1 }, { "message", "; expected" } }
                        } }
                };
                RoutineResultSummary c = RoutineResultText.Summarize("Bad", false, "The routine does not compile.", compile, 100);
                True(!c.Ok, "not ok");
                True(c.Error.Contains("line 3, column 9: CS0103") && c.Error.Contains("line 7, column 1"), "both errors with positions: " + c.Error);
                True(c.Error.Contains("[return x;]"), "the source line is quoted");

                var run = new Dictionary<string, object>
                {
                    { "output", "before" },
                    { "error", new Dictionary<string, object> { { "type", "NullReferenceException" }, { "message", "Object reference not set" }, { "line", 12L }, { "lineText", "var n = w.Name;" } } }
                };
                RoutineResultSummary r = RoutineResultText.Summarize("Boom", false, "The routine failed", run, 100);
                True(r.Error.Contains("NullReferenceException") && r.Error.Contains("at line 12: var n = w.Name;"), r.Error);
                Equal("before", r.Output, "output before the failure is still shown");

                RoutineResultSummary refused = RoutineResultText.Summarize("Gone", false, "There is no routine 'gone'.", null, 100);
                Equal("There is no routine 'gone'.", refused.Error, "a refusal before the run keeps the engine's message");
                RoutineResultSummary thrown = RoutineResultText.Summarize("T", false, "Failed in step 1 of 1: Script failed: X (your script, line 4: y).", null, 100);
                True(thrown.Error.Contains("line 4"), "the apply path's message carries the line");
            });

            // ---------------------------------------------------------------- editing

            Add("parameter table: every type round trips through the rows, friendly names, unchanged values kept", () =>
            {
                RoutineDefinition sample = SampleRoutine("p");
                List<ParameterRow> rows = ParameterTable.FromParameters(sample.Parameters);
                List<RoutineParameter> back; string error;
                True(ParameterTable.TryBuild(rows, out back, out error), "own rows build: " + error);
                Equal(RoutineJson.WriteIndented(sample.Parameters.Select(p => (object)p.ToDictionary()).ToList()),
                    RoutineJson.WriteIndented(back.Select(p => (object)p.ToDictionary()).ToList()), "nothing changed");
                Equal("Length (mm)", rows[2].TypeLabel, "friendly type");
                Equal(8, ParameterTable.Types.Select(ParameterTable.FriendlyName).Distinct().Count(), "a name per type");
            });

            Add("parameter table: typed defaults are read and mistakes are said in plain words", () =>
            {
                string error = null;
                Func<RoutineParamType, string, string, RoutineParameter> make = (type, text, options) =>
                    ParameterTable.ToParameter(new ParameterRow { Name = "a", Type = type, Default = text, Options = options }, out error);
                Equal(12.5, make(RoutineParamType.LengthMm, "12,5", "").Default, "decimal comma");
                Equal(3L, make(RoutineParamType.Integer, "3", "").Default, "whole number");
                Equal(true, make(RoutineParamType.Bool, "Yes", "").Default, "yes");
                Equal(2, ((List<object>)make(RoutineParamType.ElementIds, "1, 2", "").Default).Count, "ids");
                Equal("B", make(RoutineParamType.Choice, "b", "A\nB\n").Default, "choice spelled as the option");
                True(make(RoutineParamType.String, "", "").Default == null, "empty = no default");
                True(make(RoutineParamType.Integer, "x", "") == null && ParameterTable.ToParameter(new ParameterRow { Name = "a", Type = RoutineParamType.Integer, Default = "x" }, out error) == null
                    && error.StartsWith("Default:", StringComparison.Ordinal), "bad number: " + error);
                True(ParameterTable.ToParameter(new ParameterRow { Name = "a", Type = RoutineParamType.Choice }, out error) == null && error.Contains("option"), error);
                True(ParameterTable.ToParameter(new ParameterRow { Name = "1a" }, out error) == null && error.Contains("name"), error);
                List<RoutineParameter> list;
                True(!ParameterTable.TryBuild(new[] { new ParameterRow { Name = "a" }, new ParameterRow { Name = "A" } }, out list, out error) && error.Contains("Two parameters"), error);
            });

            Add("editing: Duplicate to my routines is only for a valid team routine", () =>
            {
                var team = new RoutineEntry { Store = RoutineStore.Team, Id = "a", Definition = new RoutineDefinition { Name = "A" } };
                var mine = new RoutineEntry { Store = RoutineStore.Personal, Id = "b", Definition = new RoutineDefinition { Name = "B" } };
                var broken = new RoutineEntry { Store = RoutineStore.Team, Id = "c", Error = "bad" };
                True(RoutineEditing.CanDuplicateToPersonal(team), "team: yes");
                True(!RoutineEditing.CanDuplicateToPersonal(mine), "personal: no");
                True(!RoutineEditing.CanDuplicateToPersonal(broken), "invalid team routine: no");
                True(!RoutineEditing.CanDuplicateToPersonal(null), "nothing selected: no");
            });

            Add("editing: duplicate team to personal keeps the id when free, else adds -copy; the original is untouched", () =>
            {
                string dir = TempDir();
                try
                {
                    RoutineStore team = NewStore(Path.Combine(dir, "team"), "team", true);
                    RoutineStore personal = NewStore(Path.Combine(dir, "personal"), "personal", true);
                    team.Save(SampleRoutine("renumber-doors"), false);
                    RoutineEntry src = team.Read("renumber-doors");

                    RoutineEntry c1 = RoutineEditing.Duplicate(src, personal);
                    Equal("renumber-doors", c1.Id, "same id when free");
                    Equal("Renumber doors", c1.Definition.Name, "same name");
                    Equal(src.Definition.Code, c1.Definition.Code, "code copied verbatim");
                    Equal(src.Definition.Parameters.Count, c1.Definition.Parameters.Count, "parameters copied");
                    Equal("personal", c1.Store, "now in personal");

                    RoutineEntry c2 = RoutineEditing.Duplicate(src, personal);
                    Equal("renumber-doors-copy", c2.Id, "second copy gets -copy");
                    Equal("Renumber doors (copy)", c2.Definition.Name, "name marked");
                    RoutineEntry c3 = RoutineEditing.Duplicate(src, personal);
                    Equal("renumber-doors-copy-2", c3.Id, "third copy gets -copy-2");
                    Equal(3, personal.List().Count, "three copies");
                    Equal(1, team.List().Count, "the team routine is untouched");

                    string longId = new string('a', 64);
                    team.Save(SampleRoutine(longId), false);
                    RoutineEntry l1 = RoutineEditing.Duplicate(team.Read(longId), personal);
                    RoutineEntry l2 = RoutineEditing.Duplicate(team.Read(longId), personal);
                    True(l2.Id.Length <= 64 && l2.Id.EndsWith("-copy"), "a 64 character id still fits with the suffix: " + l2.Id);

                    var bad = new RoutineEntry { Store = "team", Id = "x", Error = "broken" };
                    Throws<RoutineException>(() => RoutineEditing.Duplicate(bad, personal));
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("editing: saving an edited routine keeps the id and created date, keeps the old version in .trash, and refuses a read-only store", () =>
            {
                string dir = TempDir();
                try
                {
                    DateTime now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
                    RoutineStore store = NewStore(Path.Combine(dir, "p"), "personal", true, () => now);
                    store.Save(SampleRoutine("doors"), false);
                    RoutineEntry original = store.Read("doors");
                    now = now.AddDays(2);

                    RoutineDefinition edited = RoutineJson.FromJson(RoutineJson.ToJson(original.Definition), original.Definition.Code);
                    edited.Name = "Renamed";
                    edited.Id = "ignored";    // an id typed into the form must not matter
                    edited.Code = "return 2;";
                    RoutineEntry saved = RoutineEditing.SaveEdited(store, original, edited);
                    Equal("doors", saved.Id, "id cannot change");
                    Equal("Renamed", saved.Definition.Name, "name changed");
                    Equal("return 2;", saved.Definition.Code, "code changed");
                    Equal(original.Definition.Created, saved.Definition.Created, "created kept");
                    True(saved.Definition.Updated != original.Definition.Updated, "updated moved");
                    True(Directory.GetDirectories(Path.Combine(dir, "p", ".trash")).Length == 1, "old version in .trash");

                    // an invalid edit is refused and the saved routine stays as it was
                    RoutineDefinition bad = RoutineJson.FromJson(RoutineJson.ToJson(saved.Definition), saved.Definition.Code);
                    bad.Name = "";
                    Throws<RoutineException>(() => RoutineEditing.SaveEdited(store, saved, bad));
                    Equal("Renamed", store.Read("doors").Definition.Name, "unchanged after a refused edit");

                    // a team store that is not writable refuses (permission bits; skipped on Windows and when running as root)
                    if (!OperatingSystem.IsWindows())
                    {
                        string teamDir = Path.Combine(dir, "t");
                        RoutineStore team = NewStore(teamDir, "team", true);
                        team.Save(SampleRoutine("shared"), false);
                        RoutineEntry t = team.Read("shared");
                        File.SetUnixFileMode(teamDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                        try
                        {
                            if (!team.IsWritable())
                            {
                                RoutineDefinition e2 = RoutineJson.FromJson(RoutineJson.ToJson(t.Definition), t.Definition.Code);
                                e2.Name = "Changed";
                                Throws<RoutineException>(() => RoutineEditing.SaveEdited(team, t, e2));
                                Throws<RoutineException>(() => team.MoveToTrash("shared"));
                                Equal("Renumber doors", team.Read("shared").Definition.Name, "read-only routine unchanged");
                            }
                        }
                        finally { File.SetUnixFileMode(teamDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
                    }
                }
                finally { Directory.Delete(dir, true); }
            });

            // ---------------------------------------------------------------- settings: team folder

            Add("settings: SetTeamRoutinesFolder changes only that key, keeps the gates and other keys and their order, and keeps a .bak", () =>
            {
                string dir = TempDir();
                try
                {
                    string path = Path.Combine(dir, "settings.json");
                    File.WriteAllText(path, "{\n  \"_note\": \"hello\",\n  \"allowWrites\": true,\n  \"allowDelete\": false,\n  \"allowRunCode\": true,\n  \"allowExportOverwrite\": false,\n  \"custom\": [1, 2]\n}\n");
                    var store = new SettingsStore(path);

                    True(store.SetTeamRoutinesFolder("%USERPROFILE%\\\\team routines") == null, "set");
                    McpSettings s = store.Load();
                    True(s.AllowWrites && s.AllowRunCode && !s.AllowDelete && !s.AllowExportOverwrite, "gates untouched");
                    True(s.TeamRoutinesFolder != null && s.TeamRoutinesFolder.EndsWith("team routines"), "folder read back (and expanded by Load)");
                    string text = File.ReadAllText(path);
                    True(text.Contains("%USERPROFILE%"), "stored unexpanded as typed");
                    True(text.Contains("\"_note\": \"hello\"") && text.Contains("\"custom\": [1, 2]"), "other keys kept");
                    True(text.IndexOf("\"_note\"", StringComparison.Ordinal) < text.IndexOf("\"allowWrites\"", StringComparison.Ordinal)
                        && text.IndexOf("\"allowRunCode\"", StringComparison.Ordinal) < text.IndexOf("\"teamRoutinesFolder\"", StringComparison.Ordinal), "key order kept, new key last");
                    True(File.Exists(path + ".bak"), "previous version kept");
                    True(!Directory.GetFiles(dir).Any(f => f.Contains(".tmp-")), "no temp file left");

                    True(store.SetTeamRoutinesFolder("D:\\\\other") == null, "change");
                    Equal("D:\\\\other", store.Load().TeamRoutinesFolder, "changed in place");
                    Equal(1, System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(path), "teamRoutinesFolder").Count, "one key only");

                    True(store.SetTeamRoutinesFolder("  ") == null, "blank removes it");
                    True(store.Load().TeamRoutinesFolder == null, "no team store");
                    True(!File.ReadAllText(path).Contains("teamRoutinesFolder"), "key removed");
                    True(store.Load().AllowWrites, "gates still untouched");
                }
                finally { Directory.Delete(dir, true); }
            });

            Add("settings: SetTeamRoutinesFolder never overwrites a file that is not valid JSON, creates defaults when missing, and refuses odd paths", () =>
            {
                string dir = TempDir();
                try
                {
                    string broken = Path.Combine(dir, "broken.json");
                    File.WriteAllText(broken, "{ \"allowWrites\": true, ");
                    string msg = new SettingsStore(broken).SetTeamRoutinesFolder("D:\\\\x");
                    True(msg != null && msg.Contains("not valid JSON"), "refused: " + msg);
                    Equal("{ \"allowWrites\": true, ", File.ReadAllText(broken), "file untouched");

                    string arr = Path.Combine(dir, "arr.json");
                    File.WriteAllText(arr, "[1]");
                    True(new SettingsStore(arr).SetTeamRoutinesFolder("D:\\\\x") != null, "an array is refused");

                    string fresh = Path.Combine(dir, "new", "settings.json");
                    True(new SettingsStore(fresh).SetTeamRoutinesFolder("D:\\\\x") == null, "missing file: created");
                    McpSettings s = new SettingsStore(fresh).Load();
                    True(s.AllowWrites && s.AllowRunCode && s.TeamRoutinesFolder == "D:\\\\x", "defaults all on, folder set");

                    True(new SettingsStore(fresh).SetTeamRoutinesFolder("D:\\\\a\"b") != null, "a quote in the path is refused");
                    Equal("D:\\\\x", new SettingsStore(fresh).Load().TeamRoutinesFolder, "refused change left the old value");
                }
                finally { Directory.Delete(dir, true); }
            });
        }
    }
}
