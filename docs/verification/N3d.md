# N3d verification: the Overview page

**Covers READS (all tests and results, item parents, model files) and writing the disciplines file. No change to the model. Never run or shown in Navisworks.**

Proven by unit tests (`NavisOverviewTests.cs`, fake store and model): open / closed split, totals and priority lines, matrix symmetry, one discipline counted once, unassigned and unknown models, filters, card filtering, compact numbers and percentages, matrix positions at 264 px, sliced reading with a failing test, discipline file (backup, changed meanwhile, damaged, rules file untouched).

Speed, synthetic: 100,000 results in 120 tests with category rules counted in about 0.4 s, totals / matrix / list under 1 ms. **This measures our code only**; in Navisworks the time is that of the API calls (result, items, parents, properties).

Type-checked locally: stubs, both plugins and Shared on net8.0 (C# 7.3) against a hand-written WinForms / System.Drawing stand-in outside the repository. The net48 build with real WinForms runs only in CI. No web check was made.

The design mock shown to the owner is a drawing with invented data, not the panel.

## API assumptions (to verify live)
| Member / behaviour | If wrong |
|---|---|
| `Document.Models[i].RootItem` is the last `Parent` of every item of that model, and `Equals` / hash match | every clash is "Unknown" |
| An NWD that was published from several files still gives one `Model` per file | **one column for the whole NWD** |
| `Model.FileName` names the loaded file (fallback `SourceFileName`) | odd column names |
| `ClashTest.Status` names New (not run), Old (out of date), Partial | the note on the test is missing or wrong |
| Clash result objects stay readable while a test is listed across timer ticks | the test shows "Could not be read" |
| `ClashResult.Item1` / `Item2` / `Distance` (as N1c) | counts in "Unknown" / an error |
