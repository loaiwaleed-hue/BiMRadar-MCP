# T5 checklist: read, navigate and view-state tools (Loay, real Revit)

Needs a test model with walls, doors, levels, at least two rooms (one placed and enclosed; ideally one not placed and one not enclosed),
a floor plan, a 3D view and a sheet with a view on it. Start BIMRadar MCP and connect Claude Desktop as for T3.
You can type everything below to Claude in plain words; tool names are for reference. "IDs" always come from the previous answers.
Repeat the whole list on at least Revit 2022 (or the oldest you have) and the newest you have; 2024+ and older use different ElementId types.

## A. Read tools (nothing may change; Revit's Undo list stays empty)
1. `list_categories`: Walls, Doors, Rooms ... with counts that match Revit (select all walls with a filter, compare). With `only_with_elements=false` more rows appear (count 0).
2. `list_levels`: names and elevations in **mm** match the level heads in an elevation view.
3. `list_views`: floor plans, sections, 3D; `view_type: "floor plan"` returns only plans; `include_templates=true` adds templates (`isTemplate: true`). A view that sits on a sheet shows its `sheetNumber`.
4. `list_sheets`: number, name and the ids of the placed views; the ids match `list_views`.
5. `list_rooms`: number, name, level, area in m2 (compare with a room tag). The not placed room says `not_placed`, the open one `not_enclosed`, the normal one `placed`.
6. `list_element_types` with `Doors` and with `OST_Walls`: family and type names match the Type Selector. `category: "Nonsense"` gives a clear error.
7. `query_elements` with `Walls`, `limit: 2`: total is the number of walls, 2 returned, `truncated: true`, `nextOffset: 2`; asking with `offset: 2` gives the next ones; the last page has `truncated: false`.
8. `query_elements` filters (check each against Revit):
   - `type_id` of one wall type: only walls of that type.
   - `level_id`: only elements of that level (doors and walls both).
   - `view_id` of a floor plan: only elements visible in that plan (walls on other levels are missing); a hidden element is missing.
   - `parameter_filter` `{parameter:"Mark", op:"empty"}` then `not_empty`; `{parameter:"Comments", op:"contains", value:"x"}` after you typed x somewhere; `{parameter:"Unconnected Height", op:"gt", value:2500}` (mm); `lt`; `equals` on a text parameter in other letter case.
   - `parameters:["Mark","Unconnected Height"]` returns the values (height in mm).
   - a bad op (`like`) and a name instead of an id give clear errors.
9. `get_element` with an ElementId and then with its UniqueId (same answer): category, family, type, level, location in mm (a wall shows start, end, length), bounding box in mm, parameters as shown in the Properties palette (for example "3000" for a length shown in mm, a Yes/No as Yes/No). Instance and type parameters are both there. A very long text parameter is cut with an ellipsis.
10. `get_selection`: select two walls in Revit, ask; both come back. Select nothing: empty list.
11. `get_model_warnings`: groups match Review Warnings (Manage > Inquiry > Review Warnings) in text and count; element ids in a group exist.

## B. select_elements (read level; no Undo entry)
12. Ask Claude to select two walls by id: they highlight in Revit. Ask `mode: add` with a door: three selected. `mode: remove` with one wall: two left. The Undo list does not change.
13. Select with one valid and one wrong id: selection set, wrong id reported in `missing`. With only wrong ids: error, the selection is unchanged.

## C. export_view_image
14. Ask for the active view's image: a path under `%TEMP%\BIMRadar\Mcp\images\<timestamp>.png`; open it: it shows the view as on screen. `pixel_size: 800` is smaller.
15. Ask for another (not active) view by id, and for a 3D view, and for a sheet: each gives its own png. A schedule and a view template are refused.
16. Ask twice in a row: two different files; nothing is overwritten. Revit's Undo list is unchanged. (If the file name Revit produced has the view name added, the tool renames it to the plain timestamp name.)

## D. View-state tools (need `allowWrites`)
17. With `allowWrites` **off**: ask to isolate two walls. A preview comes back with `applyEnabled: false`; applying is refused naming `allowWrites`. Nothing changes.
18. Turn `allowWrites` on. **isolate_elements** with 3 element ids in the active plan, preview then apply: only those 3 stay visible, Revit shows the light-bulb "Temporary Hide/Isolate" frame. Undo list: one entry "BIMRadar: Isolate elements" (or no entry, if Revit treats a temporary mode as not undoable: note which). Isolate again with other elements: replaced, no error.
19. An element that is not visible in that view (another level): the preview shows an error for it and `canApply: false`.
20. **reset_isolate**: everything is back; asking again says nothing to change. With a `view_id` of a view that is not open, also works (note if not).
21. **hide_elements** with 2 ids: preview, apply: they disappear in this view only (check another view). One Undo entry "BIMRadar: Hide elements"; one Ctrl+Z brings them back. Hiding them again: "nothing to change".
22. **unhide_elements** with the same ids: back. An id that is not hidden is skipped (preview `unchanged`).
23. **override_color** `{elements:[...], color:"#FF0000"}`: preview shows before / after; apply: those elements are red in this view (surface fill and cut pattern; check a wall in plan and in a section); one Undo entry "BIMRadar: Override colours". Another view is unchanged.
24. **override_color** `color_by_parameter` `{category:"Doors", parameter:"Fire Rating"}` (or "Mark", "Type Name" ...): each distinct value has its own colour, empty values share one colour, the result has a `legend` (value, colour, count) that matches what you see. A parameter with more than 50 values is refused with a clear message.
25. **override_color** with `clear_overrides:true` and the same elements (then with `category:"Doors"`): the colours are gone; line weights you set by hand before are still there. Ctrl+Z after an apply restores the previous state exactly.
26. Run `export_view_image` after 23 and 18: the picture shows the colours and the isolate.
27. In `batch`: isolate + override_color together, preview then apply: one Undo entry, one Ctrl+Z reverts both.

## E. Safety
28. Open the audit file `%LOCALAPPDATA%\BIMRadar\Mcp\audit\<today>.jsonl`: view-state previews, denied applies and applies are logged; read tools are not.
29. Ask for 2000+ elements in one view-state call: a clear "too many" error, nothing changes.
30. Close all views / have no active view (only a schedule or sheet active): view tools without `view_id` give a clear message (sheet, schedule) instead of failing.

Things to report back if different from the description: whether temporary isolate leaves an Undo entry (step 18), whether reset/isolate works on a view that is not open (step 20), the name of the png Revit really writes (step 16).
