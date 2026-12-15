# T11 checklist: Setup wizard, Claude connection, uninstall (issue #20)

CI already runs a silent smoke test of the wizard on a clean Windows runner. This list is for you on a real PC, to check the
wizard pages, greyed-out options and the finish page. Download the artifact **BIMRadar-MCP-Setup-<version>** from the PR run
(Actions > the PR run > Artifacts; unzip it; the exe inside is the wizard). A tagged release has the same exe under Releases.

Ideal: a PC (or a fresh Windows user / VM) without BIMRadar. If you test on your own PC, do step 0 first.

## 0. Prepare (your own PC)
1. Open `%APPDATA%\Claude\claude_desktop_config.json` and copy it to a safe place (the installer makes its own backup too).
2. Make sure it already holds at least one **other** server, e.g. `"filesystem"`, plus any other setting. This is the important case: they must all survive.
3. Note which Revit years and whether pyRevit are installed.

## 1. SmartScreen
Double-click the exe. Windows says "Windows protected your PC" (expected, not signed yet): **More info > Run anyway**. No admin prompt must appear.

## 2. Wizard pages
1. Welcome page says **BIMRadar MCP** and the version. There is no folder page.
2. *Select Additional Tasks*:
   - A "Revit add-in" group with one line per year 2022-2027. Years you have are ticked; years you do not have are **greyed out and unticked** with "(Revit 20xx not found)".
   - A "pyRevit" group with "pyRevit extension" **only if pyRevit is installed** (unticked by default). Not shown otherwise.
   - A "Claude" group with exactly **Connect BIMRadar to Claude (needs the Claude desktop app)**, ticked by default. If Claude Desktop is not installed it is greyed out with "- Claude Desktop not found".
3. Next, Install. No admin prompt.

## 3. After install: files
- `%LOCALAPPDATA%\BIMRadar\Mcp\server\BIMRadar.Mcp.Server.exe` exists.
- For each ticked year: `%APPDATA%\Autodesk\Revit\Addins\<year>\BIMRadar.Mcp.addin` and `...\<year>\BIMRadar.Mcp\BIMRadar.Mcp.Revit.dll`.
- If pyRevit ticked: `%APPDATA%\pyRevit\Extensions\BIMRadar-MCP.extension\` (with `bin\R22` ... `bin\R27`).
- "BIMRadar MCP" is listed in Windows Settings > Apps.

## 4. Claude config (the important part)
Open `claude_desktop_config.json` again (also the Store location `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\` if you have the Store app).
1. `mcpServers.bimradar.command` is the full path to the installed `BIMRadar.Mcp.Server.exe`.
2. **All your other servers and settings are still there, unchanged** (compare with the copy from step 0).
3. A backup `claude_desktop_config.json.bak-<date>-<time>` sits next to it and equals your original.
4. The file is valid JSON (Claude Desktop starts without a config error).
5. Run the wizard a second time with the same options: the config does not change, no second `bimradar` entry, no new backup.

## 5. Finish page
- It says to restart Claude Desktop (quit fully, also from the tray). If Claude Desktop was running there is an unticked option "Close and reopen Claude Desktop now"; ticking it restarts only the desktop app (not a Claude Code terminal).
- With Revit running the page also says "Revit is running: restart Revit to load the add-in".
- Start Claude Desktop: the tools list shows **bimradar**. Start Revit: BIMRadar tab with the MCP panel is there (add-in and/or pyRevit route).

## 6. Server exe in use (Claude Desktop running)
1. With Claude Desktop running and **bimradar** active (it keeps `BIMRadar.Mcp.Server.exe` open), run the wizard again.
2. It finishes without errors; the server is now in `...\Mcp\server\v<version>\` and `bimradar.command` points there.
3. Restart Claude Desktop; the tools still work. Run the wizard once more with Claude closed: the config points at `...\Mcp\server\BIMRadar.Mcp.Server.exe` again and the `v<version>` folder is gone.

## 7. Revit running during install
Start Revit, then run the wizard with an add-in task ticked where the add-in is already installed: Setup stops with "Revit is running ... Close Revit, then click Next again". After closing Revit it installs. (A first install while Revit runs is allowed; the finish page says to restart Revit.)

## 8. Uninstall
Settings > Apps > BIMRadar MCP > Uninstall.
1. It asks whether to also delete settings, routines and logs. Test **No** first: after uninstall `%APPDATA%\BIMRadar\Mcp\settings.json` is still there.
2. Add-in manifests and DLLs, the pyRevit extension and the server folder are gone.
3. The Claude config has **no `bimradar`** and every other server/setting is unchanged; a new backup was made.
4. Install again, uninstall again and answer **Yes**: `%APPDATA%\BIMRadar\Mcp` and `%LOCALAPPDATA%\BIMRadar\Mcp` are gone.

## 9. Config edge cases (optional, in a copy)
Close Claude Desktop, then run from PowerShell with the installed exe:
- Break the JSON (delete a brace) and run `BIMRadar.Mcp.Server.exe --register-claude`: it says the file is not valid JSON, exit code 2, the file is untouched.
- Delete the config file: `--register-claude` creates it with only `bimradar`.
- `--unregister-claude` on a file without `bimradar`: "no bimradar entry", nothing changes.

## 10. Silent route
Unzip `BIMRadar-MCP-<version>.zip`; `.\install.ps1 -Silent` and `.\install.ps1 -Uninstall -Silent` do the same as the wizard (no questions).

## 11. Report back
Which steps passed, anything greyed out wrongly (a Revit year or pyRevit not detected correctly), Windows version, Claude Desktop flavour (installer or Store).
