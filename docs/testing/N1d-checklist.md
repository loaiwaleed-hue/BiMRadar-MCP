# N1d checklist: clash_to_revit (owner, Navisworks Manage + Revit)

Do the N1c checklist first. Use **copies**: two Revit models (A links B), an NWC of each appended in Navisworks, and one clash test between them.

1. Both models open (two Revit sessions). `clash_to_revit` find on 3 results: every side `found`, correct document, category and element. Note `sourceFile` and `matchedBy`.
2. Open A detached, then as a workshared local copy: still `found`. If the local copy is not, note its title; try `document_map`.
3. Close B's session, keep A: B's side says `linked_model_not_open`. Unload the link too and note the status.
4. Delete a clashing element in Revit: `not_found`.
5. Combined NWD of both NWCs: still `found`.
6. `select`: the elements are selected in both sessions.
7. `show_3d`: preview changes nothing; apply creates one view per document with a box around the elements; one Ctrl+Z removes it. Run again: the name gets ` (2)`.
8. `color`: preview, apply; red item1, yellow item2 in the active view; one Ctrl+Z removes both colours.
9. Turn the write switch off: find and previews work, apply is refused.
10. 50 results: note how long find takes.
