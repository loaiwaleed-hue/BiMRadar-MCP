# Review 1: reading for defects that could damage a model or files

## Fixed
| Bug | Effect | Fix |
| --- | --- | --- |
| `rename_element` took a room's current name from `Room.Name`, which reads back as "name number" (`get_rooms` already reads `ROOM_NAME` for this). | The preview showed a wrong current name; renaming a room to exactly "name number" was reported unchanged and skipped. | Read `ROOM_NAME`. Compiles only in CI; not run in Revit. |
| `run_code` with `transaction='none'`: the risk scan missed `UIDocument.SaveAndClose`. | The file was saved and closed without `acknowledge_risks`. | Added to the scan, with a test. |

## Not changed: needs a decision or a live check
- `run_code` preview and discard roll back the active document only. A script that opens its own transaction on another open document keeps that change while the reply says the model is as before. Options: refuse own transactions in every mode, or say so in the tool text.
- `run_code` with `transaction='none'` and `allowWrites` off: `doc.EditFamily(f)` then `LoadFamily(doc)` names no `Transaction`, so it can change the model; the change tracker only reports it afterwards. Options: add `LoadFamily` to the no-transaction scan, or refuse it.
- `delete_elements` in a workshared model previews with `GetDependentElements`, which is incomplete. Apply still goes ahead when more is deleted than previewed, and reports it. Decide whether it should roll back instead.

## Read and found no defect
Write runner and undo groups; routine, workflow and recipe runs and their permission switches; move, copy, rotate, mirror and delete plans; export overwrite; settings, Claude config, rules, disciplines, pins, routine and recipe stores; Navisworks save/open/append, sets, clash writes, viewpoints and temporary colours; pipe server and client retry; `clash_to_revit`; installer and uninstall.

"No defect" means by reading only. Nothing here was run in Revit or Navisworks.

## Not covered or only skimmed
Revit create tools and read tools, ribbon and pin surfaces, the routine and workflow windows beyond their save and delete paths, pyRevit extension, CI workflow, `NavisworksRetarget`.
