# N1d verification: clash_to_revit (#45)

**Covers READS (finding elements) and WRITES (3D view, colours; selection on screen). Nothing has been run in Revit or Navisworks and no web check was made.**

Proven by unit tests with scripted sessions (`ClashToRevitTests.cs`): name rules, statuses, UniqueId before Element ID, paging, previews and applies, argument checks. The `result_ids` filter is tested in `NavisClashTests.cs`. Stubs, plugin and clash plugin type-check on net8.0 with a temporary WinForms stand-in outside the repository.

No new Revit or Navisworks API member is used.

## Assumed, to verify live
| Assumption | If wrong |
|---|---|
| `Model.SourceFileName` is the `.rvt` (or a file named after it) | `document_not_open`; use `document_map` |
| The `Source File` property has that display name | combined NWD files do not match |
| The first `pathId` index is the model's index in `list_models` | wrong source file |
| A link instance's name starts `<file>.rvt : ` | `document_not_open` instead of `linked_model_not_open` |
| `OST_RvtLinks` works with `query_elements` | same |
| NWC items carry a Revit Element ID | every side `not_found` |

`get_element`'s "was not found in the active document" text tells a missing element from a failure; changing that message breaks the distinction (the session is then reported as `error`).
