# D5–D8 — decisions from Loay (Grill)

- **D5 (#6) v0.1 tool set:** all four groups — Read & navigate, Modify, Create & export, run_code.
- **D6 (#7) Routines:** personal folder `%APPDATA%\BIMRadar\Mcp\routines` + optional shared team
  folder (path in settings). Ribbon: one dropdown listing routines, last item opens a Manage window
  (search/edit/delete). Read-only routines run directly; model-changing routines confirm first;
  every run = one undoable transaction group.
- **D7 (#8) BIMRadar tools:** after v0.1, by calling the installed tool DLLs when present; private
  tools only appear for people who have them. No logic copied in.
- **D8 (#9) Build & release:** GitHub Actions (Windows runner) builds all Revit years on each tag;
  release zip holds both the .addin package and the pyRevit extension, plus an install script
  that registers the server in Claude Desktop.
