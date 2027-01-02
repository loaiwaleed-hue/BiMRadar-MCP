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
   - A "Claude" group with exactly **Connect BIMRadar to Claude (also when Claude Desktop is not installed yet)**, ticked by default and **never greyed out**, even without Claude Desktop.
   - The *Ready to Install* page says Revit and Claude Desktop must be closed, that BIMRadar will be added to Claude and read back, and shows the log path.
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
- It says BIMRadar is connected to Claude (checked after writing), **Revit asks once about an unsigned add-in: choose Always Load**, and "If BIMRadar does not appear in Claude, run this Setup again".
- A ticked option **Open Claude Desktop now** starts Claude Desktop (it is not started when you untick it).
- Start Claude Desktop: the tools list shows **bimradar**. Start Revit: BIMRadar tab with the MCP panel is there (add-in and/or pyRevit route). Revit shows its one-time unsigned add-in question: **Always Load**.
- `%LOCALAPPDATA%\BIMRadar\Mcp\install.log` lists the Revit years found, the selected tasks, the Claude locations, files written, backups, "VERIFIED" lines and "RESULT: installed and connected to Claude (verified)".

## 6. Revit or Claude Desktop running: Setup must not install (owner's decision)
1. Start Revit (any year) and run the wizard. Before anything is installed you get one message: "Please close Revit before installing. Running now: Revit." and "Save your work and close Revit, then click Retry." with **Retry** and **Cancel**. Retry while Revit still runs shows it again; after closing Revit, Retry continues.
2. Start Claude Desktop, then close only its **window** (it keeps running in the tray) and run the wizard. The message must read: "Please close Claude Desktop before installing. Running now: Claude Desktop." followed by: "Claude Desktop is still running in the background. Closing its window is not enough. To close it fully:" 1. right-click the Claude icon next to the clock (taskbar, bottom right; click ^ if you don't see it) and choose Quit / Exit; - or - 2. Ctrl+Shift+Esc, select Claude, End task; "Then click Retry."
3. With both running, the message names both and shows both parts. With only one running, only that part is shown.
4. Nothing is closed by Setup. After you quit Claude from the tray and click Retry, the wizard continues.
5. The same Retry / Cancel message appears when you start the **uninstaller** while Revit or Claude Desktop runs.
6. Silent: `BIMRadar-MCP-Setup-<version>.exe /VERYSILENT` with Claude running exits at once (exit code 1) and `install.log` says "Revit/Navisworks/Claude running"; `install.ps1 -Silent` exits with code 3.
7. (Safety net) If the server exe is somehow in use, Setup still installs to `server\v<version>` and points the config there.

## 7. Colleague PC (the dev.65 case: BIMRadar missing in Claude)
Use a PC like the colleague's. Do each case, then restart Claude Desktop (quit from the tray) and check **bimradar** in the tools list:
1. **Claude Desktop running during install.** Run the wizard with Claude running: it must stop and explain how to quit it fully (step 6). After quitting Claude and clicking Retry, install, tick **Open Claude Desktop now**: bimradar is there.
2. **Claude with other local servers** (for example `another-server` as "Local dev"): after Setup all other servers are still listed and unchanged, plus bimradar; the backup `claude_desktop_config.json.bak-*` equals the original.
3. **Claude installed after BIMRadar.** Run the wizard on a PC without Claude Desktop (Connect stays enabled and ticked; `install.log` shows the classic path written). Then install Claude Desktop and start it: bimradar is listed. If it is not, start Revit once (the add-in repairs the entry within seconds; see `logs\mcp-<date>.log`: "Claude connection repaired"), restart Claude Desktop.
4. **Store (MSIX) Claude plus an old `%APPDATA%\Claude` folder:** `install.log` lists both locations and both files contain bimradar.
5. **Entry dropped later:** delete the `bimradar` entry from the config by hand (Claude closed), start Revit, wait about 10 s: the entry is back (BIMRadar log line); other servers untouched; a backup exists.
6. **Broken config:** put invalid JSON in the config and run the wizard: an error page "BIMRadar could not connect to Claude" with the reason and the log path appears; the file is untouched. Fix the file (or delete it), run the Setup again: connected.
7. **Repair:** delete the add-in DLL folder and the `bimradar` entry, run the same Setup again: both are back; your `settings.json` is unchanged (a missing one is recreated with all four switches `true`).
8. **Settings:** on a PC with no `%APPDATA%\BIMRadar\Mcp\settings.json`, after Setup the file has all four switches `true`; a PC with an older file with `false` values keeps them.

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

## 11. Navisworks (N1e; PC with Navisworks Manage or Simulate)
CI only uses a fake install, so this is the first real check. Note the Navisworks products and years on the PC.
1. Tasks page: group "Navisworks plugin" has 2022-2027; installed years are ticked and say (Manage), (Simulate) or (Manage and Simulate); the others are greyed out with "(Navisworks 20xx not found)". `install.log` line "Navisworks years found" shows the right folders (detection from the registry is **to verify**).
2. After install: `%APPDATA%\Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle` holds only `Contents\v<year-2003>` for the ticked years, and `PackageContents.xml` lists only those. `install.log` says "plugin bound to ..." and "--install-navisworks: exit code 0".
3. Start Navisworks: the BIMRadar MCP buttons are on the BIMRadar ribbon tab, and Claude can call `get_document_info`. Then follow N1a-N1c checklists.
4. With Navisworks open, run Setup and the uninstaller: "Please close Navisworks before ...", "Save your work and close Navisworks, then click Retry."; Navisworks is not closed. `install.ps1 -Silent` exits 3.
5. Run Setup again (repair): the bundle is rebuilt and bound again. Untick one of two years: only the ticked one stays. (Unticking every year leaves an existing bundle as it is.)
6. Install into a custom folder, if you have such a PC: the year is still found.
7. Uninstall: the bundle folder is gone.

## 12. Report back
Which steps passed, anything greyed out wrongly (a Revit year or pyRevit not detected correctly), Windows version, Claude Desktop flavour (installer or Store).
