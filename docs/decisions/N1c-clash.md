# N1c decisions: Navisworks clash tools (#44)

## A second assembly for the Clash API
`Autodesk.Navisworks.Clash.dll` exists only in Manage. The clash tools are in `BIMRadar.Mcp.Navisworks.Clash.dll`, compiled against a second stub assembly (`src/Navisworks.Api.Clash.Stubs`, public-signed and re-targeted like the first). The plugin loads it (`ClashLoader`) only when the Clash API itself loads; no Clash type appears in the main plugin, so Simulate can load and scan it. The clash DLL is in the bundle but not in `PackageContents.xml`.

In Simulate the tools are absent and `list_navisworks_tools` returns a `note` saying why (`IToolListNote` in the plugin's `tools/list` reply, passed on by the server, so the server must be updated with the plugin). `scripts/build-navisworks.ps1`, `install-navisworks.ps1` and `package.ps1` handle both DLLs.

## Logic and adapter
Everything testable is in `Pure/Clash*.cs` (unit-tested on a fake store). `NavisClashStore` is the only code that touches the Clash API.

## Writes
- All writes use the shared `WriteRunner`: `dry_run` true by default, one Navisworks transaction per call, audit log.
- **Undo of Clash Detective edits is not verified.** Every preview carries a warning saying so. Remove it once the checklist passes.
- `run_clash_test` replaces results and we do not know that a transaction can restore them. It is treated as irreversible: warning in the preview, a Yes/No confirmation in Navisworks, and the applied result does not promise Ctrl+Z. If the live check shows Undo restores the results, drop the confirmation.
- "All" runs the tests one by one (`TestsRunTest`), so each is listed in the preview and result.
- A run or a large grouping may take longer than the request: these two wait 40 s (the server gives up at 45 s). The work then still finishes in Navisworks; the confirmation click counts against the same time.

## Grouping
- `by=list`: the given results (at most 500) into `group_name`, also out of other groups.
- `by=level|grid|item1_property`: only results not in a group, so hand-made groups are left alone. At most 500 results and 100 groups per call. A group with the same name (ignoring case) is reused. Results without a value stay ungrouped. Emptied groups are not deleted.
- level: the first of Level/Name, Element/Level, Element/Reference Level, Element/Base Constraint, Item/Layer on item 1 or its nearest ancestor. grid: `Document.Grids.ActiveSystem.ClosestIntersection(center)`, named "intersection (level)".

## Ids, units, bounds
- Test and result ids are their GUIDs; without one, a position id (`test:0`, `result:0/3`). Running a test can change result ids.
- Items are described as in N1b (`id`, `pathId`, `name`, `class`, `revit`).
- Lengths are converted from the document unit to mm by the unit's name; an unknown name is an error.
- `get_clash_results`: 50 per page, at most 500, latest 20 comments, cut short (with `nextOffset`) after 20 s.

## Report
We know of no report export in the Clash .NET API, so we write our own HTML or XML (not Autodesk's report schema), at most 5000 clashes or 20 s of item reading, into `Documents\BIMRadar\Exports` (no other folder can be chosen). Read-level like the Revit exports: `dry_run` true by default; an existing file is replaced only with `overwrite=true` and `allowExportOverwrite`; written via a temporary file.

## Later
Navisworks 2027 redesigns Clash Detective. Check the 2027 API notes for renamed or changed Clash members before relying on these tools there.
