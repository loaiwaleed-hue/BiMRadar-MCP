# N4 decisions: viewpoint tools, clash viewpoints, save_file, refresh_files (#69)

## Tools
| Tool | Level | Notes |
|---|---|---|
| `list_viewpoints` | read | viewpoints, folders and other entries (animations), paged |
| `go_to_viewpoint` | read | changes only the view; anything stored with the viewpoint is applied, as a click does |
| `save_viewpoint` | write | current view, optional folder path (created), `overwrite` replaces one of the same name |
| `create_clash_viewpoints` | write, Manage only | `result_ids` or `pairs`, at most 50 |
| `save_file` | write, irreversible | NWD or NWF |
| `refresh_files` | write, irreversible | reloads changed source files |

## Ids
The id of a saved viewpoint is its GUID. Without a GUID, or when two entries share one, it is `path:0/2` (positions), which changes when viewpoints are added or removed. A viewpoint can also be named by `Folder/Name` or by a unique name; several matches are refused.

## Writing
- `save_viewpoint` and `create_clash_viewpoints` go through the shared `WriteRunner` in one Navisworks transaction. That Undo reverts saved viewpoints is **not verified**: previews and the applied note say so (the runner's "one Ctrl+Z" note is replaced).
- A replace keeps the name and drops the old entry's comments and stored settings (warned).
- Folders and animations are never replaced.

## Clash viewpoints
- Each entry: the Clashes panel's focus code (`NavisFocus`: zoom, item 1 red, item 2 green, rest grey at 85 % transparency), then save the current view.
- Folder: the clash test's name; for `pairs`, the `folder`, else the name of the given `test`, else "BIMRadar pairs". Names: the clash name, or "item1 - item2"; "/" becomes "-"; repeats within a call get " (2)".
- **The colours are temporary and are not expected to be stored in the viewpoint** (camera only). Permanent overrides would be stored, but removing them afterwards would also remove the user's own, so we do not use them. The preview, the description and the result (`coloursStored: "not verified"`) say this.
- Afterwards, whatever happened: all temporary colours are removed (also the panel's or the user's own; warned), the camera and the selection are restored. A failure to restore is reported.
- One failed entry does not stop the others (`ok: false`, `failed`). If all fail the call is an error.
- A missing item, an existing name without `overwrite`, or an ambiguous folder blocks the whole call before anything changes.
- Lives in the clash assembly (needs the Clash API). Run limit 600 s.

## save_file and refresh_files
- Like `open_file`, not through `WriteRunner`: there is no undo. `dry_run` default true, write switch, confirmation in Navisworks (always), audit line. Run limit 600 s.
- Default target: `Documents\BIMRadar\Exports\<timestamp>\<document>.nwd` (`format: "nwf"` for NWF). The timestamp is new for every call, so the preview's default path differs from the applied one; the result has the real path.
- A given `path` must be full, end in `.nwd` / `.nwf`, have no `..`, and its folder must exist.
- Overwriting needs `overwrite: true` and `allowExportOverwrite` (and `allowWrites`).
- After saving, the file must exist, not be empty, and (when replaced) have changed.

## Not included: export_viewpoint_image
The ticket allows leaving it out when no .NET image export is known to be reliable for 2022 to 2027. No Autodesk assembly or documentation was available to check, so it is left out. Options to check on a machine with Navisworks, all **unverified recollection**:
1. A `View` method that returns a bitmap (`GenerateImage` / `GenerateThumbnail` with a size). Simplest if present in every year; check the object browser for 2022 and 2027.
2. The COM bridge: the image export plugin (`lcodpimage`) driven with `DriveIOPlugin`. Needs the ComApi interop assemblies (more references and stubs); long used, but not part of the .NET API.
3. The Automation API: starts another Navisworks process; not suitable.
A temporary-colour image would be the way to hand over coloured clash pictures, since the saved viewpoint likely holds only the camera.
