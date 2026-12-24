# T13 live checklist (pin to ribbon)

Run on one net48 year (2022-2024) and one of 2025-2027. Add-in route first, then pyRevit only, then both.

## Pin
- [ ] Manage > a routine with parameters > Pin to ribbon… > OK: a "My Tools" panel with the button appears **at once** on the BIMRadar tab.
- [ ] Name, icon, two-line label and tooltip look right; light and dark theme.
- [ ] Pin a workflow to a new panel; pin a third into "My Tools".
- [ ] My own picture: a large non-square PNG, a tiny one, a text file renamed .png (clear message).
- [ ] Edit pin: new name and icon show at once. Move it to another panel: one button only; move it back.
- [ ] Unpin: the button hides at once; an emptied panel hides; after restart it is gone.
- [ ] Restart Revit: all pins come back with name, icon, panel.

## Run
- [ ] With Claude Desktop closed and Stop pressed: parameters / questions, confirm for model changes, one Ctrl+Z.
- [ ] Add a Quick Access button and a keyboard shortcut for a pin; add more routines; it still runs the same one.
- [ ] Delete the pinned routine, click the button: plain message, "Unpin this button" works. Same for a team item with the team folder unreachable (choose Close; the pin stays).
- [ ] Damage routine.json of a pinned routine, click: says damaged.

## Routes
- [ ] pyRevit only: buttons appear without Reload, run, survive a pyRevit Reload (no duplicates).
- [ ] Both installed: one copy of each button.

## Files and settings
- [ ] Break pinned.json: no pinned buttons, Manage says so, pinning works again.
- [ ] Break settings.json: Settings says it cannot be read; Reset settings asks, then all switches on, team folder kept.
