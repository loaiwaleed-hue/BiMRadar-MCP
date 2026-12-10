# T3 test checklist - Claude Desktop talks to Revit through BIMRadar.Mcp.Server.exe (issue #12)

Needs the T2 build running in Revit (PR #22) and the server exe from this PR. Revit 2022 first, then 2025.
Everything here only **reads** from Revit.

## 1. Get the exe
From the PR #23 run download the artifact **BIMRadar.Mcp.Server-win-x64** (a zip with `BIMRadar.Mcp.Server.exe`).
Unzip, right-click the exe > Properties > tick **Unblock** if shown. Copy it to:

    %LOCALAPPDATA%\BIMRadar\Mcp\server\BIMRadar.Mcp.Server.exe

(Create the `server` folder. Any other folder works too; use that path in the config below.)

Quick self-check, in PowerShell (it should print one JSON line and nothing else):

    '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}' | & "$env:LOCALAPPDATA\BIMRadar\Mcp\server\BIMRadar.Mcp.Server.exe" 2>$null

## 2. Add it to Claude Desktop
1. Claude Desktop > Settings > Developer > Edit Config (opens `claude_desktop_config.json`).
2. Add the `bimradar` entry under `mcpServers` (see `docs/claude-desktop-config.example.json`; replace
   YOUR_USER_NAME with your Windows user name, JSON needs doubled backslashes). Keep any other servers you already have.
3. Save, then **quit Claude Desktop completely** (tray icon > Quit) and start it again.
4. In a new chat the tools icon should list **bimradar** with `list_sessions`, `attach_session`, `list_revit_tools` and `call_revit_tool` (and the Revit tools once Revit runs).
   If the Revit tools do not show up (client started before Revit), ask Claude to "list the Revit tools" then "call get_project_info through call_revit_tool".

## 3. Try it
Start Revit (2022), make sure BIMRadar > MCP shows the server is started (Status: `Pipe: ...`), open a project.
In Claude Desktop ask, one by one:
1. "List my Revit sessions." - expect your Revit (pid, year, document title).
2. "What project is open in Revit?" - expect it to call `get_project_info` and answer with title, path, levels count,
   active view, units. Compare with Revit.
3. Open a second project / switch windows, ask again: the document title should follow.
4. Press **Stop** in the BIMRadar > MCP panel, ask the question again: Claude should say Revit MCP is not reachable and
   how to fix it (press Start). Press **Start**, ask again: it works again **without restarting Claude Desktop**
   (automatic reconnect).
5. Close Revit completely, ask: "No Revit session found" style answer. Start Revit again, ask: works.
6. Revit busy: open a modal dialog in Revit (for example File > Open) and ask the question: after about 30 s Claude should
   report that Revit is busy. Close the dialog, ask again.
7. Several clients: run `tools\pipe-test\pipe-test.ps1` while Claude Desktop is attached: both work at the same time
   (Revit Status shows `Clients connected: 2` or more; Claude Desktop itself starts two server processes). If Revit is stuck
   in a modal dialog, Claude says Revit is not responding.
8. Two Revit sessions (2022 and 2025 at once, if you can): ask "list my Revit sessions", then "attach to the 2025 one" and
   ask about the project; the Revit tools should now come from that session.

## 4. Logs
- Server: `%LOCALAPPDATA%\BIMRadar\Mcp\logs\server-<date>.log` (attached/reconnect/auto-attach lines).
- Revit side: `...\logs\mcp-<date>.log`.
- Claude Desktop's own MCP log: `%APPDATA%\Claude\logs\mcp-server-bimradar.log` (stderr of the exe).

## 5. Report back
For each Revit year: PASS/FAIL per step 1-8, the Claude answer for step 2, and any error text you saw.
