# T57 live checklist (Revit 2022 and newest year + Navisworks, on copies)

Update the server, the Revit add-in and the Navisworks plugin from the same build.

## export_nwc
- [ ] Without the NWC exporter installed: the message names the utility and the Revit year.
- [ ] Preview: folder and file name; nothing written.
- [ ] `dry_run=false`, scope model: file exists, `path`, `bytes`, `seconds` returned; no new Undo entry.
- [ ] scope view (3D view): only that view; a plan view is refused. Also try whether Revit accepts a plan view.
- [ ] scope selection: only the selected elements; empty selection refused.
- [ ] `export_links`, `element_ids`, `coordinates`, `room_geometry`, `divide_by_level`: check each in Navisworks.
- [ ] A title containing dots or ending in .rvt gives a sensible file name.
- [ ] Existing file: refused without overwrite and the switch; replaced with both.
- [ ] A model that takes over 45 s: the call waits and succeeds. Note whether the AI client itself times out.

## run_code
- [ ] `transaction="none"` with `Document.Export(..., NavisworksExportOptions)` writes the file.
- [ ] Same mode, `doc.Delete(...)`: throws; model unchanged.
- [ ] With `modifies_model=true`, with `dry_run=true`, or with `new Transaction` in the script: refused.
- [ ] `doc.Save()` refused until `acknowledge_risks=true`.
- [ ] `return new { a = 1, b = new[] { new { c = "x" } } };` comes back as JSON.

## Navisworks
- [ ] `append_files` preview lists sizes; missing file and `.txt` refused.
- [ ] Apply: Yes/No dialog; No loads nothing; Yes appends and returns the models.
- [ ] `open_file` on an empty window: no dialog. With a loaded (and a changed, unsaved) document: warning dialog; note whether Navisworks shows its own save prompt.
- [ ] A corrupt file next to a good one: `ok:false`, good one loaded.
- [ ] NWD, NWF, RVT and DWG each open or append.

## Recipe
- [ ] Save the example in `docs/decisions/T57-export-nwc.md`; preview skips step 2; `dry_run=false` exports and appends.
