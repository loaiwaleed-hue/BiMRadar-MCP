# T1 spike - real-Revit test checklist (issue #10)

Goal: prove the D4 design in a real Revit before anything is built on it.
This spike only starts a guard (named mutex), creates one `ExternalEvent`, adds a **Status** button and writes a log.
It does not read or change the model, so it is safe to try in any project (or with no project open).

Order: **Revit 2022 first**, then **Revit 2025**. Revit 2027 is optional.

## Results so far

| Revit | Case | Result |
|---|---|---|
| 2022 | A - only add-in | PASS |
| 2022 | C - both installed | PASS: one BIMRadar tab, one MCP panel holding two Status buttons; the pyRevit loader logged "Already running ... Not starting a second listener" |
| 2022 | B - only pyRevit | pending |
| 2025 | A, B, C | pending |
| 2027 | A, B (optional) | pending |

## 0. Get the files (once per Revit year)

1. Open the repo's **Actions** tab, open the latest green run of the branch `t1-spike` (or the PR), and download the artifact for the year:
   `BIMRadar.Mcp-R22` (Revit 2022), `BIMRadar.Mcp-R25` (Revit 2025), `BIMRadar.Mcp-R27` (Revit 2027).
2. Unzip. Right-click the unzipped `BIMRadar.Mcp.Revit.dll` > Properties > tick **Unblock** if shown (downloaded files can be blocked by Windows).
3. From the repo, you also need `deploy/addin/BIMRadar.Mcp.addin` and the folder `deploy/pyrevit/BIMRadar-MCP.extension/`.

Replace `<yy>` below with `22`, `25` or `27`, and `<year>` with `2022`, `2025` or `2027`.

## 1. Where each route's files go

**Add-in route (route name in logs: `addin`)**

| File | Copy to |
|---|---|
| `BIMRadar.Mcp.Revit.dll` (from artifact `R<yy>`) | `%APPDATA%\Autodesk\Revit\Addins\<year>\BIMRadar.Mcp\BIMRadar.Mcp.Revit.dll` |
| `BIMRadar.Mcp.addin` | `%APPDATA%\Autodesk\Revit\Addins\<year>\BIMRadar.Mcp.addin` |

The manifest points at `BIMRadar.Mcp\BIMRadar.Mcp.Revit.dll` relative to itself. If Revit says it cannot find the assembly, edit the `<Assembly>` line to the full path.

**pyRevit route (route name in logs: `pyRevit`)**

