# T7 decisions: create and export tools (#16)

## Permission levels

| Tool | Level | Why |
|---|---|---|
| create_wall, create_floor, create_ceiling, create_column, create_beam, create_level, create_grid, create_room, create_floor_plan, create_3d_view, create_section, create_elevation, create_sheet, place_view_on_sheet, create_schedule, create_view_filter, create_view_template, create_dimension, create_tag, create_text_note, place_family_instance | write | They add elements; one Ctrl+Z reverts a call. Preview is always allowed; applying needs `allowWrites` (T4). All can run inside `batch`. |
| export_pdf, export_ifc | read | They do not change the model, like T5's `export_view_image`. They write only NEW files into a target folder. Overwriting is separately gated by `allowExportOverwrite`. |

## Write tools

- `dry_run` defaults to true. Each apply is one TransactionGroup named "BIMRadar: <action>". Revit warnings come back in `revitWarnings`. Every call is audited.
- Inputs are IDs only, lengths in mm, angles in degrees, areas in m2. Results are bounded. Every create tool returns the new `elementId` and `uniqueId` (or a `created` list).
- Boundaries (floor, ceiling) are one closed polygon, 3 to 200 points, minimum edge 10 mm, area at least 0.01 m2, no self-intersection. No holes in this ticket.
- Limits live in `CreateLimits` in `src/Shared/CreateLogic.cs` (height 200 m, text 2000 characters, 50 schedule fields, 10 filter categories, 25 export views).
- Section direction: the section looks to the LEFT of the line P1 to P2. The apply self-checks the created view direction and flips the convention once if needed (see verification risks).
- Name clashes for new views, sheets, levels, grids, schedules, filters and templates are checked in the preview.
- `place_family_instance` supports point-based, two-level (columns) and hosted (needs `host_id`). Other placement types are refused with a message instead of guessing.
- A batch step cannot use an element created by an earlier step of the same batch (ids do not exist at preview time).

## Export rules

- Files go only into the target folder. Default: `%USERPROFILE%\Documents\BIMRadar\Exports\<timestamp>`. A `folder` argument overrides it; relative paths and invalid names are refused; file names are sanitised.
- `dry_run` defaults to true: the preview lists folder, planned files, `overwriteCount` and `canApply`, and works with all gates off.
- **Overwrite and the confirmation timeout (issue #16 note).** A confirmation dialog would run inside the 30 s request timeout, so no dialog is used. Instead: overwriting an existing file is refused unless the call has `overwrite: true` AND `allowExportOverwrite` is on in settings.json. Without the gate the call fails with the "disabled" error naming the setting; with the gate but without the flag it fails asking for `overwrite: true`. New files need neither.
- Files written are found by a before/after snapshot of the folder (size and time) and returned as `paths`. If Revit reports success but no file changed, the call fails. `revitReportedSuccess` is returned.
- PDF: up to 25 views per call, `combine` default true. With `combine: false` the file names are chosen by Revit, so any existing `*.pdf` in the folder counts as a possible overwrite.
- IFC: runs inside a Transaction that is always rolled back (Revit requires one); no undo entry, no model change.
- Image export is T5's `export_view_image`; nothing new.
- Exports are audited through the same JSONL audit log.

## Code layout

- `src/Shared/CreateLogic.cs` (new, Revit-free, tested), `Tools/Create/*`, `Tools/Export/*`.
- Namespaces are `CreateTools` and `ExportTools` so Revit's own type names stay visible (same reason as T5's `ViewTools`).
- Cross-cutting file touched: `Tools/ToolRegistry.cs` (registration only). No other existing Shared file changed. The installer (T11) is untouched.
