# T4 checklist: undo and safety framework (Loay, real Revit)

Needs a Revit test model (not a production model). Start BIMRadar MCP, connect Claude Desktop as for T3.
All tool calls below can be typed to Claude in plain words; the tool names are only for reference.

## A. Read-only by default
1. Click Status. It must list `Permission gates (...settings.json)` with every gate **off**. The file
   `%APPDATA%\BIMRadar\Mcp\settings.json` now exists (created on Start).
2. Ask Claude: "Preview setting the Comments parameter of element <ElementId of any wall> to 'test'".
   Expected: a preview IS returned (writes off does not block previews), with `applyEnabled: false` and a note that applying needs `allowWrites`.
   Nothing changes in the model.
3. Now ask to apply it (dry_run false). Expected: a clear error that `set_parameter` is disabled and that `allowWrites` must be set to true in that file.
   Nothing changes in the model; Revit's Undo list is unchanged.
   Also check: the `tools/list` text for write tools says "Permission: write", "dry_run defaults to true" and "preview allowed; applying requires allowWrites".

## B. Enable writes without restarting Revit
4. Edit settings.json: `"allowWrites": true`, save. Do NOT restart Revit. Click Status: allowWrites shows ON.

## C. Dry run (preview)
5. Ask: "Preview setting Comments to 'T4 test' on elements <id1>, <id2>, <id3>" (use ElementIds from a read tool or Revit's
   Select by ID). Expected: a preview with count 3, each element's UniqueId + ElementId, before and after value, and
   the note "nothing was changed". Revit: Undo list unchanged, the parameter still has the old value.
6. A length parameter (for example Unconnected Height of a wall) with value 3000 means **3000 mm**: the preview shows the
   current value in mm and 3000 as after.

## D. Apply = one Ctrl+Z
7. Ask for the same change with dry_run false. Expected: "Applied as one undo step 'BIMRadar: Set parameters'". The values changed.
8. Open the Undo dropdown in Revit: ONE entry "BIMRadar: Set parameters". Press Ctrl+Z once: all three elements are back to the old values.

## E. Failure rolls back
9. Ask to set a **read-only** parameter (for example "Area" of a room/wall) on one element: the preview shows an error for it and
   `canApply: false`; applying is refused with "Nothing was changed".
10. Mixed request: three valid walls plus one wrong ID (e.g. 999999999). Preview shows 1 problem; apply is refused, nothing changes.
11. Give a **name** instead of an ID ("Basic Wall"): refused with "Elements are referenced by ID only".
12. Wrong value type (text for a number parameter): refused in the preview.
13. Failure in the middle (needs a locked case): set a parameter on an element owned by another user in a workshared model
    (or a pinned/locked case you know fails). Expected: error "Rolled back ... The model is as before", and the Undo list has no new entry.

## F. Batch = one undo
14. Ask: "Batch: set Comments to 'A' on element X, and Mark to 'B1' on element Y; preview first". Preview shows two steps.
15. Apply with dry_run false: one Undo entry "BIMRadar: Batch (2 steps)". One Ctrl+Z reverts both.
16. Batch where the second step is invalid (read-only parameter): the whole batch is refused, the first step is NOT applied.

## G. Audit log
17. Open `%LOCALAPPDATA%\BIMRadar\Mcp\audit\<today>.jsonl`. One line per call you made above (previews, refusals, applies, the
    disabled call from step 2) with time, Windows user, model, tool, arguments, dryRun, status and the undo name.

## H. Switch back off
18. Set `"allowWrites": false`: the next apply is refused again; a preview still works (`applyEnabled: false`).

## I. Revit warnings and errors (no dialogs)
19. Set **Mark** to a value that another element already has (same on two elements, apply). Expected: the change applies, NO Revit
    warning dialog appears, the result contains `revitWarnings` with the Revit text (duplicate Mark) and element ids, one Ctrl+Z reverts it,
    and the audit line has the warning.
20. Force an error: set a parameter to a value Revit rejects when it regenerates (for example a wall Unconnected Height of 0 or a negative number,
    or an angle outside the allowed range). Expected: NO dialog, the call fails with "Rolled back ... Revit reported: <text>", the model is unchanged
    and the Undo list has no new entry. The audit line has status `rolled_back` with the Revit text.
21. Batch of two steps where step 2 raises the error from 20: step 1 is undone too.

Not covered (no such tool yet): delete, export, run_code gates and the irreversible-action confirmation dialog. They are
covered by unit tests with fakes only; the dialog itself is first exercised when the first irreversible tool exists.
