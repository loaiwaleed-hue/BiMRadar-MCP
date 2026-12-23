# N1c verification: Navisworks clash tools (#44)

**Covers READS (`list_clash_tests`, `get_clash_results`, `export_clash_report`) and WRITES (run, status, assign, comment, group). Nothing has been run in Navisworks and no web check was made.**

Proven by unit tests (`NavisClashTests.cs`, fake store): status and unit mapping, filters, paging, previews, gating of writes through the runner, confirmation for a run, grouping rules, report escaping and overwrite rules, the tool-list note.
Type-checked locally: stubs, plugin and clash plugin as separate assemblies on net8.0, with a temporary WinForms stand-in outside the repository (deleted). The net48 build and re-targeting run only in CI.
Not proven: that any member below exists with this signature or behaves as described. **Every row is from general knowledge and is to verify.**

`Clash` = `Autodesk.Navisworks.Api.Clash` in `Autodesk.Navisworks.Clash.dll`.

| Member | Confidence | If wrong |
|---|---|---|
| File name `Autodesk.Navisworks.Clash.dll`, same version and token as the Api assembly | medium-high | clash tools do not load |
| `Clash.DocumentExtensions.GetClash(this Document) : DocumentClash` (class name of the extension) | **medium** | every clash tool |
| `DocumentClash.TestsData : DocumentClashTests` | high | every clash tool |
| `DocumentClashTests.Tests : SavedItemCollection` | high | every clash tool |
| `SavedItemCollection` is enumerable; indexer `this[int] : SavedItem` | high / medium-high | listing / edits |
| `SavedItem.DisplayName` (get/set), `Guid`; `GroupItem.Children` | high; `Guid` medium-high | ids, names |
| `ClashTest : GroupItem`, `Status : ClashTestStatus`, `LastRun : DateTime?` | high; `LastRun` medium | listing (`LastRun` is optional) |
| `ClashResult : SavedItem, IClashResult`; `ClashResultGroup : GroupItem, IClashResult`, public constructor | high / medium-high | results, grouping |
| `ClashResult.Status : ClashResultStatus`; names New, Active, Reviewed, Approved, Resolved (parsed by name) | high | status |
| `ClashResult.Distance : double`, `Center : Point3D` (a class with X, Y, Z), both in document units | high / medium / **units to verify** | result details |
| `ClashResult.Item1`, `Item2 : ModelItem` | high | result details |
| `ClashResult.AssignedTo : string`, `ApprovedBy : string`, `CreatedTime : DateTime?` | **medium** | that field is left out (optional) |
| `SavedItem.Comments : CommentCollection` (enumerable of `Comment`); `Comment.Body`, `Author`, `CreationDate : DateTime?` | medium | comments left out |
| `new CommentCollection()`, `Add(Comment)`, `new Comment(string, CommentStatus)`, name `New` | **medium** | `comment_clash` |
| `TestsRunTest(ClashTest)` | high | `run_clash_test` |
| `TestsEditResultStatus(IClashResult, ClashResultStatus)` | medium-high | `set_clash_status` |
| `TestsEditResultAssignedTo(IClashResult, string)` | **medium-low** | `assign_clash` |
| `TestsEditResultComments(IClashResult, CommentCollection)` | **medium** | `comment_clash` |
| `TestsAddCopy(GroupItem, SavedItem)` | medium | `group_clashes` |
| `TestsMove(GroupItem, int, GroupItem, int)` | **medium** | `group_clashes` |
| `Document.Grids : DocumentParts.DocumentGrids`, `ActiveSystem : GridSystem`, `ClosestIntersection(Point3D) : GridIntersection`, `.DisplayName`, `.Level.DisplayName` | **medium-low** | only `by=grid` |
| `Units` names as `ToString()` gives them (Meters, Feet, ...) | medium-high | distance conversion fails with a message |

## Behaviour assumed (to verify)
- Clash edits inside `Document.BeginTransaction` are allowed and are one undo step. If they are not undoable, the rollback after a failure reports "ROLLBACK PROBLEM".
- A test can be run inside a transaction.
- Status, assignment and comment edits do not reorder results; `TestsAddCopy` appends at the end.
- Result GUIDs exist and are stable until the test is run again.
- Loading the clash DLL with `Assembly.LoadFrom` from the plugin folder binds to the already loaded plugin assembly.

## Confirmed live in 2024
Navisworks Manage 2024 (API 21.0.0.0), first live run: **confirmed live in 2024**: reading clash results (distance, centre, items, created time) and `TestsRunTest`. **Failed live**: `Comment.CreationDate` is not `DateTime?` (now read by name, `LooseMember`; to re-check). **Not confirmed**: set status, assign, comment, grouping, report, and undo of any change. This covers 2024 only.
