# T11b decisions: reliable one-click Claude connection (#39)

Found on 2026-12-16: after Setup dev.65 a colleague's Claude Desktop listed his other local servers but not `bimradar`.

## Most likely causes and how each is handled

| Cause | Handling |
|---|---|
| Claude Desktop was running and rewrote its config from memory after Setup (or a later update/reset dropped the entry) | Setup refuses to install while Claude Desktop or Revit runs (owner's decision, below), so the file cannot be overwritten during the write. After writing, the file is read back. If the entry is lost later, the add-in self-heals at the next Revit start. |
| The config was written to a location that this Claude does not read (classic `%APPDATA%\Claude` versus the Store package `Packages\Claude_*\LocalCache\Roaming\Claude`) | The classic path and every `Packages\Claude_*` path found are always written. |
| Claude was "not detected", so Connect was greyed out/skipped | Connect is never greyed out or skipped and does not depend on detection; the classic path is always written. Setup also starts every run with default tasks (`UsePreviousTasks=no`), so an earlier unticked/greyed state is not remembered. |
| Silent failure (invalid config, locked file, wrong path) | `--register-claude` reads each file back and checks that `bimradar.command` points to an existing exe; Setup then runs `--verify-claude` again at the very end. Failure: an error page with the reason and the log path (interactive); a `RESULT: ... FAILED` line in `install.log` (silent). `install.ps1` exits 2. |

## Owner's decision: Setup never closes apps

This replaces the first idea of #39 (close and reopen Claude automatically). Setup, the uninstaller and `install.ps1` **do not install or uninstall while Revit or Claude Desktop is running**, and do not force-close anything.
- Checked in `InitializeSetup` and again before copying. The message names what runs; for Revit: "Save your work and close Revit, then click Retry."; for Claude Desktop it explains that closing the window only sends it to the tray (tray icon > Quit / Exit, or Ctrl+Shift+Esc > End task). Buttons: Retry, Cancel.
- Claude Desktop runs as several `claude.exe` processes, so it is matched by install folder (`AnthropicClaude`, `WindowsApps\Claude_*`, `Programs\Claude`) or by the Electron `--type=` switch of its child processes; a Claude Code `claude.exe` elsewhere is not matched.
- Silent: no waiting. Log line "Revit/Claude running"; exit code 1 (wizard, `InitializeSetup` returned False) / 3 (`install.ps1`).
- After installing, the finish page offers a ticked "Open Claude Desktop now" (`claude-desktop.ps1 -Action Open`).
- The versioned server folder fallback stays as a safety net for a locked exe.

## Self-heal at Revit start-up: shared code, not a process call

`ClaudeConfig`, `PrettyJson` and the new `ClaudeSelfHeal` live in `src/Shared`, which both the server and the add-in compile. The add-in therefore runs the **same tested merge** (other servers kept, backup, JSON re-check, atomic replace) in-process, on a background thread 5 s after start-up, and logs the result. Chosen over spawning `BIMRadar.Mcp.Server.exe --register-claude --quiet` because it needs no child process, no exe path assumptions beyond the registry value Setup records (`HKCU\Software\BIMRadar\Mcp\ServerExe`, with a scan of the server folder as fallback) and is covered by the same unit tests. It only touches a config where Claude is present (its file or data folder exists), never one it cannot parse, and never writes when nothing is wrong.

## Other points
- `--ensure-settings` (server exe): creates `settings.json` with every switch on when missing; keeps a usable file; copies an unusable one to `settings.json.invalid-<time>` and recreates it. See `T4-safety.md` for the default-on decision.
- Re-running Setup is a repair: files are copied again, the Claude entry and settings file are re-ensured, tasks start from their defaults.
- The Revit "unsigned add-in" prompt cannot be avoided without code signing (later item); the finish page says to choose **Always Load**.
- Not verifiable here: the wizard pages (Retry dialog, error page, finish page) and a real Claude Desktop; see `docs/testing/T11-checklist.md` "colleague PC".
