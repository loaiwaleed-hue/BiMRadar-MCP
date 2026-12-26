# T12 decisions: workflows, several routines in one click (#35)

## One format
A workflow is a recipe made only of `{routine: id}` steps (N2). Same file, store, validation, placeholders, trash and MCP tools; Claude makes one with `save_recipe`. Two optional additions, written only when used:
- step `"enabled": false`: kept, not run;
- recipe `"group"`: orders workflows.

Old files load unchanged. An older build ignores `group`, and lists a recipe that has `enabled` as damaged ("unknown key"), so it can never run a switched-off step.

## Running in Revit
- `WorkflowService` (beside `RoutineService`) needs no AI, server, pipe or listener. The Revit-free parts (planning, stepping, builder model, result text) are in `src/Shared/Workflows/` and tested.
- **One undo step.** The runner opens one `TransactionGroup` "BIMRadar: <workflow name>" through the existing undo helper. Each step is a `Transaction` in it, with **no group of its own** (`RunCode.RunInGroup`), so nothing depends on nested groups. The single-routine path (`RunCode.Execute`) is not changed.
- A routine with `modifies_model: false` has its transaction rolled back at once. A model-changing step is committed into the group, so later steps see its changes.
- A failure or a cancel rolls the group back. A test run does every step the same way and rolls the group back at the end. Files that a step writes are not rolled back.
- If no step committed, the group is rolled back instead of merged, so there is no empty undo entry.
- **Checked before anything runs:** routines missing or damaged, parameters that were removed, new required parameters, values and question types that no longer fit, references to switched-off steps, compile errors, and (after the questions) the range of the answers. The run uses the code read at that moment, so the risk list in the confirm box is for the code that runs.
- Values from a step can only be checked when the step is reached; a wrong one fails that step and rolls everything back.
- A `length_mm` parameter takes millimetres, also when the value comes from an earlier step. A routine that returns Revit feet must convert before returning.
- Permissions follow T10: a ribbon run needs neither switch; one confirm box when a switched-on step changes the model or the danger scan finds something.
- **Cancel between steps:** a modal window posts each step at Background priority, so a click is handled between two steps. A running step cannot be stopped. A Cancel pressed during the last step still rolls back, because finishing is a separate tick.
- Audit: one line per step (`workflow_step` or `run_failed`, with `workflow_id` and `workflow_step`) and one `run_workflow` line with the outcome (`applied`, `preview`, `rolled_back`), all `source=ribbon`.

## What a step returns
`{{steps.N.result.value...}}` is what the routine returned. An applied `run_routine` result nests it under `result.value`, a preview does not; `run_recipe` now lifts `value` and `output` to the top for routine steps, so one workflow means the same in both places. The nested copy stays.

For "From step N" the builder offers the names a routine returned last time (`%APPDATA%\BIMRadar\Mcp\routine-outputs.json`: names only, never values).

## Dropdown
Workflows come first, under "— Workflows —", sharing the 50 rows. When there are workflows the routine groups always have headings. **Recipes with tool, Navisworks or server steps are not listed** (Revit cannot run them without the server). Manage > Workflows lists them with that reason. Because workflows sit above the routines, routine rows move down once a workflow exists (see T10 on Quick Access shortcuts).

## Builder and parameter table
- Manage has a "Routines | Workflows" switch. Test run works on unsaved edits; Run uses the saved workflow. New workflows go to the personal store; the id is made from the name.
- A value Claude saved in a form the table cannot show (text with a placeholder inside, a path other than `result.value`) appears as "Set by Claude (kept)" and is saved unchanged. Move and Remove renumber its step references.
- The Parameters tab is now a table. `min` / `max` of a numeric parameter are kept but not shown.

## JSON and paths elsewhere (scan of the BIMRadar windows)
- Manage > Parameters was the only place where JSON was typed. Removed.
- The damaged-routine text said "fix the files by hand"; it now says to delete it or ask Claude to save it again.
- Not changed: a `settings.json` that is not valid JSON is never overwritten, so the Settings window and the team-folder dialog report it and it must be fixed (or deleted) by hand. A "reset settings" button would close this.
- Not changed: the team folder box (Settings and team-folder dialog) accepts a typed path, but has Browse. Status, Manage > Info and the Navisworks Rules window show file paths, read-only.

## Follow-ups
- Existing (T10), not changed here: after an **applied** single routine run the ribbon result box shows no Output or Result, because `RoutineResultText` reads them at the top level and the apply path nests them under `result`. `StepData.Lift` would fix it in one line.

## T12b: the same single undo through Claude (#70)

**Route: one Revit tool, `run_workflow`, chosen by the server.** `run_recipe` sends a recipe made only of routine steps to it (id, store, parameters, dry_run, acknowledge_risks). The tool runs `WorkflowService.Start` with source `mcp`, so the ribbon and the AI client share one run path and one undo group.
- Why a Revit tool: the group must be opened and closed on Revit's API thread within one call. A "begin group / run step / end group" protocol would leave a group open between requests whenever the server or client stopped.
- Why not `batch`: it takes write tools with a plan, not routines, and has no values passed between steps.
- Why not let the server send the steps: Revit reads the recipe and routines from the same stores, and checks them there before anything runs.
- The rules that need no Revit are in `McpWorkflow` (Shared, tested); the tool is a thin adapter.

**Gates.** allowRunCode for every call (also at the pipe backend, as for any run_code level tool), allowWrites to apply a workflow that changes the model, asked again at every step; dry_run defaults to true; risky calls need acknowledge_risks, for the whole workflow, before the first step. Only the `ribbon` source skips the switches (`WorkflowGates`). Audit source is `mcp`, for step lines, the `run_workflow` line and refusals.

**Preview** is the ribbon's test run: every step runs, later steps see earlier results, the group is rolled back.

**Questions** are answered by `parameters`; all missing required ones are listed in one message before anything runs.

**Fallback.** If the attached add-in has no `run_workflow`, the server runs the steps one by one as before and the result says so (`singleUndo: false`). There is **no** fallback when Revit cannot be reached, refuses, or does not answer: any of these could otherwise turn into a second, step-by-step run.

**Time.** `run_workflow` is an `ILongRunningTool` (600 s); the server waits 615 s. With no final answer (run limit, lost connection, unreadable reply) the result is `outcome: "unknown"`, not an error, and says not to run again. The same for a direct call of `run_workflow`. Nothing that may have reached Revit is sent twice.

**Mixed recipes** (tool, Navisworks or server steps) run as before; the note says each Revit step is its own undo step.

**Not covered by the rollback** (ribbon and Claude alike): files a step writes, and changes a script makes to another open document with a transaction of its own.
