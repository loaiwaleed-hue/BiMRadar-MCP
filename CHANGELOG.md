# Changelog

All notable changes to BIMRadar MCP. Only tagged releases are installed.
Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [SemVer](https://semver.org/).

## [Unreleased]

## [0.1.0-beta]

First public beta. Revit 2022–2027, Navisworks Manage / Simulate 2022–2027, per-user Setup.

- Claude tools for Revit (read, view, modify, create, export, run code) and Navisworks (read, search sets, viewpoints; clash tools on Manage).
- Routines, workflows and pinned ribbon buttons that run without AI.
- Clashes in Navisworks: overview, cards, clash matrix from Excel, HTML report with pictures, 3D, heatmap, deleted elements and comparison with an older report.
- Clashes in Revit: cards, 3D clash view, answers back to Navisworks, run clashes, NWC settings.
- Revit Compare: added, changed and deleted elements.
- Setup connects Claude Desktop by itself; it is not code-signed yet, so Windows shows a warning.

## [Development history before 0.1.0-beta]

Notes as written while each part was built; "not yet run" refers to that time.

### Added (Revit)
- Compare button: against an older RVT or a saved snapshot. A 3D view shows added blue, changed orange and deleted as red see-through copies, with a list to step through and save.

### Added (report)
- 'Compare with\u2026' in the report window: pick an older report to see what is new, solved, reopened and deleted since it. Reports now carry what is needed for this; renaming a file does not matter.

### Fixed (Run clashes, report section)
- A dialog open in Navisworks is named as the reason, and an unsaved (Untitled) file is found.
- 3D section: X and Y run along the walls of the model.

### Fixed
- HTML report: the heading row of 'Deleted elements to check' and 'Solved clashes' no longer floats over the rows.

### Changed (Overview)
- The discipline matrix shows each pair once, as a clash matrix does: the upper half is empty.
- 'Deleted elements' button: name, element id, file, date and solved clashes of each, from the report history.

### Fixed (report photos)
- A report held at most 300 different photos, so larger reports had rows without one. Now up to 2,000: the first 300 full size, the rest smaller.

### Added (deleted elements, 3D layers)
- Report: clashes that ended count as solved; those ended by a deleted element are marked, and the elements are listed apart with a tick to check them off. A clash whose file is not loaded is counted neither way.
- Report 3D view: show and hide by linked file, level and category, and section sliders.

### Added (NWC settings)
- **NWC settings** (was 'NWC file'): one window for the file, the 3D view and the export settings (coordinates, properties, levels, rooms, parts, URLs, materials, lights, CAD links, parameters, faceting factor). Saved per model and used by every 'Update Navisworks'.
- Revit clash card: the file that holds the other element stands out in a box with a warning sign.

### Added (3D model in the clash report)
- Report window: **3D model of the clashes** (off by default). In the page, **Show in 3D** zooms to a clash: item 1 red, item 2 green, what is around it see-through. The model is inside the HTML file and needs no internet.
- **Heatmap** in the dashboard: where in plan the clashes are, and the ten worst zones; a click lists them. With the 3D model, **Heatmap in 3D** colours the building from yellow to red and shows the counts of the worst zones; opening a clash turns it off.
- With the 3D model, a click on a **card** (Active, Reviewed, open and so on) lights up all its clashes in 3D; charts and filters do the same while the 3D view is open. **Show all** goes back from one clash to all of the list, **Hide clashes** shows the model alone, and the heatmap can be turned off where it is turned on.

### Fixed (clashes, live use)
- Report: the pictures are larger, close to the clash point, and a large element that would hide the other is a little see-through.
- Report: the 3D model reads the shapes in Navisworks 2024 (a type was looked for under a wrong name).
- Show in Revit finds curtain wall mullions, which carry the id of a hidden type in the NWC, by their place and name.
- Clicking into Clash Detective on the clash that is already selected brings the BIMRadar view back too.
- Revit, Report: when the file of the test is not open in Navisworks, the window says which one is and offers its report.
- The conditions of search sets can be read in Navisworks 2024, so unchanged sets are seen as unchanged.

### Fixed (clash matrix)
- The parameter that holds the matrix codes is found by its values, whatever its name, in Navisworks and in Revit.
- A new parameter is called `Clash_Code`; models filled under the old name still work.
- Names written together, such as MechanicalEquipment, get their category suggested.
- **Not found**: a category can be picked from a list for each element, with the number it finds.

### Added (Clash Detective follows; not yet run live)
- A click on a card in the Navisworks panel also selects its test and its first clash in Clash Detective, when that window is open and has no filter.

### Fixed after the first live use (3D view)
- Navisworks: a clicked card is zoomed to by its box; before, the camera could stay far away and the view was empty. Hidden elements are said.
- Navisworks: **Show all** shows all clashes of the test in red and green; **Reset view** takes the colours off and shows the whole model.
- Revit: **View settings** (closed until opened) with two sliders: the red and green elements from see-through to really solid, and everything else from hidden to solid. Also there: the size of the section box, and colours by priority. All are remembered.
- Report: the picture call now fits Navisworks 2024 (it needs one more argument), and when there are none the window says why.
- Revit: when a report cannot be made, a window says why. A test saved from several Navisworks files is listed once, from the newest.
- Navisworks: a clash clicked in Clash Detective opens its card with the BIMRadar view; the camera is always upright.

### Changed (report dashboard, second round, #130; not yet run live)
- Clash report: a tile per status; new and open per week with a week filter; clash type (clearance with its distance) by priority; rings for status and discipline pair; a sortable table of all tests with totals, also those without clashes.
- The report opens in dark mode whatever the system setting; **Light** switches and is remembered in the browser. Printing stays light.

### Changed (clash report, #127; not yet run live)
- The HTML report follows the Navisworks report in a modern form: a heading per test with tolerance, type, counts and status (collapsible, or one list), a picture per clash (item 1 red, item 2 green) that opens large, grid location, date found, latest comment, element ids, **Element deleted** where a side is gone, filters, light and dark, and a clean print.
- A dashboard on top: totals, charts that filter the table, and what is new, solved and reopened since the last report of all tests, with a trend. The history stays on this PC (`%LOCALAPPDATA%\BIMRadar\Mcp\clash-history`).
- Pictures are taken in Navisworks (tick box **Pictures**, at most 300; the view is put back). `export_clash_report` takes `pictures` (at most 60); **Report** in Revit asks for them.
### Changed after the first live use (#126)
- Revit Clashes pane: an **Overview** page (status, priority, assigned, tests to open); **Open / Closed** cards, so a clash resolved by mistake can be opened again; **Undo** for the last status or assignee; a click on item 1 or 2 selects it in the model.
- **Element deleted**: a clash solved by deleting an element says so in Revit; the Navisworks overview calls such an item Missing instead of Unknown.
- Revit clash view: the clashing elements stand out more, lines and drawings are hidden; a baluster is shown as its railing. The Show rebar box is gone.
- **Include linked models** when the NWC is exported (off by default).
- Priorities: only those the current matrix, a rule or a test uses. Creating tests from a matrix removes those of an earlier project from the rules file.
- The Navisworks panel warns when the tests are in a file that is not an NWF.

### Fixed (run clashes from Revit)
- With an empty Navisworks open, **Run clashes** exports the NWC and opens it there instead of stopping. The first time, a 3D view with "navis" in its name is offered.

### Added (run clashes from Revit, #122; not yet run live)
- **Run clashes** in the Revit Clashes pane: exports the NWC over the same file, refreshes the Navisworks that has the file open and runs the chosen test, the new and changed tests, or all; with progress and Stop. The new clashes show in Revit, also when the Clashes panel in Navisworks is closed.

### Added (answer clashes from Revit, #116; not yet run live)
- On the open card of the Revit Clashes pane: **Status**, **Assign** and **Comment** for all clashes of the card. With the same file open in Navisworks they are written there at once; else they wait, and the Navisworks Clashes panel shows **N answers from Revit** with **Apply** and **Look**. A clash changed or deleted in Navisworks meanwhile is never overwritten without your choice.
- **Report** in the Revit pane makes the HTML report of the test in the open Navisworks and opens it.
- The Navisworks panel follows changes made by the clash tools.

### Added (show all and search in Revit, #115; not yet run live)
- **Show all** (and **Show all tests** under the arrow): the clashes of the test in one view, item 1 red and item 2 green, up to 2,000 elements; one Ctrl+Z.
- A search box: test, clash or element name, category, or a Revit element id.
- `show_clash_view` takes up to 2,000 elements per side (was 200) and has `whole_box`.

### Added (clash report to sort and filter, #117; not yet run live)
- **Report** button in the Clashes panel in Navisworks: this test or all, open clashes or all, written as one HTML file that works offline, with Open and Show in folder.
- The HTML format of `export_clash_report` is now that page: sorting, filters, search, summary by status and person, the latest comment as **Action**, priority, disciplines, level, Revit ids and printing. XML gained priority, disciplines and level.

### Added (assign list, #119; not yet run live)
- **Assign** offers a list: the project's disciplines, then names used before. A new name is remembered for the project and can be removed from the list; an empty box clears.

### Fixed (clash view in Revit)
- Reinforcement is hidden in the clash view unless one of the clashing elements is reinforcement. "Show rebar" in the Clashes pane brings it back.

### Added (run all tests, search, shorter test list; #114; not yet run live)
- **Run all** in the Clashes panel in Navisworks: all tests or only new and changed ones, one after another, with progress and Stop; failed tests are named at the end.
- The test list shows tests with open clashes first; tests without clashes can be hidden. A search box finds tests by name or clash name, the cards of the selected test by element name, and a Revit element id in all tests.

### Changed (tolerances set by hand are kept, #114; not yet run live)
- Where the matrix gives no distance, an existing test keeps its tolerance. A change between hard and clearance takes the normal value of the window.

### Changed (clash matrix without a parameter, #112; not yet run live)
- Double-click or **Edit** on a line of the Matrix window opens **Choose category**: a tick list of the categories in the loaded models, a filter box and the model files; several lines can be set at once. The tab and property window is behind **Other rule**. A line without a category says "choose a category", and the parameter is only named when a model has it or you chose one.

### Added (Update Navisworks from Revit, #100; not yet run live)
- **Update Navisworks** in the Clash matrix window and the Clashes pane in Revit: exports the NWC again over the same file and has the open Navisworks load it. No matrix, parameter or AI client needed. The old file stays when the export fails; you are asked once per model before a file is replaced.

### Added (tests no longer in the matrix, #97; not yet run live)
- **Tests not in the matrix** in the Matrix window in Navisworks lists the tests BIMRadar made that the matrix no longer has, with their clashes and review work, and deletes the ticked ones after one question. It needs "Allow delete". Search sets stay; tests made by hand are never listed.

### Changed (fewer questions in Navisworks, #108; not yet run live)
- BIMRadar asks in Navisworks only when something can be lost: replacing a file, deleting a set (new), opening over what is loaded, and refresh. Saving a new file, running a clash test and appending no longer ask.

### Fixed (NWC export over a loaded file, #108; not yet run live)
- `export_nwc` no longer starts when the file to replace is held open (usually by Navisworks); it says what to do, instead of Revit's exporter showing its own error window.

### Fixed (Navisworks confirmation reported as "busy")
- While BIMRadar's own Yes/No question is open in Navisworks, the caller is told that it waits for that click.

### Added (bring an NWC up to date, #99; not yet run live)
- New Navisworks tool `update_nwc`: refreshes the NWC when it is loaded, else appends it (opens it when nothing is open), never twice. Refused while an NWD is open.

### Changed (clash matrix, #96; not yet run live)
- A new revision of the matrix updates the tests BIMRadar made: the window counts new, changed, renamed, unchanged and removed tests first, writes only what differs, never changes other tests, and says in its confirmation how many of the changed tests have review work, which is kept.

### Changed (clash matrix, #95; not yet run live)
- All tests of the matrix are created by default; an element that cannot be found yet gets a set that waits for its code. **Not found** lists what finds nothing, why, and which tests it affects, and saves it to Excel.

### Changed (clash matrix, #94; not yet run live)
- One element can be found differently per model: by the code where a model has the parameter, by category in the others. The window says in how many models each was used.

### Added (check the model before the export, #98; not yet run live)
- **Check model** in the Clash matrix window in Revit: lists what has no code, codes the matrix does not have, several codes in one row, unused matrix elements and parameter problems. A click selects the elements. Nothing is changed.

### Added (clash matrix, #81; not yet run live)
- **Matrix** in the Clashes panel in Navisworks: choose the project's clash matrix (Excel) and create its search sets and clash tests, with the names, types, tolerances and priorities of the matrix. Grids and lists are read without a template.
- **Clash matrix** in the Clashes panel in Revit, optional: adds a shared parameter (on types or instances) and fills the matrix codes by category and type. One Ctrl+Z.

### Added (Clashes panel in Revit, #79; not yet run live)
- **BIMRadar > Clashes** in Revit: the clash cards of the open model, saved by the Clashes panel in Navisworks. No export or import, and Navisworks can be closed.
- A click on a card opens one reused 3D view, `BIMRadar Clash`: dark background, item 1 red, item 2 green, everything else faded, cut around the clash. One Ctrl+Z per click.
- **Show in Revit** in Navisworks opens the same view. New tool `show_clash_view`.
- New Clashes icon: two boxes running into each other.

### Fixed (Setup: Navisworks plugin missing after an update)
- When Windows refuses to move the new plugin folder (seen on a real PC with dev.108), Setup now waits and retries, then copies the files. If that fails too, the previous plugin is put back instead of being lost.

### Fixed (review 1; see docs/reviews/review-1.md)
- `rename_element` on a room compares and previews the room name without its number (not yet run in Revit).
- `run_code` with `transaction='none'` asks for `acknowledge_risks` before `SaveAndClose`, and refuses `LoadFamily`.
- A script that opens its own transaction needs `acknowledge_risks` in every mode.
- `delete_elements` cancels when Revit would delete more than the preview listed, also in workshared models; `accept_extra` continues after the user agrees.

### Added (N3d: Overview in the Clashes panel, #71; not yet run in Navisworks)
- An **Overview** page next to the test cards: total, open and closed clashes of all tests (by priority when the project has priorities), a discipline matrix, and a test list with filters. Clicking a cell or a test narrows the cards.
- A **Disciplines** window: give each loaded model a short discipline name. Kept in `bimradar-disciplines.json` in the same places as the clash rules.
- Open means New, Active or Reviewed, the same as on the cards; Approved and Resolved are closed.

### Added (N4: Navisworks viewpoints, save and refresh, #69; not yet run in Navisworks)
- `list_viewpoints`, `go_to_viewpoint` and `save_viewpoint`.
- `create_clash_viewpoints` (Manage): up to 50 zoomed viewpoints from clash results or element pairs. The red and green are temporary and are probably not stored in the viewpoint.
- `save_file` (NWD or NWF) and `refresh_files`; both confirm in Navisworks and cannot be undone.
- That Undo reverts saved viewpoints is not verified. Image export of a viewpoint is not included.
### Changed (T12b: one undo step through Claude, #70; not yet run in Revit)
- `run_recipe` on a workflow (routine steps only) now runs inside Revit as **one undo step**; a failing step rolls every step back and is named with its line, and a preview runs every step and rolls back. New Revit tool `run_workflow`; the permission switches, preview default and risk acknowledgement apply as before.
- A run with no final answer from Revit is reported as unknown, not failed, and is never repeated.
- With an older add-in, and for mixed recipes, steps run one by one as before and the result says each is its own undo step.

### Added (N3c: Show in Revit; not yet run in Navisworks or Revit)
- **Show in Revit** on the open card of the Navisworks Clashes panel: selects and zooms to the card's elements in the running Revit. No AI and no server needed.
- `select_elements` has an optional `zoom`.

### Added (T13: pin to ribbon, #36; not yet run in Revit)
- **Pin to ribbon** in Manage turns a routine or workflow into its own button on the BIMRadar tab: name, icon (12 built-in, or your own PNG) and panel ("My Tools" by default). The same place offers Edit pin and Unpin. A pinned button runs like the dropdown item (questions, confirm, one Ctrl+Z, no AI). Up to 30 pins, per user.
- A **Reset settings** button in the Settings window: all switches on, team folder kept. It also repairs a damaged `settings.json`.

### Added (T12: workflows, #35; not yet run in Revit)
- **Workflows**: several saved routines in one click, without AI, as one undo step; a failing step rolls every step back. They are recipes made of routine steps, listed in the Routines dropdown under "Workflows".
- A workflow builder in Manage ("Routines | Workflows") with Test run, on/off per step and values that are fixed, asked once, or taken from an earlier step.
- Recipes can have a `group` and switched-off steps (`enabled: false`).

### Changed (T12)
- Routine parameters are edited in a table, not as JSON text.
- The Manage column "Changes model" is now "Edits"; the window fits smaller screens.
- `run_recipe`: an applied routine step's `value` and `output` can be referenced the same way as in a preview.

### Changed (N3b: clash priorities come from the project, not from BIMRadar; not yet run in Navisworks)
- The built-in priority thresholds and structural category list are removed. Without rules the Clashes panel shows no priorities and lists the biggest groups first. Titles now say "through" only for walls, floors, roofs and ceilings.

### Added (N3b)
- Project clash rules in `bimradar-clash-rules.json` (clash matrix, priorities in the BEP's own words, tolerance, responsible party, source), next to the model or in the team / personal folder, written atomically with a backup.
- A **Rules** window in the panel, and the tools `get_clash_rules` and `save_clash_rules` (preview first).
- `create_clash_test`, `update_clash_test`, `run_clash_test` and `clash_between` take optional `priority` and `responsible`; an omitted tolerance is taken from a matching rule and said in the preview.

### Added (N3: Clashes panel in Navisworks; not yet run in Navisworks)
- A dockable **Clashes** panel with its own ribbon button: pick a test and see the open clashes as a few cards ("Supply Air 6 through structural framing", level, count). A card zooms to the items, shows item 1 red and item 2 green with the rest see-through (temporary colours only), and offers status, assign and comment as one undo step. No AI or server needed. Simulate shows that clash results need Manage.

### Fixed (after the first live run in Navisworks Manage 2024)
- Clash comments could not be read (`Comment.CreationDate`). They are now read whatever the date type is; if they cannot be read, the result says `commentsError` instead of showing none, and a missing member is logged once.
- Navisworks tools refuse unknown arguments and name the expected ones.
- The Revit UniqueId is read from `Element Properties`; a type's UniqueId is never used.
- `clash_to_revit` colours item 2 green (was yellow), matching Navisworks.

### Added
- `get_item_properties`: optional `categories` filter.
- `get_clash_results` and `clash_between`: `group_by_element` collapses results to unique element pairs.

### Added (T57: NWC export and Navisworks file loading, #57; not yet run in Revit or Navisworks)
- Revit: `export_nwc` (model, 3D view or selection) writes a Navisworks cache file outside any transaction. Needs Autodesk's NWC export utility.
- Revit: `run_code` takes `transaction: "auto" | "none"`; `none` is for calls Revit only allows with no transaction open, and never changes the model.
- Navisworks: `open_file` and `append_files` (preview by default, confirmation, no undo).
- Long tools are waited for up to 10 minutes instead of 45 s; nothing is retried.

### Fixed (T57)
- `run_code` and routines return anonymous objects as JSON instead of text.
- `run_code`: `Document.Export` to NWC silently wrote nothing inside the engine's transaction; use `export_nwc` or `transaction: "none"`.

### Changed (N1f: Navisworks ribbon tab, #55; not yet run in Navisworks)
- Navisworks: Start, Stop and Status are now large buttons with their own icons on a **BIMRadar** ribbon tab (panel MCP), no longer on "Tool add-ins".

### Fixed (N1f)
- `--install-navisworks` copies the subfolders of each year's plugin folder (ribbon layout and icons).

### Added (N2: sets, clash tests and recipes, #53; not yet run in Navisworks or Revit)
- Navisworks: `list_sets`, `create_search_set`, `create_selection_set`, `delete_set`. Writes preview by default.
- Navisworks Manage: `create_clash_test`, `update_clash_test` and `clash_between` (two searches, one test, one run in one call). Anything that runs a test asks for confirmation.
- Recipes: `save_recipe`, `list_recipes`, `get_recipe`, `run_recipe`, `delete_recipe` repeat a list of tool calls and routines without AI, with parameters and results passed between steps. Previews by default; each step is its own undo step. Stored beside the routines.

### Added (N1d: clash to Revit, #45; not yet run in Revit or Navisworks)
- `clash_to_revit`: takes up to 50 Navisworks clash results to the running Revit sessions. Reports each side as found, not found, document not open or linked model not open, and can select the elements, create section-boxed 3D views, or colour item 1 red and item 2 yellow. `show_3d` and `color` preview by default; each change is one undo step per Revit document.
- `get_clash_results` can be limited to `result_ids`.
### Added (N1e: installer support for Navisworks, #46; not yet run on a PC with Navisworks)
- The Setup wizard finds Navisworks Manage / Simulate 2022-2027 and offers one plugin task per year found (others greyed out). It installs the per-user bundle with only the chosen years and binds it to the installed API version; running Setup again repairs and re-binds; uninstall removes the bundle.
- `install.ps1` does the same for every detected year, or the years in `-Navisworks` (exit code 4 if the plugin cannot be installed). `install-navisworks.ps1` uses the same command (`--install-navisworks` of the server exe).
- Setup, the uninstaller and `install.ps1` also refuse to run while Navisworks is open ("Save your work and close Navisworks, then click Retry.").

### Added (N1c: Navisworks clash tools, Manage only, #44; not yet run in Navisworks)
- `list_clash_tests`, `get_clash_results` (distance and position in mm, items with Revit ids), `run_clash_test`, `set_clash_status`, `assign_clash`, `comment_clash`, `group_clashes` (list, level, grid or item property) and `export_clash_report` (our own HTML / XML, into the BIMRadar exports folder). Writes preview by default. Undo of clash changes is not yet verified; running a test asks for confirmation.
- In Navisworks Simulate the clash tools are absent and `list_navisworks_tools` says why. Update the server together with the plugin.
- To do: check the Navisworks 2027 Clash Detective redesign for API changes.

### Added (N1b: Navisworks read tools, #43; not yet run in Navisworks)
- `list_models`, `get_selection_tree`, `get_item_properties` (with the Revit ElementId / UniqueId when the file carries them), `search_items`, `get_current_selection` and `select_items` (changes only the on-screen selection). All are read-level, bounded and paged. Items are identified by InstanceGuid, or by a tree path when there is none.

### Added (N1a: Navisworks, #42; not yet run in Navisworks)
- Navisworks 2022-2027 plugin (bundle in the release zip under `navisworks\`, manual install with `install-navisworks.ps1`), with `get_document_info`.
- One Revit and one Navisworks session can be attached at once: `list_navisworks_tools`, `call_navisworks_tool`; `list_sessions` shows `app` and `appYear`.

### Added (T14: Settings window and schedule export, #38)
- **BIMRadar → MCP Settings** (both routes; in the add-in it sits under Status as a small button): on/off switches for **Allow changes to the model**, **Allow delete**, **Allow run code and routines** and **Allow overwriting export files**, plus the team routines folder with a folder picker. It shows what `settings.json` says now; Save writes it atomically (other keys kept, previous file as `settings.json.bak`) and applies at the next call. A file that is not valid JSON is never overwritten.
- **`export_schedule`** (read level): one schedule to CSV (Revit's schedule export) or XLSX (the table as Revit shows it, frozen header row, autofilter, plain numbers as numbers), default folder `Documents\BIMRadar\Exports\<timestamp>`, `dry_run` true by default; an existing file is replaced only with `overwrite=true` and the overwriting switch on. Returns path, rows, columns and elapsed time.

### Changed (T14)
- Refusal messages and tool descriptions name the switch and where it is: "turn on <switch name> in BIMRadar → MCP Settings".
- The Manage window's "Team folder…" now shows the path as it is written in `settings.json` (variables such as `%USERPROFILE%` are no longer expanded when it is saved again).

### Changed (T11b: reliable one-click Claude connection, #39)
- **Setup does not install while Revit or Claude Desktop is running** (owner's decision). It checks first and shows one message that names what is running, with **Retry** and **Cancel**: "Save your work and close Revit" and, for Claude, how to quit it fully (tray icon > Quit, or Task Manager > End task) because closing its window only sends it to the tray. Nothing is force-closed. Silent runs (`/VERYSILENT`, `install.ps1 -Silent`) stop with a log line and a non-zero exit code (1 / 3). The uninstaller follows the same rule. After installing, the finish page offers a ticked **Open Claude Desktop now**.
- **"Connect BIMRadar to Claude" is never greyed out or skipped.** It writes the standard `%APPDATA%\Claude` config plus every `Packages\Claude_*` (Store) location found, even when Claude Desktop is not detected, then **reads the file back** and checks that `bimradar.command` points to an existing exe (`--register-claude`, new `--verify-claude`). A failure shows an error page with the reason and the log path.
- **`%LOCALAPPDATA%\BIMRadar\Mcp\install.log`**: Revit years found, selected tasks, Claude locations, files written, backups and the result of every step.
- **Self-heal at Revit start-up**: the add-in checks Claude Desktop's config on a background thread and adds or fixes the `bimradar` entry when a Claude update or reset dropped it or the exe is gone (same tested merge code, now in `src/Shared`). Never blocks or crashes Revit; logged.
- **All permission switches are ON by default** (owner's decision, amends T4): a new `settings.json` has all four true, a missing key means on, an existing file is never changed by Setup (an unusable one is copied aside and recreated). `dry_run`, previews and one Ctrl+Z are unchanged. Refusal messages now say "turn on <switch> in settings" without a file path (the Settings button follows in T14).
- **Old default upgraded:** a `settings.json` that is exactly what earlier builds generated (all four switches false, the generated `_note`, no other key, no team folder) is upgraded to all on, by Setup (also on repair) and by the add-in at Revit start-up (background thread), with the same safe write (previous file kept as `settings.json.bak`) and a line in `install.log` / the BIMRadar log. A file the user changed in any way is never touched.
- Finish page notes: Revit asks once about an unsigned add-in, choose **Always Load**; if BIMRadar does not appear in Claude, run the Setup again. **Running Setup again is a repair** (files, add-in, Claude entry, settings file).
- Fixed (T10): "Duplicate to my routines" in the Manage window is only enabled for team routines.

### Added
- **Routines ribbon** (T10): one "Routines" dropdown on the BIMRadar tab (MCP panel) lists personal and team routines (sorted, group headings when there are two or more groups, a store label when an id exists in both, up to 50 rows then "More...", last row "Manage..."). Clicking runs the routine with **no AI**: Claude Desktop and the listener are not needed. A parameter dialog (typed inputs, "Use selection" for element ids, last values remembered in `routine-defaults.json`, never element ids) appears only when the routine has parameters; a confirm box appears when the routine changes the model; the result box shows counts, output (copyable) or the error with line numbers. Each run is one Ctrl+Z "BIMRadar: <routine name>".
  A ribbon run needs neither `allowRunCode` nor `allowWrites` (a person is clicking); the danger-scan warning stays and the audit log records source=ribbon. MCP `run_routine` keeps its gates (`RoutineRunOptions.Source`).
  **Manage** window: search, edit name/description/group/parameters/code, save (compiles first, errors with line numbers), delete to `.trash`, duplicate team to personal, refresh, set the team folder (safe write of `teamRoutinesFolder`), Run. Read-only for team folders that cannot be written.
  pyRevit route gets the same dropdown from the same DLL (called from `startup.py`); only one Routines button shows when both routes are installed.
- **Routines** (T9): `save_routine`, `list_routines`, `get_routine`, `run_routine` and `delete_routine`. A routine is a folder with `routine.json` (name, group, description, author, modifies_model, parameter definitions: string, number, integer, bool, length_mm, element_id, element_ids, choice) and `code.cs` (the same script body as run_code). Personal store `%APPDATA%\BIMRadar\Mcp\routines`, optional team store from the new `teamRoutinesFolder` setting (read-only teams are detected; the same id in both stores is listed twice, labelled; nothing overrides anything).
  `save_routine` compiles first and refuses to save on errors (with line numbers); needs `allowRunCode`. `run_routine` runs the saved code with validated parameters through the same engine and rules as run_code, with no AI, as one undo step "BIMRadar: <routine name>". `delete_routine` needs `allowDelete` and moves the folder to `.trash`. A public `RoutineService` (List, Get, Run) lets the ribbon of the next ticket run routines with Claude closed.
- **run_code** tool and the shared **code engine** (T8): compiles C# with Roslyn against the running Revit's API and runs it inside Revit (`doc`, `uidoc`, `uiapp`, `app`, `parameters`, `Output`), cached by the SHA-256 of the source plus Revit year (memory and `%LOCALAPPDATA%\BIMRadar\Mcp\cache\code`).
  Needs `allowRunCode` for every call (a preview executes the code too) and `allowWrites` to apply. Scripts declared read-only (`modifies_model=false`) and previews run inside a transaction group that is always rolled back; applying is one undo step "BIMRadar: Run code".
  Compile errors and run-time errors carry the line (and column) of the script text. A best-effort scan refuses obvious dangerous calls (Process.Start, network, File.Delete outside temp ...); it is not a sandbox, the code runs with the user's full rights.
  Roslyn (about 9 MB per Revit year, 14 MB on 2022-2024) ships beside the add-in DLL in its own assembly, loaded in isolation; the Revit 2027 manifest enables add-in dependency isolation. The same engine will run saved routines with no AI (T9/T10).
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
