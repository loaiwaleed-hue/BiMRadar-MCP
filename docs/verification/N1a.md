# N1a verification: Navisworks plugin, pipe, dispatcher, get_document_info (#42)

**This ticket covers READS (`get_document_info`) and the undo helper for future WRITES. Nothing has been run in Navisworks.**

Proven by unit tests: discovery `app`/`appYear` compatibility, per-application attach and selection, the queue (timeouts, abandoned requests), the undo/rollback logic against a fake document, the document summary, and the reference re-targeting on a .NET assembly.
Not proven: that the plugin loads, that any API signature below matches the installed assembly, or that any call behaves as described. The stubs compile whatever we declare, so **a CI build proves nothing about the Navisworks API**. Live checks: `docs/testing/N1a-checklist.md`.

## API check

Sources: "docs 2027" = the 2027 Navisworks .NET reference on apidocs.co (`apidocs.co/apps/navisworks/2027`). That site has no 2022-2026 reference, so **no member is independently verified for 2022-2026**.

| Member / fact | Result | Source |
|---|---|---|
| `Document : IDisposable` in assembly `Autodesk.Navisworks.Api` | verified for 2027 | docs 2027 |
| `Document.BeginTransaction(string)` returns `Transaction`; there is no `EndTransaction` (the ticket's wording) | verified for 2027 | docs 2027 |
| `sealed Transaction : IDisposable`, `Commit()`; a commit is one undo operation; no abort | verified for 2027 | docs 2027 |
| `Document.Rollback()` reverts the last completed transaction (no redo); throws when there is none or one is active | verified for 2027 | docs 2027 |
| `Document.FileName`, `Title`, `Units`, `Models` (`DocumentParts.DocumentModels`), `IsClear`, `NextUndo`, `IsUndoDisabled` exist | names verified for 2027; property types of `FileName`, `Title`, `IsClear`, `NextUndo`, `IsUndoDisabled`, `Units`: **to verify** | docs 2027 |
| `AddInLocation` members None, AddIn, ... | members verified; **numeric value of AddIn (assumed 1) to verify** | docs 2027 |
| `Application.ActiveDocument` (static) | **to verify** | general knowledge |
| `Model.FileName`, `Model.SourceFileName` | **to verify** | general knowledge |
| `DocumentModels` is `IEnumerable` of `Model` | **to verify** | general knowledge |
| `PluginAttribute(name, developerId)`, `DisplayName`, `ToolTip`; `AddInPluginAttribute(AddInLocation)` | **to verify** | general knowledge |
| `AddInPlugin.Execute(params string[])` returns int; `EventWatcherPlugin.OnLoaded()` / `OnUnloading()` | **to verify** | general knowledge |
| Public key token `d85e58fa5af9b484`; 2018 = version 15.x, so major = year - 2003 | token and 2018 major seen; 2022-2027 majors inferred | Autodesk forum error text |
| .NET Framework 4.8 is the right target; 2022/2023 load a 4.8 plugin | App Store guide gives 4.7 for 2018+ and 4.8 for 2024+; **to verify on 2022/2023** | Autodesk App Store guide |
| `PackageContents.xml`: `SeriesMin`/`SeriesMax` `Nw19`...`Nw24` | values **to verify** on each year | earlier research, not an attribute reference |
| `PackageContents.xml`: `Platform="NAVMAN\|NAVSIM"`, `AppType="ManagedPlugin"` | **to verify** (not found on an official page) | general knowledge |
| 2027 only loads bundles, not the legacy Plugins folder | reported | Autodesk forum |
| Navisworks process name `Roamer` (used to tell "MCP stopped" from "closed") | **to verify** | general knowledge |
| Clash API file `Autodesk.Navisworks.Clash.dll`, absent in Simulate | **to verify** (if Simulate ships it, `isManage` is wrong) | general knowledge |

## Confirmed live in 2024
Navisworks Manage 2024 (API 21.0.0.0), first live run: **confirmed live in 2024**: plugin load, the pipe, document info. Not confirmed: undo. This covers 2024 only.
