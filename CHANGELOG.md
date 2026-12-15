# Changelog

All notable changes to BIMRadar MCP. Only tagged releases are installed.
Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [SemVer](https://semver.org/).

## [Unreleased]

### Added
- **Routines ribbon** (T10): one "Routines" dropdown on the BIMRadar tab (MCP panel) lists personal and team routines (sorted, group headings when there are two or more groups, a store label when an id exists in both, up to 50 rows then "More...", last row "Manage..."). Clicking runs the routine with **no AI**: Claude Desktop and the listener are not needed. A parameter dialog (typed inputs, "Use selection" for element ids, last values remembered in `routine-defaults.json`, never element ids) appears only when the routine has parameters; a confirm box appears when the routine changes the model; the result box shows counts, output (copyable) or the error with line numbers. Each run is one Ctrl+Z "BIMRadar: <routine name>".
  A ribbon run needs neither `allowRunCode` nor `allowWrites` (a person is clicking); the danger-scan warning stays and the audit log records source=ribbon. MCP `run_routine` keeps its gates (`RoutineRunOptions.Source`).
  **Manage** window: search, edit name/description/group/parameters/code, save (compiles first, errors with line numbers), delete to `.trash`, duplicate team to personal, refresh, set the team folder (safe write of `teamRoutinesFolder`), Run. Read-only for team folders that cannot be written.
  pyRevit route gets the same dropdown from the same DLL (called from `startup.py`); only one Routines button shows when both routes are installed.
- **Routines** (T9): `save_routine`, `list_routines`, `get_routine`, `run_routine` and `delete_routine`. A routine is a folder with `routine.json` (name, group, description, author, modifies_model, parameter definitions: string, number, integer, bool, length_mm, element_id, element_ids, choice) and `code.cs` (the same script body as run_code). Personal store `%APPDATA%\BIMRadar\Mcp\routines`, optional team store from the new `teamRoutinesFolder` setting (read-only teams are detected; the same id in both stores is listed twice, labelled; nothing overrides anything).
  `save_routine` compiles first and refuses to save on errors (with line numbers); needs `allowRunCode`. `run_routine` runs the saved code with validated parameters through the same engine and rules as run_code, with no AI, as one undo step "BIMRadar: <routine name>". `delete_routine` needs `allowDelete` and moves the folder to `.trash`. A public `RoutineService` (List, Get, Run) lets the ribbon of the next ticket run routines with Claude closed.
- **run_code** tool and the shared **code engine** (T8): compiles C# with Roslyn against the running Revit's API and runs it inside Revit (`doc`, `uidoc`, `uiapp`, `app`, `parameters`, `Output`), cached by the SHA-256 of the source plus Revit year (memory and `%LOCALAPPDATA%\BIMRadar\Mcp\cache\code`).
  Needs `allowRunCode` for every call (a preview executes the code too) and `allowWrites` to apply. Scripts declared read-only (`modifies_model=false`) and previews run inside a transaction group that is always rolled back; applying is one undo step "BIMRadar: Run code".
  Compile errors and run-time errors carry the line (and column) of the script text. A best-effort scan refuses obvious dangerous calls (Process.Start, network, File.Delete outside temp ...); it is not a sandbox, the code runs with the user's full rights.
  Roslyn (about 9 MB per Revit year, 14 MB on 2022-2024) ships beside the add-in DLL in its own assembly, loaded in isolation; the Revit 2027 manifest enables add-in dependency isolation. The same engine will run saved routines with no AI (T9/T10).
- **Setup wizard** `BIMRadar-MCP-Setup-<version>.exe` (Inno Setup): per user, no admin, installs under
  `%LOCALAPPDATA%\BIMRadar\Mcp\`. Tasks page with a Revit add-in option for each Revit year found (2022-2027),
  a pyRevit extension option (only when pyRevit is found) and "Connect BIMRadar to Claude (needs the Claude desktop app)".
  Finish page asks to restart Claude Desktop and warns when Revit is running. Uninstall (Apps & features) removes the
  add-in, the pyRevit extension and only the `bimradar` entry of the Claude config; settings and routines are kept unless you choose to delete them.
- `BIMRadar.Mcp.Server.exe --register-claude` / `--unregister-claude`: merges only `mcpServers.bimradar` into Claude
  Desktop's `claude_desktop_config.json` (classic and Microsoft Store locations), creates the file when missing,
  keeps every other server and setting, makes a timestamped backup, re-checks the JSON before an atomic replace,
  and is safe to run again. When the server exe is in use (Claude Desktop running) the wizard installs it to a versioned folder and points the config there.
- Release zip `BIMRadar-MCP-<version>.zip` and `install.ps1` (`-Silent`, `-Uninstall`) for IT and scripted installs.
- GitHub Actions: builds Revit 2022-2027 and the server, compiles the Setup wizard, smoke-tests it silently on a clean
  Windows runner and attaches the wizard and the zip to the GitHub Release of every `v*` tag. Pull requests build the wizard as an artifact for testing.

### Notes
- The wizard is not code-signed yet, so Windows SmartScreen shows a warning: click **More info**, then **Run anyway**.
