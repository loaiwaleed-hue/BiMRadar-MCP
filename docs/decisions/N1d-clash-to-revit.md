# N1d decisions: clash_to_revit (#45)

## Where it lives
A server meta tool (`src/BIMRadar.Mcp.Server/Clash/`), because it needs both attachments. It only calls existing plugin tools, so Revit's write switches, preview, audit and undo apply unchanged. No Revit code changed.

- Navisworks: `get_clash_results`, `list_models`, and `get_item_properties` (fallback only).
- Revit: `get_project_info`, `get_element`, `query_elements`, then `select_elements`, `create_3d_view` or `batch` + `override_color`.
- One plugin change: `get_clash_results` takes an optional `result_ids` filter, so a large test is not described page by page. An older plugin ignores it; the server then pages through the test and filters itself.

## Input
`test`, `result_ids` (1 to 50, one test per call), `action` = find | select | show_3d | color, `dry_run`, and optionally `view_id` (color), `view_name` (show_3d), `document_map`.

## Source file of an item
The first index of the item's `pathId` is its model in `list_models`; that model's source path and file path are the candidates. When neither matches an open document (for example a combined NWD), the item's `Source File` property is read too.

## Sessions and documents
- Every live Revit session is asked `get_project_info`: the title in the session file can be out of date.
- Sessions other than the attached one are reached over temporary connections. The user's attachment does not change, and actions can run in those sessions; each result names the pid and document.
- Only the **active** document of a session is visible. A model open in a background tab counts as not open.

## Name matching
Compared without folder, ignoring case, best first:
1. The same full path.
2. The same name after removing `.rvt`, `.nwc`, `.nwd`, `.nwf`.
3. The same after also removing `_detached` or ` (detached)`, a local-copy suffix `_<Windows user name>`, and, for NWC/NWD/NWF names only, a view suffix starting ` - 3D View`, ` - {3D` or ` - Navisworks`.

`Tower` and `Tower_A`, or `Hospital` and `Hospital - Block A`, do **not** match. A Revit user name that differs from the Windows user name is not recognised; the reason text then points to `document_map` (`{"source file": "Revit title"}`), which wins over the rules.

## Finding the element
1. UniqueId in the matching documents. When **no** name matches, UniqueId in every open document; a single holder is reported `found` with `documentMatched: false` and a warning (a renamed file). Copies of a file or template share UniqueIds, so several holders are not guessed.
2. Element ID, only in matching documents.

## Statuses (per side)
- `found`: with document, category, label, `matchedBy`.
- `not_found`: the document is open but lacks the id, or the item carries no Revit ids.
- `linked_model_not_open`: no session has the source file as its active document, but an open document links it (read from its link instances).
- `document_not_open`: otherwise.
- `error`: the matching session was busy or unreachable.

## Actions
- Only `found` elements, passed by UniqueId, so a document switched in between cannot make the action hit other elements.
- One call per document, so one undo step per document.
- `select`: `select_elements` has no preview and changes nothing in the model, so it runs unless `dry_run: true` is given explicitly.
- `show_3d`: one view per document with one section box around all its found clash elements (default 500 mm padding). If the two sides are in different documents, each view frames only its own side. A taken default name gets ` (2)` to ` (9)`.
- `color`: item1 `#FF0000` (red), item2 `#00FF00` (green), as in Navisworks,, both in one `batch`. An element that is on both sides is red.
- A failed Revit call is reported per document and marks the result as an error; other documents may already have changed.
