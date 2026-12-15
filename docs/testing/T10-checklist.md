# T10 live checklist: Routines ribbon (needs Revit)

Do on Revit 2022, 2025 and 2027 where you can. Tick each line; write what you saw for any failure.

## Setup
- [ ] Install the build. Personal store has 3+ routines: one read-only, one that changes the model, one with parameters of every type. Optionally a team folder.
- [ ] Claude Desktop is **closed**. In the BIMRadar tab press Stop (listener stopped).

## Dropdown, add-in route
- [ ] BIMRadar tab, MCP panel shows ONE "Routines" dropdown with icon; the last row is "Manage...".
- [ ] Unused rows are not visible (no empty "Routine 12" rows). If they are, note it: the hide approach needs changing.
- [ ] With 2+ groups the group headings show, greyed, and are not clickable. With one group, no headings.
- [ ] Same id in personal and team: both listed with (personal) / (team).
- [ ] Row tooltip says what the routine does and whether it changes the model.
- [ ] Arabic routine name and group show correctly.
- [ ] Add 60 routines: the list stops at the limit and "More... (N not shown)" appears and opens Manage; the rest can be run there.

## Click flow (Claude closed, listener stopped)
- [ ] Read-only routine without parameters: runs at once, result box shows output; document unchanged; no Ctrl+Z entry.
- [ ] Routine with parameters: dialog shows typed inputs. Test: text, number (type `١٢٫٥` and `12,5`), integer, bool, length mm, choice, element id with "Use selection", element ids. Bad input shows a message and does not run. Defaults button works.
- [ ] Close and reopen the dialog: last values are back (not element ids). Delete the routine's choice option in Manage: stale value is dropped.
- [ ] Model-changing routine: confirm box (Cancel default). Cancel changes nothing. OK applies; result shows counts.
- [ ] ONE Ctrl+Z undoes the whole run; the undo entry is named "BIMRadar: <routine name>" (also with an Arabic name).
- [ ] Settings: `allowRunCode` and `allowWrites` both false: ribbon runs still work; MCP `run_routine` (Claude open) is still refused.
- [ ] A routine with a risky call (Process.Start): the confirm box lists it; Cancel refuses; OK runs.
- [ ] A runtime error shows the message with line numbers; nothing changed.
- [ ] Long output: result is cut, "Copy output to the clipboard" copies all of it.
- [ ] Audit log line has source=ribbon.

## Manage window
- [ ] Opens from the last row; search filters by name, group and description.
- [ ] Edit name, description, group, parameters (JSON), code; Save. A compile error lists line and column and nothing is saved. Fixed code saves; the dropdown updates at once.
- [ ] Run from Manage works with unsaved edits blocked (Run is off until saved).
- [ ] Delete asks, moves to `.trash`, dropdown updates. Team routine: confirm mentions everyone.
- [ ] Duplicate team routine to personal: new id when taken; nothing overwritten.
- [ ] Read-only team folder (read-only share): fields read-only, banner, Run and Duplicate work.
- [ ] Team folder dialog: Browse works (2022 net48, 2025 net8, 2027 net10). Save writes only `teamRoutinesFolder`; other settings keep. A broken settings.json is not overwritten.
- [ ] Refresh picks up a routine another person added to the team folder.
- [ ] Nested TaskDialogs (confirm/result) appear above the modal Manage window.

## pyRevit route (add-in not installed)
- [ ] pyRevit extension only: ONE Routines dropdown on the BIMRadar tab, MCP panel, same layout and icons.
- [ ] pyRevit Reload: the dropdown comes back (within about 90 s).
- [ ] Click flow and Manage work as above.
- [ ] Both routes installed: only ONE Routines button; Status dialog line "Routines dropdown" says which route.

## Other
- [ ] Status dialog shows the Routines line.
- [ ] Revit starts without delay when the team folder is an offline share.
