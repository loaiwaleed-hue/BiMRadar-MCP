# T13 decisions: pin a routine or workflow to the ribbon (#36)

## What the person does
Manage > select a routine or workflow > **Pin to ribbon…**: name (prefilled), icon (12 built-in, or "My own picture…" for a PNG), panel ("My Tools", another pinned panel, or a new name) > OK. The same line shows **Edit pin…** and **Unpin**. No JSON, no paths.

## Binding
- A pin is `kind` (routine or workflow) + `store` + `id`. Never a row number, so Quick Access buttons and shortcuts stay right when lists change.
- 30 command classes `PinSlot00..29` (`tools/gen_pin_slots.py`). A pin keeps its slot for life; editing does not change it.
- A slot freed while Revit runs is not reused until restart (`PinSession`). After that, never-used slots are handed out first, then the one freed longest ago, so an old shortcut is reused as late as possible.
- If another Revit session reuses a slot, this session does not draw that pin until restart, and the old button does nothing.
- A missing or damaged target: the click says so, runs nothing and offers **Unpin this button**.

## Running
The click goes to `RoutineRunFlow` / `WorkflowRunFlow`, the same code as the dropdown: parameters or questions, confirm when it changes the model or has risky calls, one Ctrl+Z, `source=ribbon`. No AI, server, pipe or listener. No MCP tool pins anything (the owner pins from the window).

## Both routes, one mechanism
- **Add-in:** official `PushButton`s. Revit cannot remove or move an item, so an unpinned button is hidden at once and not created at the next start. Moving a pin to another panel hides the old item and adds one in the new panel. A panel BIMRadar made is hidden while empty. A panel of the same name from another BIMRadar tool is reused.
- **pyRevit:** the same DLL adds the buttons through `Autodesk.Windows`, like the T10 dropdown. No script folders are generated and no pyRevit Reload is needed (this replaces the ticket's `script.py` folders).
- Only the route that owns the Revit session (T1 mutex) draws pins, so there is one copy.
- "MCP" is refused as a panel name: it holds BIMRadar's own buttons.

## Files
- `%APPDATA%\BIMRadar\Mcp\pinned.json`: atomic write, `.bak`. Each change re-reads the file first. A damaged file counts as no pins and Manage says so; it is copied to `pinned.json.damaged` before the next write and the good `.bak` is left alone. A file that is only locked is never overwritten.
- `pin-icons\<id>-16.png / -32.png`: the person's pictures, scaled at 96 DPI with proportions kept. PNG only (ticket also named SVG: dropped, it needs a renderer), up to 5 MB and 4096 px. Old picture files are not deleted.
- The pin stores the description at pin time for the tooltip, so drawing the ribbon never reads a (slow) team share. Edit pin refreshes it.
- Built-in icons: `tools/icons/make_pin_icons.py`, embedded in the DLL; `scripts/package.ps1` fails when a DLL lacks one.

## Reset settings
`SettingsStore.Reset`: four switches on, team folder and other keys kept, after a confirm. A file that does not parse is copied to `settings.json.damaged-<time>`, the team folder is recovered from the text when possible (otherwise the window says to set it again), and the last `.bak` is not touched.

## Follow-ups
- "Export as pyRevit tool" (a button folder to share with the team): not in this ticket.
- SVG pictures.
