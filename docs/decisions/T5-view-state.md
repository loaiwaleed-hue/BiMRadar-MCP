# T5 decisions: read, navigate and view-state tools (#14)

## Permission levels

T4 has five levels (read, write, delete, export, run_code) and no level for view-only changes. T5 does not add one. Choices:

| Tool(s) | Level | Why |
|---|---|---|
| list_*, query_elements, get_element, get_selection, get_model_warnings | read | They only read. |
| select_elements | **read** | Sets the on-screen selection (and, with `zoom`, what the view shows) only. No transaction, nothing in Undo, the model cannot change. It is the lowest level that does not modify the model, and it needs no preview because there is nothing to preview. |
| export_view_image | **read** | Writes one NEW png into `%TEMP%\BIMRadar\Mcp\images\`, never overwrites a file, never touches the model. The `export` level is about *overwriting* exports (`allowExportOverwrite`), which this tool by construction does not do. |
| isolate_elements, reset_isolate | **write** | Revit needs a transaction for the temporary hide/isolate mode, so they go through the write helper (one undo step, audit, preview). |
| hide_elements, unhide_elements | **write** | Permanent per-view hide: a real, saved change to the view. |
| override_color | **write** | Saved per-view graphic overrides. |

So all view-state changes that open a transaction need `allowWrites` to apply. With it off, `dry_run=true` still previews (T4 rule: gates block applying, not previewing) and the result says `applyEnabled: false`.

Why not a new `view_state` level: it would touch `Permissions.cs`, `Settings.cs`, the settings file and the gate tests (cross-cutting, outside this ticket's paths), and it would let an AI change views while the user believes the model is frozen. Easy to add later if wanted: the tools only need `Level` overridden.

## Other choices

- **Namespace.** The folder is `Tools/View/` as the ticket says, but the namespace is `BIMRadar.Mcp.Revit.Tools.ViewTools`. A namespace called `View` would hide Revit's `View` class in every file under `BIMRadar.Mcp.Revit.Tools`.
- **Preview consistency.** The view-state tools derive from `WriteTool`, so `dry_run` defaults to true, the preview lists every element with before and after, and apply is one undo step "BIMRadar: <action>". They can also be used inside `batch`.
- **Isolate is temporary** (Revit's Temporary Hide/Isolate mode); `hide_elements` is permanent until `unhide_elements` or Undo. `reset_isolate` ends the mode.
- **Element limits.** 1000 elements per view-state call, 2000 for select_elements, because a preview lists every element and results must stay bounded. By-parameter colouring refuses more than 1000 elements or more than 50 distinct values with a message that says how to narrow it.
- **override_color** sets projection line colour and surface foreground colour with a solid drafting fill, plus the cut line and cut pattern when `include_cut` is true (default), because walls and floors in plans and sections only show the cut graphics. `clear_overrides` resets exactly those six settings, nothing else (line weights, transparency, halftone stay).
- **list_rooms status.** `placed` (placed and enclosed), `not_enclosed` (placed, area 0) and `not_placed`, plus the booleans `placed` and `enclosed`. Room "unbounded height" is a different thing and is not reported.
- **query_elements** is evaluated in memory on the elements of one category (after the optional view / type / level filters), then paged. Total is the number of matches. Enumerated integer parameters match on the text Revit shows ("Bearing") as well as on the stored number.
- **Never overwrite.** export_view_image picks a free `<yyyyMMdd-HHmmss-fff>[-n].png` name; if Revit adds the view name to the file, the file is renamed to the planned name only when that name is free.
