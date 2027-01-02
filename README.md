# BIMRadar-MCP

Local MCP server for Revit 2022–2027 and Navisworks Manage / Simulate 2022–2027, part of the BIMRadar toolset. Runs entirely on your machine — no external servers.

Status: **beta**. Try it on a copy or a detached model first.

## What it does

**With Claude (or another MCP client)**
- Read and change the open Revit model: query, view, modify, create, export. Changes preview first and undo with Ctrl+Z.
- Read the open Navisworks model, make search sets, selection sets, viewpoints and (Manage) clash tests.
- Save a script as a routine, chain routines into a workflow, pin either to the ribbon.

**Without AI, from the ribbon and panels**
- **Routines:** run saved routines and workflows.
- **Navisworks, Clashes:** overview and discipline matrix, cards with status, assign and comment, run all tests, search sets and tests made from your Excel clash matrix, HTML report with pictures, 3D view, heatmap, deleted elements and comparison with an older report.
- **Revit, Clashes:** the same cards with a clear 3D clash view, answers sent back to Navisworks, run clashes and NWC export settings.
- **Revit, Compare:** added, changed and deleted elements against an older RVT or a saved snapshot.
- **Settings:** switches for changes, delete, code and overwriting exports.

Clash tests, results and the Clash API need Navisworks Manage.

## Install

Windows, per user, no administrator rights needed. Revit 2022-2027, and Navisworks Manage / Simulate 2022-2027 (plugin).

**For the team: run the Setup. If BIMRadar doesn't appear in Claude, run the Setup again.** (Running it again repairs everything.)

1. Download **BIMRadar-MCP-Setup-<version>.exe** from the latest [Release](../../releases).
2. **Close Revit, Navisworks and Claude Desktop first.** Setup does not close them for you and will not install while they run; it tells you which one is
   still running and has **Retry** and **Cancel** buttons. Claude Desktop keeps running in the tray when you close its window: right-click its icon next to the clock and choose Quit / Exit
   (or Ctrl+Shift+Esc, select Claude, End task).
3. Run it. **SmartScreen note:** the installer is not code-signed yet, so Windows may say "Windows protected your PC".
   Click **More info**, then **Run anyway**. (Code signing is a later step.)
4. On the *Select Additional Tasks* page leave these ticked as needed:
   - **Revit add-in** for each Revit year the wizard found (years that are not installed are greyed out).
   - **Navisworks plugin** for each Navisworks year the wizard found (Manage, Simulate or both; other years are greyed out).
   - **pyRevit extension** (offered only when pyRevit is found).
   - **Connect BIMRadar to Claude**: ticked by default and never greyed out; it also works when Claude Desktop is not installed yet.
5. On the last page leave **Open Claude Desktop now** ticked. The first time Revit starts, it asks once about an unsigned add-in: choose **Always Load**.

Everything is installed under `%LOCALAPPDATA%\BIMRadar\Mcp\` (the Revit add-in files go to `%APPDATA%\Autodesk\Revit\Addins\<year>\`,
the Navisworks plugin to `%APPDATA%\Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle`, the pyRevit extension to `%APPDATA%\pyRevit\Extensions\`). Setup writes a log to `%LOCALAPPDATA%\BIMRadar\Mcp\install.log`
(Revit years found, Claude locations, files written, backups, each step's result). If the Claude connection cannot be made, the wizard shows an error page with the reason and this log path; it never finishes silently.

After a Navisworks update, run Setup again (Navisworks closed): the plugin is bound to the exact Navisworks API version on the PC.

### What "Connect BIMRadar to Claude" changes
It adds one entry, `mcpServers.bimradar`, to Claude Desktop's `claude_desktop_config.json`: always `%APPDATA%\Claude\`, and also every Microsoft Store location
`%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\` found (files are created if missing).
Every other server and setting is kept, a backup named `claude_desktop_config.json.bak-<date>-<time>` is made first, the file is read back to check that `bimradar` points to an existing exe, and running the installer again only updates the path.
You can do the same yourself: `BIMRadar.Mcp.Server.exe --register-claude` (and `--unregister-claude`, `--verify-claude`).
Setup is the main route; as a safety net the Revit add-in checks the connection a few seconds after Revit starts (on a background thread, never blocking Revit) and puts the entry back if a Claude update or reset dropped it or its exe is gone. It writes a line to the BIMRadar log.
Claude Desktop only reads its config when it starts, so restart it after a repair.
If the server exe is somehow still in use, the installer puts the new version in `server\v<version>` and points the config there.

### Permissions
The switches are in **BIMRadar → MCP Settings** on the Revit ribbon (with the team routines folder). All four switches in `%APPDATA%\BIMRadar\Mcp\settings.json` are **on** by default (a missing file or a missing key means on); `dry_run` previews, the delete preview and one Ctrl+Z per action still protect you.
Setup creates the file with every switch on only when it does not exist yet and never changes an existing one, with one exception: the all-off file that earlier builds generated automatically (untouched by you) is upgraded to all on, by Setup and by the add-in at Revit start-up. A switch is turned off by setting it to `false`.

Other MCP clients, for example Claude Code: `claude mcp add bimradar -- "%LOCALAPPDATA%\BIMRadar\Mcp\server\BIMRadar.Mcp.Server.exe"`.

### Uninstall
Windows *Settings > Apps > Installed apps > BIMRadar MCP > Uninstall*. It removes the add-in, the Navisworks bundle, the pyRevit extension and only the `bimradar`
entry of the Claude config. It asks whether to delete your settings, routines and logs as well (default: keep).

### Silent / scripted install (IT)
Download `BIMRadar-MCP-<version>.zip`, unzip, then in PowerShell:

    .\install.ps1 -Silent                       # every detected Revit and Navisworks year, pyRevit if found, connect Claude (exit 3 when Revit/Navisworks/Claude run)
    .\install.ps1 -Silent -Years 2024,2025 -NoPyRevit -NoClaude
    .\install.ps1 -Silent -Navisworks 2025       # only these Navisworks years (-Navisworks @() for none)
    .\install.ps1 -Uninstall -Silent [-RemoveData]

Silent installs (`/VERYSILENT` or `-Silent`) never wait for you: when Revit, Navisworks or Claude Desktop is running they stop at once, write "Revit/Navisworks/Claude running" to the log and exit with a non-zero code (1 for the wizard, 3 for `install.ps1`).
The wizard also takes the usual Inno switches, e.g. `BIMRadar-MCP-Setup-<version>.exe /VERYSILENT /TASKS="addin2025,claude"`
(task names: `addin2022` ... `addin2027`, `nw2022` ... `nw2027`, `pyrevit`, `claude`).

