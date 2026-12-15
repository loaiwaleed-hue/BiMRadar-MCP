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
