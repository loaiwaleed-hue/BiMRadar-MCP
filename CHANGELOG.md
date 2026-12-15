# Changelog

All notable changes to BIMRadar MCP. Only tagged releases are installed.
Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [SemVer](https://semver.org/).

## [Unreleased]

### Added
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
