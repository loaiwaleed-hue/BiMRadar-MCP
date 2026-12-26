# Review 1: reading for defects that could damage a model or files

## Fixed
| Bug | Effect | Fix |
| --- | --- | --- |
| `rename_element` took a room's current name from `Room.Name`, which reads back as "name number" (`get_rooms` already reads `ROOM_NAME` for this). | The preview showed a wrong current name; renaming a room to exactly "name number" was reported unchanged and skipped. | Read `ROOM_NAME`. Compiles only in CI; not run in Revit. |
| `run_code` with `transaction='none'`: the risk scan missed `UIDocument.SaveAndClose`. | The file was saved and closed without `acknowledge_risks`. | Added to the scan, with a test. |

## Closed after the review, with the safer option
| Gap | Now |
| --- | --- |
| A script could open its own transaction on another open document; a preview did not roll that back. | Opening a transaction needs `acknowledge_risks` in every mode. `transaction='none'` still refuses it. |
| `transaction='none'` could change the model through `LoadFamily`, even with `allowWrites` off. | `LoadFamily` is refused in that mode. |
| `delete_elements` in a workshared model could delete more than its preview listed. | It cancels, deletes nothing and returns the extra ids. `accept_extra=true` goes ahead after the user agrees. |

The scans are text checks, not a sandbox. The delete change compiles only in CI and has not run in Revit.

## Read and found no defect
Write runner and undo groups; routine, workflow and recipe runs and their permission switches; move, copy, rotate, mirror and delete plans; export overwrite; settings, Claude config, rules, disciplines, pins, routine and recipe stores; Navisworks save/open/append, sets, clash writes, viewpoints and temporary colours; pipe server and client retry; `clash_to_revit`; installer and uninstall.

"No defect" means by reading only. Nothing here was run in Revit or Navisworks.

## Not covered or only skimmed
Revit create tools and read tools, ribbon and pin surfaces, the routine and workflow windows beyond their save and delete paths, pyRevit extension, CI workflow, `NavisworksRetarget`.
