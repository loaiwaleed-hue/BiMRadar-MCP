# N2 live checklist (Navisworks Manage + Revit, on a copy of a federated model)

Setup: install the CI build (server and both plugins together), open the NWF/NWD in Navisworks, open the duct and structural RVT files in Revit, start MCP in both.

## Sets
- [ ] `list_sets` shows the folders and sets of the file, with the right types; `count_search=true` counts.
- [ ] `create_search_set` Element/Category equals Ducts, folder `BIMRadar test`: preview count matches Find Items; nothing created. Apply; the set appears and selects the same items.
- [ ] One Ctrl+Z removes set and folder.
- [ ] `equals` with different letter case, `contains`, `exists`, `not_equals`, a numeric value: note what each matches.
- [ ] `or_groups` Ducts OR Pipes finds both.
- [ ] `overwrite=true` changes the set in place.
- [ ] `create_selection_set` from the current selection, and from ids.
- [ ] `delete_set`: refused with Allow delete off; refused for a non-empty folder; Undo restores a deleted set.

## Clash tests
- [ ] `create_clash_test` hard_conservative / clearance / duplicates: each shows the right type, tolerance (mm in a metre and a feet model) and linked sets in Clash Detective.
- [ ] `create_clash_test` with item ids.
- [ ] `update_clash_test` changes tolerance only; sets stay.
- [ ] `clash_between` preview shows both counts; apply asks Yes/No; No changes nothing.
- [ ] Yes: two sets, one test, results; counts match Clash Detective. Run again: same sets and test, no duplicates.
- [ ] Undo after `clash_between`: record what comes back (test, sets, old results).

## Recipe
- [ ] Check the property names of a duct in the Properties window; adjust the recipe in `docs/decisions/N2-sets-clash-recipes.md` if they differ.
- [ ] `save_recipe` the recipe "clash ducts on {{level}} vs structural framing, 10 mm, then clash_to_revit color". Files appear under `%APPDATA%\BIMRadar\Mcp\recipes`.
- [ ] `run_recipe` with a level, default dry run: step 1 previews, step 2 skipped, nothing changes.
- [ ] `dry_run=false`: confirm in Navisworks; ducts red and framing yellow in the active Revit view. Note the time per step.
- [ ] A level with no clashes: step 2 skipped, run ok.
- [ ] Revit writes switched off: step 2 fails with the switch named; step 1 stays.
- [ ] Undo: one Ctrl+Z in Revit removes the colours only.
- [ ] Quit Claude, start a new chat: `run_recipe` works from the saved file alone.
- [ ] Recipe with a routine step (dry run, then apply); `delete_recipe` moves it to `.trash`.
- [ ] Team folder set: `save_recipe` with `store=team`; `list_routines` does not show a `recipes` entry.
