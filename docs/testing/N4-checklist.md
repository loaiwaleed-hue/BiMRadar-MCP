# N4 checklist: viewpoints, save and refresh (Navisworks Manage 2024 first)

Use a **copy** of a model (and of its source files) with a clash test.

## Viewpoints
- [ ] The plugin still loads; the other tools work.
- [ ] `list_viewpoints`: folders and viewpoints match the Saved Viewpoints window; ids are GUIDs.
- [ ] `go_to_viewpoint` by id and by `Folder/Name`: the view changes.
- [ ] `save_viewpoint` preview changes nothing. Apply into a new folder; the viewpoint appears and shows the current view.
- [ ] Same name: refused without `overwrite`; replaced with it.
- [ ] Press Ctrl+Z after each: **is the viewpoint (and folder) removed / restored?** Note the result.

## Clash viewpoints
- [ ] `create_clash_viewpoints` for 3 results: folder named after the test, one viewpoint each.
- [ ] Open each: **is it zoomed on the two items? Are red / green / faded kept?** (Expected: zoom yes, colours no.)
- [ ] Afterwards your camera and selection are as before and no temporary colours remain.
- [ ] With `pairs` (two item ids): saved under "BIMRadar pairs".
- [ ] 50 results: note the time.
- [ ] Simulate: the tool is absent; calling it says Manage is needed.

## Save and refresh
- [ ] `save_file` without path: NWD in Documents\BIMRadar\Exports; `format: "nwf"` gives NWF. Both open again.
- [ ] Note whether the window title changes to the saved file.
- [ ] Existing path: refused; with `overwrite: true` and the switch on: replaced. Also the open file's own path.
- [ ] "No" in the confirmation saves nothing.
- [ ] Change and re-export a source NWC, then `refresh_files`: the change is visible and the models are listed.
- [ ] With `allowWrites` off both are refused; previews still work.
