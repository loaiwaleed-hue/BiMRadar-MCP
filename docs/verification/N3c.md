# N3c verification: Show in Revit

**Covers READS in Revit (document info, elements, links) and changes of the VIEW only (selection, zoom). No model writes. Never run in Navisworks or Revit, and no web check was made.**

## Proven by unit tests
- `ShowInRevitTests.cs` (server test project, fake Revit sessions over the real `HostClient` and `RpcSession`): each message, the two-pass lookup, name rules, renamed file, linked model, two windows, old add-in without `zoom`, disconnecting, token not logged.
- `NavisShowInRevitTests.cs`: collecting a card's elements and source files, the 200 limit.
- The server tests that existed before the move pass unchanged.

## Type-checked locally
Stubs, both plugins and Shared as separate assemblies on net8.0 (C# 7.3) with our WinForms stand-in, as in [N3.md](N3.md). A wrong WinForms signature would only show in the net48 build in CI.

## Only CI can show
The Revit project (net48, .NET 8, 2027) with the moved `src/Shared/Client` files and the `zoom` change.

## Revit API (from general knowledge; not checked against the reference)

| Member | Years | Result |
|---|---|---|
| `UIDocument.ShowElements(ICollection<ElementId>)` | 2022, 2025, 2027 | **to verify**; believed present and unchanged |
| `UIDocument.Selection.SetElementIds` | 2022–2027 | already used |

## Assumed, to check live
- `ShowElements` may show Revit's own question ("no open view shows..., search closed views?"). Revit then does not answer until it is closed; the panel reports busy after 10 s, and the zoom happens after the answer.
- A request still waiting in Revit when the panel gives up may run later (up to Revit's 30 s), so the selection can appear after the message.
- After a timeout the pipe handle may be released only when Revit answers, holding one of the 8 slots until then.
- Windows lets Navisworks bring Revit forward; `MainWindowHandle` is Revit's main window.
- The model's `SourceFileName` carries the `.rvt` name, and Element IDs, for NWC and combined NWD files.
