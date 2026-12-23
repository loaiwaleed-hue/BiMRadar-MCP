# T57 decisions: export_nwc, run_code without a transaction, Navisworks open and append (#57)

## The finding
In Revit 2022, `run_code` with `modifies_model=false` runs the script inside an open transaction. `Document.Export(folder, name, NavisworksExportOptions)` then returned in 3 ms and wrote nothing. A returned anonymous object also came back as its `ToString()` text.

## export_nwc (Revit, read level)
- One file per call, through the export tool base: same folder default, `dry_run` true, overwrite only with `overwrite=true` and `allowExportOverwrite`.
- Nothing opens a transaction or group around it (the dispatcher and `ExportTool` never did). It also refuses if the document is modifiable.
- Availability is checked first, also for a preview.
- After the export the expected `<name>.nwc` must be new or changed and larger than 0 bytes. The result has `path`, `bytes`, `seconds`. All export tools now report `seconds`.
- `scope=selection` uses the elements selected in Revit now. `scope=view` needs a 3D view.
- Defaults are ours, set explicitly: links off, element ids on, properties on, shared coordinates, rooms off, divide by level on.

## Long exports
- The dispatcher's 30 s limit still applies to **starting** a request. A request that has not started is abandoned and reported busy; it never runs later.
- A tool may declare a run limit (`export_nwc`, `open_file`, `append_files`: 600 s, counted from the request). The add-in or plugin waits that long, reports it as `timeoutSeconds` in its tool list, and the server waits `timeoutSeconds + 15` s for the answer (other tools: 45 s as before).
- Beyond the limit: a timeout error saying the tool may still be running. The export is not cancelled and finishes on its own. **Nothing retries**: the server only re-sends a request that provably never left it.
- An older server with a newer add-in waits 45 s, then reports the connection lost and "whether the tool ran is unknown". Update both together.
- The AI client has its own tool timeout, which we do not control. If it gives up first, the export still completes; check the folder.
- While an export runs, Revit is blocked and the server handles one request at a time, so other calls wait.

## run_code `transaction`
- `auto` (default): unchanged. `none`: no transaction and no group, only with `modifies_model=false`. Model changes throw in this mode.
- There is nothing to roll back, so `dry_run=true` given explicitly is refused and an omitted `dry_run` runs for real. Files the script writes stay.
- A script could start its own transaction here and change the model without the write switch or a single undo step, so any mention of `Transaction` or `TransactionGroup` is refused (`SubTransaction` is not matched; it cannot start without a transaction).
- Save, sync, reload, unload, close and posted commands start to work outside a transaction. They need `acknowledge_risks=true`. Both checks are best-effort text scans, not a sandbox. `DocumentChanged` is watched and any change that gets through is reported.
- `value` (and `Output.Json`) now writes anonymous objects as JSON objects. Only compiler-generated anonymous types are reflected over, never Revit or other objects, whose getters can throw or do work. Limits: depth 8, 500 entries per object or list, 50000 values in total, 100000 characters. The serializer stays in `CodeEngine/Pure/ResultShaper.cs` (already Revit-free and unit-tested); `src/Shared/Json.cs` is unchanged.

## open_file and append_files (Navisworks main plugin, write level)
- Not run through `WriteRunner`: loading a file has no transaction and no undo, so its undo-step wording would be false. `dry_run` (default true), the write switch and the audit log still apply.
- Full paths of existing `.nwc .nwd .nwf .rvt .dwg` files; at most 50 for append. The preview lists sizes and what is loaded now.
- `open_file` takes one `path` (opening several would keep only the last) and `append_files` takes `paths`.
- Confirmation: the API gives no unsaved-changes flag we can rely on, so `open_file` always warns and asks whenever anything is loaded (an empty document has nothing to lose). `append_files` always asks, as CONTEXT.md requires for anything that cannot be undone.
- Files are loaded one at a time; a refused one is listed in `failed` with `ok: false` and the others stay.

## Recipe example (not stored in the repo)

```json
{
  "name": "Export NWC and append",
  "parameters": [ { "name": "file_name", "type": "string", "required": true } ],
  "steps": [
    { "tool": "export_nwc", "app": "revit", "arguments": { "file_name": "{{file_name}}" } },
    { "tool": "append_files", "app": "navisworks", "arguments": { "paths": [ "{{steps.1.result.path}}" ] } }
  ]
}
```

A preview (`run_recipe` default) previews step 1 and skips step 2, because a preview produces no path. With `dry_run=false` it exports, asks in Navisworks, then appends.