Copy the whole `BIMRadar-MCP.extension` folder **directly inside** `%APPDATA%\pyRevit\Extensions\` (or directly inside a folder registered in pyRevit > Settings > Custom Extension Directories). pyRevit only discovers `*.extension` folders at that level, **not** inside an extra subfolder (e.g. `Extensions\BIMRadar\BIMRadar-MCP.extension` will not be found). So the result must be `%APPDATA%\pyRevit\Extensions\BIMRadar-MCP.extension\startup.py`. Then create the folder `BIMRadar-MCP.extension\bin\R<yy>\` and put the DLL there:

| File | Copy to |
|---|---|
| `BIMRadar.Mcp.Revit.dll` (from artifact `R<yy>`) | `...\BIMRadar-MCP.extension\bin\R<yy>\BIMRadar.Mcp.Revit.dll` |

Then in Revit: pyRevit tab > **Reload**. Always use the per-year folder `bin\R<yy>` (never put a DLL directly in `bin\`): `startup.py` and the Status button both pick the folder from the running Revit's year, so one extension folder works for machines with several Revit versions. The Status button is a pyRevit script button that uses the same already-loaded DLL that `startup.py` started.

**Important for case C (both installed):** the add-in copy and the pyRevit copy must be in *different folders* (as above). That is the whole point of the test.

**Clean up between cases:** delete the `.addin` file (and `BIMRadar.Mcp` folder) or the `BIMRadar-MCP.extension` folder, close Revit completely, then reopen.

## 2. What to look at (every case)

- **Status button:** BIMRadar tab > MCP panel > **Status**. Write down the dialog lines:
  `Loaded by route`, `Revit year`, `Runtime`, `DLL`, `Mutex ...`, `This loader is the active instance`, `ExternalEvent`, `ExternalEvent handler runs so far`.
- **Log file:** `%LOCALAPPDATA%\BIMRadar\Mcp\logs\mcp-<yyyymmdd>.log`. Interesting lines:
  - `Start requested. Revit <year>, dll=...`
  - `Mutex Local\BIMRadarMcp-<pid> acquired; this loader is the active instance.` (first loader)
  - `Already running: mutex ... is owned by another loader` (second loader)
  - `ExternalEvent.Create succeeded.` or `ExternalEvent.Create FAILED: ...` (the key thing to prove)
  - `ExternalEvent.Raise (startup) returned ...` and, shortly after, `ExternalEvent handler executed (#1) on managed thread N`
- **Ribbon:** how many `BIMRadar` tabs, how many `MCP` panels, how many `Status` buttons.
- Extra pyRevit log if the DLL could not load: `%LOCALAPPDATA%\BIMRadar\Mcp\logs\startup-py-<date>.log`.
- After clicking Status, a new `ExternalEvent handler executed (#n+1)` line should appear in the log within a second.

## 3. Cases (do each in Revit 2022, then Revit 2025)

### Case A - only the add-in
1. Install add-in files only (section 1). Start Revit (a project is not needed).
2. Expect: one `BIMRadar` tab > `MCP` panel > `Status`. Dialog: route `addin`, active instance `yes`, ExternalEvent `created OK`, handler runs >= 1.
3. Log: `Mutex ... acquired`, `ExternalEvent.Create succeeded`, `handler executed`.
4. Revit 2025 only: Autodesk may move 2025/2026 onto a newer .NET runtime; note the `Runtime:` value shown in the dialog.

### Case B - only pyRevit
1. Remove the add-in files. Install the pyRevit extension + DLL (section 1). Start Revit, wait for pyRevit to finish loading (or Reload).
2. Expect: a `BIMRadar` tab with `MCP` panel and `Status` (script button). Dialog: route `pyRevit`, active instance `yes`, ExternalEvent `created OK`.
3. Log: `route=pyRevit` lines with `ExternalEvent.Create succeeded` and `handler executed`. If instead `Create FAILED`, copy the full exception text from the log - this is the main risk for this route.
4. Click pyRevit **Reload** once. Expect log `Already running in this assembly instance` (or `...owned by another loader`) and no second `acquired` line.
5. The pyRevit Status button must show `Loaded by route: pyRevit` and `active instance: yes`. If it shows `(not started)`, startup.py did not run or failed: check `startup-py-<date>.log` in the log folder and the pyRevit output window.

### Case C - both installed
1. Install both routes (different folders). Start Revit and let pyRevit finish loading.
2. Expect:
   - Log shows `acquired` for exactly **one** route (the add-in normally starts first) and `Already running` for the other.
   - Exactly **one** `ExternalEvent.Create succeeded` line, and handler lines only from that route's instance. No duplicate listener.
   - Ribbon: ideally a single `BIMRadar` tab. **Note down** whether there is one or two `MCP` panels and one or two `Status` buttons (pyRevit builds its buttons separately and may not know about the add-in's panel; this spike records the behaviour, it is not a failure by itself).
   - **Exactly ONE Status button** in the MCP panel: the add-in's. pyRevit's own Status button is hidden when the add-in owns the instance (it can take a few seconds after pyRevit loads). Log lines: `Another loader owns the instance: will hide ...` then `Hid duplicate Status button (id=...)`. If you still see two, note it and send the log.
   - In Case B (only pyRevit) its Status button must stay visible; in Case A nothing is hidden.
3. Click the Status button. Each dialog should say which loader owns the mutex and show the owner's DLL path.
4. Note which route got `acquired` (the first loader) in the log; that tells us the load order on your machine.

## 4. Revit 2027 (optional)
Repeat case A and case B with artifact `R27`. Expect the same results; also note the `Runtime:` value (.NET 10).

## 5. Report back
Paste for each Revit year and case: the Status dialog text, the relevant log lines, and the tab/panel/button counts. Mark each as PASS or FAIL against:
- [ ] `ExternalEvent.Create` succeeded from add-in `OnStartup` (A)
- [ ] `ExternalEvent.Create` succeeded from pyRevit `startup.py` (B)
- [ ] handler executed on Revit's thread (log line) in A and B
- [ ] net8 DLL loaded in pyRevit's engine (2025)
- [ ] only one listener when both are installed (C)
- [ ] a single BIMRadar tab in C (and what happened to MCP panel/Status)
