# N1c checklist: Navisworks clash tools (owner, real Navisworks Manage)

Do N1a and N1b first. Use a **copy** of a small NWF with two appended models (one from Revit) and two clash tests, one with a manual group. Note any `MissingMethodException` or `TypeLoadException` text (it names the wrong stub).

1. `list_navisworks_tools`: the eight clash tools are listed, no note. In Simulate (if available): no clash tools, a note says why, the other tools work.
2. `list_clash_tests`: names, status, last run and counts per status match Clash Detective.
3. `get_clash_results`: compare distance and position (mm) with the Results tab for two clashes, including a document in feet; item1/item2 and their Revit Element ID; group, assigned to, comments. Try `status`, `group`, `offset`.
4. `set_clash_status` preview, then apply on 3 results. **Press Ctrl+Z once: are all 3 restored?** Note the name in the Undo list.
5. `assign_clash` and `comment_clash`: visible in the UI; undo again. Existing comments are kept, not duplicated.
6. `group_clashes` by list, then `by=level`, `grid`, `item1_property`: manual group untouched by the last three; undo restores.
7. `run_clash_test`: preview lists the test; a confirmation appears; No changes nothing. After Yes, **does Undo restore the previous results?** (Decides whether the confirmation stays.) Try `all`.
8. `export_clash_report` html and xml: preview writes nothing; open both files; same `file_name` again is refused; with `overwrite=true` it replaces.
9. Turn `allowWrites` off: previews work, applies are refused.
10. On a test with thousands of results: time `list_clash_tests`, `get_clash_results` (limit 500), and `set_clash_status` on 500.
