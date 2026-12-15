# T8 checklist: run_code and the code engine (Loay, real Revit)

Use a COPY of a test model (never a live project) with a few walls, doors and two levels. Start BIMRadar MCP and connect Claude Desktop as for T3. Repeat the important steps on the oldest (2022-2024, .NET Framework) and the newest (2027) Revit you have, and once on 2025 or 2026.
Ask Claude in plain words; the sources below are what it should send. Settings file: `%APPDATA%\BIMRadar\Mcp\settings.json`. Audit files: `%LOCALAPPDATA%\BIMRadar\Mcp\audit\`. Compiled cache: `%LOCALAPPDATA%\BIMRadar\Mcp\cache\code\`.

## A. Load and gates
1. Install the build (wizard or zip). In the add-in folder (`%APPDATA%\Autodesk\Revit\Addins\<year>\BIMRadar.Mcp\`) check that `BIMRadar.Mcp.Roslyn.dll`, `Microsoft.CodeAnalysis.dll` and `Microsoft.CodeAnalysis.CSharp.dll` sit beside `BIMRadar.Mcp.Revit.dll`. Revit 2027: the manifest `BIMRadar.Mcp.addin` contains `UseRevitContext` False. Start Revit: the BIMRadar tab and the MCP buttons appear (**2027: this is the isolation check; if the tab is missing, see the log and swap in the plain manifest**).
2. `allowRunCode` false (default): ask for any script, including a harmless preview. Expect the "disabled" error naming `allowRunCode` and the file; nothing runs (no Revit activity, an audit line with status `denied`).
3. `allowRunCode` true, `allowWrites` false: a read script (step 4) works; applying a write (step 8) is refused naming `allowWrites`; the preview of a write script (step 7) works.

## B. Read scripts
4. `var n = new FilteredElementCollector(doc).OfClass(typeof(Wall)).GetElementCount(); Output.WriteLine("walls: " + n); return n;` Expect `ok:true`, `value` = the wall count, `output` "walls: N", `discarded:true` and the note "Read-only run", `changes.total` 0. The Undo list in Revit shows NO new entry. The first call after Revit started may take several seconds (note `compile.ms`); `compile.from` is `compiled`.
5. Return a list of dictionaries (id, name, category of 5 elements via `new Dictionary<string, object> { {"id", e.Id}, {"name", e.Name} }`): ElementIds arrive as numbers, an `Element` returned directly arrives as an object with elementId/uniqueId/name/category. Return an `XYZ`: x,y,z in feet.
6. Return a very large list (all elements of the model with long strings): result is cut (`valueTruncated` or the `preview` object), not an error and not a freeze.

## C. Writes, preview and apply
7. Script `foreach (var w in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Take(3)) { w.get_Parameter(BuiltInParameter.ALL_MODEL_MARK).Set("T8"); } return null;` sent with `modifies_model:true` (dry_run default): the result lists `changes.modified.count` 3 (more if dependents), `discarded:true`, `applyEnabled`; the model is unchanged and the Undo list has no entry. Check the walls' Mark parameter: not "T8".
8. Same script with `modifies_model:true, dry_run:false`: Marks are "T8", the Undo list shows ONE entry **"BIMRadar: Run code"**, one Ctrl+Z reverts all three; the audit line has status `applied`, the source hash and the first 200 characters (not the whole source).
9. Same script with `modifies_model:false` (or omitted) and `dry_run:false`: the model is unchanged, the result says the script tried to change N elements and they were DISCARDED (`declaredReadOnlyButChanged`), no undo entry.
10. A script that adds elements (create a wall through `Wall.Create` or `doc.Create`) and deletes one, preview: `changes.added`, `changes.deleted` with counts, categories and ids; model unchanged afterwards (ids from the preview do not exist).
11. A script that opens its own `Transaction`: fails with Revit's "transaction already open" style message; the model is as before. (The tool text says not to; check the failure is clean.)

## D. Errors and lines
12. Compile error: a 5-line script with an unknown name on line 3 (`var c = a + missingName;`). Expect `ok:false, stage:compile` and an error with `line:3`, the right `column`, `lineText`. Nothing ran. Repeat with a bad `using Does.Not.Exist;` as the first line: line 1.
13. Run-time error on line 3 (`var r = a / zero;`): preview and apply both report `DivideByZeroException` with `line:3` and the line text; apply leaves no change and no undo entry ("Rolled back"). **On 2022-2024 check that the line is present; if it says "line not available", note it (risk 4 in the verification file).** An exception thrown inside a lambda or local function also gives the user line.
14. A script that writes to the model and THEN throws: the model is unchanged (rollback), in preview and in apply.
15. A script that makes Revit raise a warning (for example overlapping walls): the warning is dismissed without a dialog and listed in `revitWarnings`.

## E. Cache
16. Run the step 4 script twice: the second result says `compile.from` is `memory cache` with a few ms. Change one character (a space in a string): compiles again (`compiled`). Restart Revit and run the original again: `disk cache` (a file named like the hash exists in the cache folder), and it is fast. Run it on a different Revit year: compiles again (the year is part of the key).
17. Delete the cache folder while Revit runs; run again: works (recompiles), no error.

## F. Safety
18. A script containing `System.Diagnostics.Process.Start("notepad")`: refused before anything runs, the message lists the line; with `acknowledge_risks:true` it runs (use notepad, then close it). Same for `File.Delete(somePath)` (not under temp), `new HttpClient()`. A script that only writes to the temp folder and deletes a temp file is not refused. Text inside comments or strings (`// Process.Start`) is not refused.
19. The tool text in the AI client says the code runs with the user's full rights and is not a sandbox.
20. Time: `System.Threading.Thread.Sleep(40000); return 1;` Expect the Timeout error after about 30 s (Revit stays busy until the sleep ends). A script of about 20 s returns normally with a note about the 30 s limit.

## G. Packaging and coexistence
21. pyRevit route: installed from the wizard with pyRevit, `%APPDATA%\pyRevit\Extensions\BIMRadar-MCP.extension\bin\R<yy>\` has the same DLL set; start through the pyRevit button only (add-in route not installed): run steps 4 and 8.
22. With another Roslyn-based add-in loaded in the same Revit session (for example a scripting add-in you use): run step 4 before and after loading it; both must keep working. Note the two add-ins' versions.
23. Size: the add-in folder is about 14 MB on 2022-2024 and about 9 MB on 2025-2027.
