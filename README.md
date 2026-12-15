# BIMRadar-MCP

Local MCP server for Revit 2022–2027, part of the BIMRadar toolset. Runs entirely on your machine — no external servers.

Status: early development.

## Install

Windows, per user, no administrator rights needed. Revit 2022-2027.

1. Download **BIMRadar-MCP-Setup-<version>.exe** from the latest [Release](../../releases).
2. Run it. **SmartScreen note:** the installer is not code-signed yet, so Windows may say "Windows protected your PC".
   Click **More info**, then **Run anyway**. (Code signing is a later step.)
3. On the *Select Additional Tasks* page leave these ticked as needed:
   - **Revit add-in** for each Revit year the wizard found (years that are not installed are greyed out).
   - **pyRevit extension** (offered only when pyRevit is found).
   - **Connect BIMRadar to Claude (needs the Claude desktop app)**: ticked by default, greyed out when Claude Desktop is not found.
4. On the last page, **restart Claude Desktop** (quit it fully, also from the tray icon, then start it). If Revit is running, restart Revit too.

Everything is installed under `%LOCALAPPDATA%\BIMRadar\Mcp\` (the Revit add-in files go to `%APPDATA%\Autodesk\Revit\Addins\<year>\`,
the pyRevit extension to `%APPDATA%\pyRevit\Extensions\`).

### What "Connect BIMRadar to Claude" changes
It adds one entry, `mcpServers.bimradar`, to Claude Desktop's `claude_desktop_config.json`
(`%APPDATA%\Claude\` or, for the Microsoft Store version, `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\`; the file is created if missing).
Every other server and setting is kept, a backup named `claude_desktop_config.json.bak-<date>-<time>` is made first, and running the installer again only updates the path.
You can do the same yourself: `BIMRadar.Mcp.Server.exe --register-claude` (and `--unregister-claude`).
If Claude Desktop is running and uses the server, the installer puts the new version in `server\v<version>` and points the config there.

Other MCP clients, for example Claude Code: `claude mcp add bimradar -- "%LOCALAPPDATA%\BIMRadar\Mcp\server\BIMRadar.Mcp.Server.exe"`.

### Uninstall
Windows *Settings > Apps > Installed apps > BIMRadar MCP > Uninstall*. It removes the add-in, the pyRevit extension and only the `bimradar`
entry of the Claude config. It asks whether to delete your settings, routines and logs as well (default: keep).

### Silent / scripted install (IT)
Download `BIMRadar-MCP-<version>.zip`, unzip, then in PowerShell:

    .\install.ps1 -Silent                       # every detected Revit year, pyRevit if found, connect Claude if found
    .\install.ps1 -Silent -Years 2024,2025 -NoPyRevit -NoClaude
    .\install.ps1 -Uninstall -Silent [-RemoveData]

The wizard also takes the usual Inno switches, e.g. `BIMRadar-MCP-Setup-<version>.exe /VERYSILENT /TASKS="addin2025,claude"`
(task names: `addin2022` ... `addin2027`, `pyrevit`, `claude`).

