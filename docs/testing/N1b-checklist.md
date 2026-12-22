# N1b checklist: Navisworks read tools (owner, real Navisworks)

Do N1a's checklist first. Use a copy of a small NWF with at least two appended models, one exported from Revit. Call the tools with `call_navisworks_tool`. Note any error text containing `MissingMethodException` or `TypeLoadException` (it names the wrong stub).

1. `list_models`: same files as the UI; `sourceFileName` is the .rvt for the Revit model.
2. `get_selection_tree` without arguments lists the model roots; with `item_id` and `depth` 2 it matches the Selection Tree window (names, order).
3. `get_item_properties` on a wall: compare a few values with the Properties window (text, length, yes/no, date). `revit.elementId` equals the id in Revit. Note whether a UniqueId appears, and under which category and property.
4. Pick a geometry leaf below an element: `revit.foundOnAncestorId` is set and right.
5. `search_items` `{"category":"Element","property":"Category","op":"equals","value":"Walls"}`: `method` is `search` (if `scan`, send the log line), total matches Find Items.
6. `op` `contains`, `exists`, a numeric `equals`, and paging with `offset`.
7. Select three items by hand (including one with no GUID if any): `get_current_selection` returns them with ids.
8. `select_items` with ids from a search: they highlight in the window. With `[]` the selection clears. With one bad id nothing changes. The Undo list gains no entry.
9. Close and reopen the file: GUID ids from before still resolve. After appending another model, list again.
10. On the largest model you have: time `get_selection_tree` (`depth` 10), a broad `search_items`, and `get_item_properties` by a GUID not listed before. Note `complete` and any timeout or freeze.
