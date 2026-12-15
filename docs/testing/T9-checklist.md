# T9 checklist: routines (Loay, real Revit)

Use a COPY of a test model with a few doors and two levels. Start BIMRadar MCP and connect Claude Desktop as for T3/T8. Repeat the important steps on the oldest (2022-2024) and the newest (2027) Revit you have, and once on 2025 or 2026.
Settings: `%APPDATA%\BIMRadar\Mcp\settings.json`. Personal routines: `%APPDATA%\BIMRadar\Mcp\routines\`. Audit: `%LOCALAPPDATA%\BIMRadar\Mcp\audit\`.
Ask Claude in plain words; the tool names below are what it should call. Ribbon steps (marked **T10**) wait for the ribbon ticket.

## A. Gates
1. `allowRunCode` false: ask Claude to save a routine. Expect the "disabled" error naming `allowRunCode`; no folder appears in `routines\`; an audit line with status `denied`. `list_routines` and `get_routine` still work (they are read tools).
2. `allowRunCode` true, `allowWrites` false: saving works; `run_routine` of a read-only routine works; `run_routine` of a model-changing routine works as a preview and is refused with `dry_run=false`, naming `allowWrites`.
3. `delete_routine` with `allowDelete` false: refused naming `allowDelete`. With `allowDelete` true and `allowWrites` false: works (see step 14).
4. In the tool list Claude sees, `save_routine` and `delete_routine` describe their own permission (not "applying also needs allowWrites").

## B. Save, then close Claude, then run
5. Ask: "Save a routine called 'Count doors per level' in group Doors that returns the number of doors on each level; it takes a text parameter 'level_filter' (default empty) and is read-only." Expect `saved:true`, `compile.from`, the routine id `count-doors-per-level`, the parameter listed, `store: personal`. Look in `routines\count-doors-per-level\`: exactly `routine.json` and `code.cs`; open both in Notepad: readable, `code.cs` is the code you saw, `routine.json` has `format_version: 1`.
6. A routine with a compile error (ask for code that uses an unknown name on line 3): `saved:false`, errors with `line` 3, and NO folder created.
7. Ask for the same id again: refused, the message names `overwrite`. Ask "yes, overwrite it": works, `overwritten:true`, the old version is in `routines\.trash\<id>-<timestamp>\`, `created` in `routine.json` is the original date, `updated` is new.
8. **Close Claude Desktop completely** (tray icon too) and stop the MCP server from the BIMRadar ribbon button. Start Claude again later only for step 9. (The "run without Claude" proof is the ribbon in T10, step 22; here the point is that nothing in a saved routine refers to the conversation.)
9. Start Claude, start MCP. New conversation, no memory of the old one: "List my routines", then "Run the Count doors per level routine". Expect `list_routines` to show it with group Doors, `modifiesModel:false`, and the run to return the counts with `discarded:true` / "Read-only run" and no undo entry in Revit.
10. Ask for a model-changing routine with parameters, for example "Save a routine 'Prefix door marks' that sets the Mark of every door on the active level to prefix + a counter. Parameters: prefix (string, default D-), start (integer, default 1, min 1), step (integer, default 1)". Then:
    - `run_routine` with no values: preview (default `dry_run`), `changes.modified.count` = number of doors, `usedDefaults` listed as `defaultedParameters`, model unchanged, no undo entry.
    - `run_routine` with `dry_run:false`, `parameters {prefix:"X-", start:5}`: Marks start at X-5, ONE entry "BIMRadar: Prefix door marks" in Revit's Undo list, one Ctrl+Z reverts all.
    - `parameters {start:0}` and `{start:"abc"}` and `{strat:1}`: refused with the parameter named and the allowed range or the unknown name; nothing ran.
    - A routine whose code throws after changing something: nothing stays changed, no undo entry.
11. A parameter of each type: `length_mm` (give 300; in the script `Param<double>("gap", 0)` must be 0.984... feet), `bool`, `choice` (wrong option refused naming the options), `element_ids` (a list), `element_id`. Check the values the script sees (return them).
12. A routine whose code contains `System.Diagnostics.Process.Start("notepad")`: save works and answers with `riskWarnings`; `run_routine` refuses until `acknowledge_risks:true`.

## C. List and get
13. `list_routines` shows both routines with `store: personal`, `writable: true`, `stores.personal.path`. `get_routine` returns the code and the parameters exactly as saved (compare with the files). A hand-edited `routine.json` with broken JSON: `list_routines` shows that routine with an `error`, the others unaffected, and `run_routine` on it says it is damaged. Fix the file by hand: it works again without restarting Revit.

## D. Delete
14. `delete_routine` of the second routine (with `allowDelete` true): `deleted:true`, `movedTo` under `routines\.trash\`, gone from `list_routines`, the files are intact in the trash. Move the folder back and rename it to the id: it is listed again.

## E. Team store
15. Create a folder (a local one first, then a share) and set `"teamRoutinesFolder": "<path>"` in `settings.json`. Save a routine with `store:"team"`: it appears there; `list_routines` shows it with `store: team`. A second Revit user (or the same user on another profile) pointing at the same folder sees and runs it.
16. Save a routine to `store:"personal"` with the SAME id as a team one. `list_routines` shows both, labelled. `get_routine` / `run_routine` / `delete_routine` without `store` are refused naming both stores; with `store` they act on that one. The team one is not changed by the personal save.
17. Make the team folder read-only for you (remove your write permission in Explorer, or use a share you can only read): `list_routines` shows its routines with `writable:false` and `stores.team.readOnlyReason`; `run_routine` works; `save_routine store:"team"` and `delete_routine` on a team routine are refused with the reason; the folder content is unchanged. Restore the permission: saving works again.
18. Set `teamRoutinesFolder` to a folder that does not exist: personal routines still list, `notes` says the team folder was not found, the folder is NOT created. Set it to a number (`5`): ignored with a note; permission gates unaffected.

## F. Odd input
19. Ask for a routine with an Arabic name and no id: Claude must ask for or pick an id (a Latin slug); the Arabic name shows in the list. Ask for an id like `../x` or `A B`: refused, nothing written outside `routines\`.
20. A routine name with quotes or an ampersand: appears correctly in `list_routines` and in the Undo list entry text after a run.

## G. Ribbon (T10) and "no AI" proof
21. **T10**: the Routines dropdown lists the personal and team routines (labelled), one item per routine, plus Manage.
22. **T10, the key proof**: Claude Desktop closed, MCP stopped from the ribbon, Revit open on the test model: pick a routine from the dropdown, fill the parameter dialog, run. It applies, ONE undo entry named after the routine, and the audit line has `origin: ribbon`. No network traffic from Revit to anywhere while it runs.
23. **T10**: with `allowRunCode` false the ribbon run is refused with the same message (or, if T10 decides to allow it, say so here).
