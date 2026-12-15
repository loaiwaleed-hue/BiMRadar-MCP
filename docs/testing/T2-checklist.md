# T2 test checklist - pipe, dispatcher, get_project_info (issue #11)

Test in **Revit 2022 first, then Revit 2025** (2027 optional). Cases: add-in only, pyRevit only, both. This ticket
only **reads**: nothing in the model is changed, so any project (or none) is safe.

Files are installed exactly as in `docs/testing/T1-spike-checklist.md` section 1 (add-in: DLL + `.addin`; pyRevit:
the `BIMRadar-MCP.extension` folder directly inside `%APPDATA%\pyRevit\Extensions\` with the DLL in `bin\R<yy>\`).
Download the new build artifacts (`BIMRadar.Mcp-R22`, `-R25`) from the PR #22 run. Replace the old DLL, restart Revit.

## 1. Buttons
In the **BIMRadar > MCP** panel expect **Start, Stop, Status** (one of each - with both routes installed, pyRevit's
duplicates must be hidden; give it ~10 s after pyRevit finished loading).
- **Status**: shows route, Revit year, mutex owner, `ExternalEvent: created OK`, `Pipe: \\.\pipe\BIMRadarMcp-<pid>`,
  `Clients connected: N (max 8)`, counters, and the discovery file path.
- **Stop**: dialog afterwards shows `Pipe: not running`; the discovery file disappears; the pipe is gone.
- **Start**: dialog shows the pipe again; a new discovery file appears.

## 2. Discovery file
`%LOCALAPPDATA%\BIMRadar\Mcp\sessions\<pid>.json` exists while started. Check:
- It contains pid, revitYear, activeDocTitle, pipeName, token, startedUtc, route.
- Open a project / switch to another project window: `activeDocTitle` follows (within a second).
- Properties > Security: only your user has access (also on the `sessions` folder itself).
- Kill Revit from Task Manager, start Revit again: the old file is removed on the next start (stale cleanup).

## 3. Talk to it
Open a project in Revit, then in PowerShell (no install):

    .\tools\pipe-test\pipe-test.ps1

Expect: `hello OK`, a tools list containing `get_project_info`, and a JSON result with title, path, revitVersion,
lengthUnit, levelCount, activeView and projectInformation. Compare the values with the Revit UI.
Check also (copy the answers back to me):
- **No document open** (close all projects): the tool call returns error `-32003` "No document is open in Revit".
- **Busy**: open a modal dialog in Revit (e.g. File > Open dialog, or Manage > Project Units dialog), run the script
  again; after ~30 s you must get error `-32002` "Revit is busy (a modal dialog is open or a command is running)",
  not a hang. Close the dialog and run again: it works.
- **Wrong token**: edit the token in a copy of the script or send a bad one: the answer is an Unauthorized error and
  the connection closes.
- **Several clients**: while one `pipe-test.ps1` is paused (e.g. `Read-Host` inside it) a second run connects and works too;
  Status then shows `Clients connected: 2`. Run `get_project_info` from both at the same time: both answer (one after the other on Revit's side).
- **Stop with clients connected**: all clients get disconnected; Status afterwards shows `Pipe: not running`.
- **Stop** then run the script: "No live session" / cannot connect. **Start** again: works.

## 4. Cases
- **A - add-in only**: all of the above.
- **B - pyRevit only**: all of the above; `Pipe:` line and discovery file must show route `pyRevit`.
- **C - both**: only ONE pipe and ONE discovery file (route `addin`); Status of either button shows the same owner;
  log has `Already running ... owned by another loader` for pyRevit; no duplicate Start/Stop/Status buttons.
  Pressing Stop on the (visible) add-in buttons stops the listener.

## 5. Log lines to look for
`%LOCALAPPDATA%\BIMRadar\Mcp\logs\mcp-<date>.log`: `ExternalEvent.Create succeeded (dispatcher)`,
`Pipe listener started`, `Pipe client connected`, `Pipe client disconnected`, `Hid duplicate Start/Stop/Status button`.

## 6. Report back
For each Revit year and case: PASS/FAIL, the `get_project_info` JSON from the script, the busy/no-document error
text, and anything odd in the log.
