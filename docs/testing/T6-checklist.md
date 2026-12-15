# T6 checklist: modify tools (Loay, real Revit)

Use a COPY of a test model (never a live project) with walls, doors (hosted in walls), several levels, grids, a floor plan, a section, a sheet with a view, at least two rooms, two door types, and, for part G, a workshared copy (central file) with at least three user worksets.
Start BIMRadar MCP and connect Claude Desktop as for T3. Type everything in plain words; tool names are for reference. IDs always come from earlier answers.
Repeat on the oldest and the newest Revit you have (ElementId type differs: 2024+).
General rule for EVERY apply below: first ask for the preview (nothing changes, Undo list empty), then apply with `dry_run=false`; check the Undo list shows ONE entry "BIMRadar: <action>" and one Ctrl+Z reverts it completely.

## A. Gates
1. Set `allowWrites` to **false**. Ask to move a wall by 500 mm: a preview comes back with `applyEnabled: false`; applying is refused naming `allowWrites`. Do the same for rename, copy, rotate, mirror, change type, bulk parameters. Nothing changes.
2. `allowWrites` true, `allowDelete` false: preview of delete_elements works (`applyEnabled: false`), applying is refused naming `allowDelete`. Move/rename still work.

## B. set_parameter_bulk
3. Three walls, `Mark`: "W1", "W2", "W3" (one entry each, different values), plus a door `Comments` with text. Preview shows before and after per entry; apply; values are in Revit. One Undo entry.
4. A length parameter (Unconnected Height) with `3000` is 3000 mm in Properties. A Yes/No parameter with true. A read-only parameter, a type parameter, and a missing parameter name: each shows a clear error in the preview with the entry number and nothing applies.
5. The same element and parameter twice (once by ElementId, once by UniqueId): refused. 501 entries: refused. A name instead of an id: refused with the "IDs only" message.

## C. rename_element
6. Rename a floor plan view, a section, a view template, a sheet name, a sheet **number** (`property: number`), a level, a grid, a room name, a room **number**, a wall type, a door family type. Each shows the old and new text in the preview; after applying Revit shows the new names (project browser, level head, grid bubble, room tag).
7. Renaming a level to the name of another level: preview says the name is already used. A new name equal to an existing sheet number: refused. A view name that exists in another view type (floor plan vs ceiling plan): allowed.
8. Two renames in one call to the same new name: both flagged. A name with `:` or `[` : refused with the character named. An empty name: refused.
9. Force a clash our pre-check might miss (for example a name that differs only in letter case, or a type name that exists in another family): note if Revit refuses at apply; the message must be Revit's own and the model unchanged.
10. A wall (not a type) given to rename: "Renaming is supported for ..." error. `property: number` on a level: error.

## D. move_elements
11. Move one wall by `{x: 1000}`: preview shows its middle point +1000 in x; apply: it moves 1 m east; hosted doors/windows move with it. One Undo entry. Move by `{z: 500}` a column or a door-less element.
12. A pinned element: refused in the preview. Vector all zero: refused. A vector with `x: 1000000000`: refused as probably not millimetres.
13. Move two elements and a door hosted in one of them in the same call: see whether the door ends up moved once (note the result).

## E. rotate_elements / mirror_elements / copy_elements
14. **rotate** 3 elements 90 degrees with `center_mm {x:0, y:0}`: they turn counter-clockwise seen from above (check in plan). Then without `center_mm`: they turn about the centre of their combined box; the preview states that centre. A negative angle turns clockwise. 0 and 360: refused.
15. **mirror** a wall and a door-hosting wall about a vertical line given by two points (for example along grid A): default (keep original) creates mirrored copies and returns their ids; with `keep_original: false` the elements flip in place. Two identical points: refused. A level: refused in the preview.
16. **copy** one wall with `offset_mm {x: 3000}` and `count: 3`: three copies at 3, 6 and 9 m; the result lists new ids per copy; a column and a hosted door also work (note what happens to the door). `count: 51` and 21 elements x 50 copies: refused with the numbers.
17. Preview of each shows positions before/after as points; remember they are reference points, not whole elements.

## F. change_type
18. Change 3 doors of type A to type B (same family or another door family): preview shows "Family : Type" before and after; apply; Properties shows B. If B is not loaded/active yet it still works.
19. A wall given a door type: preview error "not valid for this element" with `canApply: false`. A type id that is not a type: error. Elements already of that type: "unchanged", nothing to apply.
20. Note whether any element got a new id (the result's `ids` list shows from/to; normally both the same).

## G. delete_elements (needs `allowDelete`)
21. Preview delete of one wall that hosts two doors and has a dimension and a tag: the preview lists the wall plus "ALSO DELETED" rows for the doors, dimension and tag, and the warning says how many EXTRA elements, by category, and "hard to reverse". Numbers match what Revit really deletes (compare after applying: `deletedTotal`, `extraDeleted`).
22. Apply: all gone; **one** Ctrl+Z brings back the wall, doors, dimension and tag.
23. Delete a level that has views and elements: the preview lists the dependents (views, elements); note whether the list is complete (the apply cancels with a message if Revit deletes more than previewed, in a non-workshared model).
24. Delete a family type that has placed instances: instances are listed as dependents.
25. Delete the **active view**: refused in the preview. Delete a pinned element: preview warns that pinned elements are deleted without warning.
26. In a **workshared** model repeat 21: the preview says dependents come from the dependency query and may be incomplete; after applying, the result reports the real extra count. Note differences.
27. During the preview in a non-workshared model: Revit's Undo list stays empty and no dialog appears (the preview uses a deletion that is rolled back). Report if something appears.
28. With no element selected nothing is needed; 501 ids: refused.

## H. set_workset (workshared model)
29. In a **non-workshared** model: a clear message that the model has no worksets (also for a preview).
30. In the workshared copy: ask without a valid `workset_id` (for example 9999): the error lists user worksets (number = name). Move 3 elements to workset 7: preview shows before and after workset names; apply; Properties shows the new workset. One Undo entry.
31. Target workset closed: refused with the name. Target owned by another user: refused. An element checked out by another user: refused for that element only in the preview. A type: refused.
32. Note whether Revit asks for / borrows elements from central during the preview (it should not) and during the apply.

## I. Batch and safety
33. In `batch`: rename + move + set_parameter_bulk together, preview then apply: one Undo entry, one Ctrl+Z reverts all three. A failing step (a duplicate name) rolls back the whole batch.
34. Open the audit file `%LOCALAPPDATA%\BIMRadar\Mcp\audit\<today>.jsonl`: previews, denied applies, applies, rollbacks are logged for these tools.
35. Revit warnings: apply a move that breaks a wall join or leaves an opening: the result has `revitWarnings` and no dialog appeared.

Things to report back if different from the description: whether the delete preview's dry deletion leaves anything in Undo or shows a dialog (27), whether Revit refuses a rename our preview accepts (9), what happens to doors when wall and door are moved together (13) and copied (16), whether a type change gave a new id (20), workset checkout behaviour (32).
