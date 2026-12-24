# T12 live checklist: workflows (needs Revit)

Do on Revit 2022 and 2025. Write what you saw for any failure.

## Setup
- [ ] Routines: (a) read-only, returns `{ ids = [...] }`; (b) changes the model, takes `ids` (Elements) and `level` (Text); (c) changes the model, takes `level`; (d) throws an error on purpose.
- [ ] Claude Desktop **closed** and Stop pressed (listener stopped). Also once through the pyRevit route.

## Builder (Manage > Workflows)
- [ ] New, name, group; Add routine a, b, c. Untick, Move up/down, Remove.
- [ ] Value from: Fixed, Ask me at start, From step 1 (after a test run the name `ids` is offered).
- [ ] A bad value shows a plain sentence under its row; Save is off. Save works and the dropdown updates.
- [ ] Delete and Duplicate. Read-only team folder: Save and Delete off.
- [ ] Parameters tab of a routine: Add, Edit, Remove, Move; each type; Choice options; Save; run it.
- [ ] Manage fits at 100 %, 125 % and 150 % scaling; the "Edits" header is whole.

## Running
- [ ] The dropdown shows "Workflows" above the routines; a recipe with a tool step is not listed.
- [ ] Two steps with the same question name: asked once.
- [ ] One confirm box; Cancel changes nothing.
- [ ] After OK: **one** entry "BIMRadar: <name>" in the Undo list, and **one Ctrl+Z** reverts every step.
- [ ] Put (d) as step 2: the message names step 2 and the line; step 1's change is **not** in the model; no Undo entry.
- [ ] Test run: results listed per step, model unchanged, no Undo entry.
- [ ] Cancel between steps (use a slow routine): everything rolled back. Also press Cancel during the last step. Also close the window with X and press Esc.
- [ ] Only read-only steps: no confirm box, no Undo entry.
- [ ] Delete a routine used by a workflow: the run is refused before anything happens.
- [ ] A routine with a risky call: listed in the confirm box.
- [ ] Single routines from the dropdown behave as before.
- [ ] Audit log: step lines and one `run_workflow` line with `source=ribbon`.

## With Claude (listener on)
- [ ] Ask Claude to save a workflow with `save_recipe`: it appears after Manage > Refresh and runs from the dropdown.
