# T7 checklist: create and export tools (Loay, real Revit)

Use a COPY of a test model (never a live project) with at least two levels, a few walls, grids, a floor type, a ceiling type, a title block family loaded, a door family and a column family loaded, one room-enclosing set of walls and one open area.
Start BIMRadar MCP and connect Claude Desktop as for T3. Type everything in plain words; IDs come from earlier answers. Repeat on the oldest and the newest Revit you have (ElementId type differs: 2024+).
General rule for EVERY apply below: first ask for the preview (nothing changes, Undo list empty), then apply with `dry_run=false`; the Undo list shows ONE entry "BIMRadar: <action>" and one Ctrl+Z reverts it completely. The result lists new element ids and unique ids.

## A. Gates
1. `allowWrites` false: preview of create_wall works (`applyEnabled: false`), applying is refused naming `allowWrites`. Same for create_floor and create_sheet. Nothing changes.
2. `allowWrites` false: a PDF export preview works; applying a NEW-file export works (read level). Overwriting is covered in section H.

## B. Walls, floors, ceilings, columns, beams
3. create_wall from (0,0) to (5000,0) on Level 1, height 3000: wall appears 5 m long, 3 m high. A zero-length or under 10 mm wall: refused in the preview.
4. create_floor with a 5000 x 4000 rectangle: floor on the level, boundary correct, top at the level. A self-intersecting bow-tie, fewer than 3 points, area under 0.01 m2: each refused with a clear message.
5. create_ceiling with a rectangle: ceiling at the default offset (2700 mm above the level); an explicit offset works.
6. create_column at a point on Level 1 with a top level, and without a top level (height from offset): check top elevation. create_beam between two points: beam sits at the expected height.

## C. Levels, grids, rooms
7. create_level at 6000 mm: level exists, name as given; a duplicate name is refused in the preview. create_grid from two points: grid exists; a parallel/overlapping duplicate name refused.
8. create_room with a point inside the enclosed walls: room with area; a point outside walls or inside an existing room: refused or rolled back with a message, no empty room left behind.

## D. Views
9. create_floor_plan for a level without a plan; one that already has a plan: Revit's message or our clash message. create_3d_view with and without a section box around given elements.
10. create_section along a line: **check which way the view looks** (it must look to the left of P1 to P2 seen from above) and compare with `looksToward` in the result. Depth and height as asked. Repeat with a line drawn the other way: the view must look the opposite way. Note any case where the tool retried with the other convention.
11. create_elevation: create all four indexes in a plan; note which compass direction each index gives and whether it matches `looksToward`.

## E. Sheets and schedules
12. create_sheet with and without a title block, number and name; a duplicate number refused. place_view_on_sheet: a plan view, a schedule; a view already on another sheet is refused with Revit's reason.
13. create_schedule for Doors with 3 fields: schedule appears with those columns. An unknown field name: the call rolls back and lists valid field names.

## F. Filters, templates, annotations
14. create_view_filter with a category and a rule (for example Mark contains "A"): filter appears in the view with colour and visibility as asked; check text and number rules with their units. A category that cannot be filtered: refused.
15. create_view_template from a view: template appears with the given name.
16. create_dimension between two parallel walls in a plan: dimension measures the wall faces; between two grids. A section view or non-parallel walls: refused.
17. create_tag on a door in a plan; on R2022 check the tag type is the one asked. create_text_note with text, position and type; over 2000 characters refused.

## G. place_family_instance
18. A door in a wall (host_id), a column on a level, a two-level column. A face-based or line-based family: clear refusal. A symbol not yet active is activated. Rotation in degrees: check direction (counter-clockwise from above).

## H. Exports
19. export_pdf for 2 views, default folder: folder `Documents\BIMRadar\Exports\<timestamp>` is created; `paths` lists the files; PDF opens, one combined file. `combine: false`: separate files.
20. Run the same export again into the SAME folder (`folder` given): refused ("needs overwrite") with the gate off; with the gate on but no `overwrite`: refused asking for `overwrite: true`; with the gate on and `overwrite: true`: the file is replaced. The preview shows `overwriteCount` each time.
21. 26 views: refused. A relative folder or invalid characters: refused. A read-only folder: Revit's or the OS message.
22. export_ifc of the model, and with a `view_id`: .ifc file is written; open it. Check the Undo list stays empty and the model is not marked changed. Time a big model: if it exceeds 30 s, note what the client sees and whether the file still finishes.
23. The audit log (settings folder) has one line per call, including previews and refusals.

## I. Batch
24. A batch of three create steps (text note, level, grid): one Undo entry; if one step is invalid, nothing is created.
