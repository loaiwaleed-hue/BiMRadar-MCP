# N1a checklist: Navisworks plugin (owner, real Navisworks)

Use a copy of a small coordination model. Unzip the release, close Navisworks, run the Setup wizard with the Navisworks task ticked (or `install.ps1`; `navisworks\install-navisworks.ps1` installs only the plugin). Do the steps on the oldest and newest Navisworks you have, and on Simulate if possible.
Logs: `%LOCALAPPDATA%\BIMRadar\Mcp\logs\mcp-nw-<date>.log`.

## A. Loading
1. The script says which install each year was bound to.
2. Start Navisworks. No error dialog; the log has "Started"; `%LOCALAPPDATA%\BIMRadar\Mcp\sessions\<pid>.json` has `"app":"navisworks"` and the right `appYear`.
3. Ribbon: a **BIMRadar** tab with panel **MCP** and large Start (blue plug), Stop (orange) and Status (slate) buttons with their icons and tooltips. No BIMRadar entries remain on "Tool add-ins". Each button shows its message.
   - No tab: note any XAML or plugin error at start-up and send the log. No icons or texts: note which.
   - Check the oldest and newest year (2027 especially), and once with a non-English UI language if available.
4. Status shows running and Manage / no Clash API correctly. Stop removes the session file; Start creates it again.
5. If nothing loads: note whether the log file exists at all, and send any Navisworks error text (`TypeLoadException`, `MissingMethodException`, `FileNotFoundException` name the wrong stub or version).

## B. get_document_info
6. With nothing open: "No model is open in Navisworks".
7. Open an NWF with two or more appended models: file name, path, model count, model file names, units and year match the UI.
8. Open an NWD: same.
9. `list_sessions` shows the document title within a few seconds of opening.

## C. Threading and both applications
10. Open a modal dialog (e.g. Options) and ask for document info: "Navisworks is busy", and nothing runs after closing the dialog.
11. Ask during a long load or refresh: either busy, a timeout, or a correct answer; no crash.
12. With Revit also running: `attach_session` attaches both; `get_project_info` and `call_navisworks_tool get_document_info` both work.
13. Close Navisworks: the session disappears from `list_sessions`; the next Navisworks call says it was closed.

## D. Undo helper
No write tool exists yet, so nothing to test. The first write ticket must test: one Undo entry per call, and rollback after a forced failure.
