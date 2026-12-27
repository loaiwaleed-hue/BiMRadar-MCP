# T6 decisions: modify tools (#15)

## Permission levels

| Tool | Level | Why |
|---|---|---|
| set_parameter (T4), set_parameter_bulk, rename_element, move_elements, rotate_elements, mirror_elements, copy_elements, change_type, set_workset | write | They change the model but Ctrl+Z reverts them fully. |
| delete_elements | **delete** | Needs `allowWrites` and `allowDelete` (T4). Preview is allowed with the gate off; applying is refused naming the setting. |

No tool is marked `Irreversible`: that flag means "Ctrl+Z cannot revert it" and triggers a confirmation dialog (issue #16 is open for how that dialog interacts with the request timeout). A delete is one normal undo step. It is described as hard to reverse (not recoverable after save and close) in the tool text and in a preview warning.

## Choices

- **Delete preview is exact where it can be.** In a non-workshared model the preview asks Revit to delete the elements inside a transaction that is then rolled back, so the listed dependents are what Revit really deletes. In a workshared model even a rolled-back deletion could request element ownership from the central model, so there the preview uses `Element.GetDependentElements(null)` and says it may be incomplete. This is the one place a plan opens a (rolled-back) transaction; no group, no undo entry, nothing in the model changes.
- **Delete guard.** When the preview was exact and Revit would delete elements that were not listed, the apply throws and rolls back. When the preview was approximate (workshared model), it also rolls back and returns the extra ids; `accept_extra=true` goes ahead after the user agrees.
- **Preview rows.** Requested elements first, then at most 200 rows "ALSO DELETED (depends on a requested element)"; the warning gives the totals ("N requested and M EXTRA ... K in total"), the extra elements by category, pinned count, and the "hard to reverse" note.
- **Active view** cannot be deleted: reported as an item error.
- **Rename.** One tool, a list `renames` of {element, new_name, property}. `property` = `name` (default) or `number` (sheets, rooms). Kinds: views and view templates, sheets, levels, grids, rooms, types. System views are refused. Duplicate names are refused in the preview for levels, grids, sheet numbers, room numbers, views (same view type, templates separately) and types (same class, category and family), against the names that stay and the other new names of the same call. Names that differ only in letter case are a warning. If Revit still refuses while applying, its own message is returned and the whole call rolls back. Sheet names and room names may repeat in Revit and are not checked. Swapping two names in one call is refused by Revit; the tool says so.
- **Name characters** `\ : { } [ ] | ; < > ? ` ~` are refused up front (Revit's rule), control characters and names over 250 characters too.
- **move / rotate / mirror / copy** take mm vectors and points `{x, y, z}` (missing axes 0), angles in degrees (positive = counter-clockwise seen from above). Pinned elements are refused for move, rotate and in-place mirror. The preview shows each element's reference point (location point, middle of its location line, or bounding-box centre) before and after; that is a preview aid, Revit moves the whole element.
- **rotate** axis is always vertical. Without `center_mm` it passes through the centre of the combined bounding box of the elements; the used centre is stated in the preview.
- **mirror** plane is vertical through two plan points (z ignored). `keep_original` defaults to **true** (like Revit's Mirror command with "Copy" ticked); false mirrors in place. `CanMirrorElement` is checked per element.
- **copy** `offset_mm` is the offset of the first copy; `count` (default 1, max 50) places further copies at 2x, 3x ... the offset. Elements x count at most 1000. Result lists the new ids per copy (at most 1000 ids per list).
- **change_type** takes one target `type_id` for all elements. Per element: `CanHaveTypeAssigned`, then `IsValidType`; failures block the apply. An inactive family type is activated first. Revit returns InvalidElementId when the element keeps its id (normal case); the result maps old to new ids either way.
- **set_workset** refuses non-workshared models with a clear message (even in preview). `workset_id` is the workset number; there is no list tool yet, so the preview always lists the user worksets and a wrong number is refused with that list. Closed worksets, worksets owned by another user, types, and elements checked out by another user are refused.
- **set_parameter_bulk** reuses the same per-element planner as set_parameter (extracted to `Tools/Modify/ParameterPlanner.cs`; set_parameter now calls it, behaviour unchanged). Entries: {element, parameter, value}, max 500; the same element and parameter twice is refused; one bad entry blocks the call.
- **Limits.** 500 elements per call (200 renames, 500 bulk entries, 50 copies, 1000 new elements), absolute coordinates within +-10 km.
- **Shared code.** Revit-free logic lives in `src/Shared/ModifyLogic.cs` and is unit-tested. No existing Shared file was changed. `Tools/Write/SetParameter.cs` and `Tools/ToolRegistry.cs` were touched (refactor to the shared planner; registration).
