# T4 decisions: write safety (#13)

## Gates block applying, not previewing (Loay, 2026-12-15, PR #27)

- With a permission gate off (`allowWrites`, `allowDelete`, `allowRunCode`), `dry_run=true` is still **allowed**: a preview never changes the model.
  The result says `applyEnabled: false` and names the setting that enables applying.
- Only `dry_run=false` is refused, before planning or any model access, with the `Disabled` error that names the setting and the file.
- Applies to write, delete and run_code levels alike.
- tools/list text: "preview allowed; applying requires <setting>".
- Audit: previews are logged as `preview`, a refused apply as `denied`.
- Why: the AI can show the user exactly what it would do and tell them how to enable it, instead of stopping at an error.

## Other T4 choices (for the record)

- Delete and run_code need `allowWrites` plus their own flag; export needs only `allowExportOverwrite`.
- Revit warnings raised in our transactions are dismissed without a dialog and reported as `revitWarnings`; Revit errors roll the whole call back.
- Irreversible-action confirmation must be moved before queueing (or the timeout paused) before the first irreversible tool is added: see issue #16.

## Amendment: all permission switches ON by default (Loay, 2026-12-16, issue #38 / #39)

- **Replaces** the original default (all four switches off). A new install, a missing `settings.json` and a missing key all mean **on**. Only an explicit `false` turns a switch off.
- Why: on a colleague's PC the AI had to ask the user to edit `settings.json` by hand before it could do anything; the owner wants one install that just works. The safety nets are unchanged and still do the protecting: `dry_run` defaults to a preview, the delete preview, one Ctrl+Z per action, the danger scan for `run_code`, and the audit log.
- `McpSettings`/`SettingsStore`: missing file -> created with `allowWrites`, `allowDelete`, `allowRunCode`, `allowExportOverwrite` all `true`. A file that is not valid JSON, or a switch with a non-boolean value, still keeps the affected gates **closed** and reports why (never open by accident).
- Setup writes the file only when it does not exist; it never edits an existing one (people who already have `false` values keep them). If the file is unusable, Setup copies it to `settings.json.invalid-<time>` and recreates it.
- **Upgrade of the old default:** colleagues who ran Setup dev.65 have the file the earlier build generated (all four `false`, its generated `_note`, nothing else). That exact file is upgraded to all `true` by Setup (install, repair) and by the add-in at start-up (`SettingsStore.UpgradeOldDefault`, safe write, previous file kept as `settings.json.bak`, logged). Any other content - a changed switch, a different note, an extra key, a team folder, invalid JSON - is left alone, so a person who really wants everything off keeps it by editing the file (for example the note).
- Refusal text (when a user turned a switch off): "turn on <switch> in settings" with no JSON path. The Settings button that makes this a click is T14 (#38).
