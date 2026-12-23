# N2 decisions: sets, clash tests and recipes (#53)

## Sets (main Navisworks plugin, works in Manage and Simulate)

`list_sets`, `create_search_set`, `create_selection_set`, `delete_set`. Logic in `Pure/Set*.cs` (tested on a fake); `NavisSetStore` is the only code on the Sets API.

- Conditions: `{category, property, op, value}` by **display names**. `conditions` are ANDed; `or_groups` (a list of lists) ORs groups. At most 20. Whether OR groups behave this way is to verify.
- `equals` compares the stored value type that matches the JSON type (text, whole number, decimal, boolean). A length or a named value may not match a plain number: use `contains`. Case behaviour is Navisworks' own (to verify); this differs from `search_items`, which ignores case.
- `not_equals` means "has the property and it differs". A bare negation would also match every item without the property.
- A set is addressed by full path (`Folder/Set`) or unique name. Names we create may not contain `/`. Ambiguity is refused.
- `overwrite` replaces the set **in place** (same folder and position). Folders are created as needed. A folder is never replaced; a non-empty folder is deleted only with `include_contents`.
- `delete_set` is delete level (`allowWrites` and `allowDelete`). Each write is one Navisworks transaction with `dry_run` true by default.
- The preview count of a search runs the search (`FindAll`), which we cannot bound.

## Clash tests (clash assembly, Manage only)

`create_clash_test`, `update_clash_test`, `clash_between`.

- A side given as a set is assigned as a **selection source**, so the test stays linked to the set and a search set is re-evaluated on each run. A side given as item ids is a fixed selection.
- `tolerance_mm` is converted to document units; default 0. Type default `hard`.
- Any call that runs a test (`clash_between`, `create_clash_test` with `run=true`) is treated like `run_clash_test` (N1c): irreversible, warned in the preview, confirmed in Navisworks, no promise of Ctrl+Z. Creating or changing a test without running it asks nothing.
- `clash_between` does sets, test and run in **one transaction**. It finds sets and the test by name, so calling it again updates them. A default-named set (`BIMRadar – <name> – A` / `B`) or a set named with `a_name` / `b_name` is replaced without an `overwrite` flag; the preview shows "replace with". A side given as a string uses that set unchanged.
- The summary is moved to the top of the tool result (`testId`, `resultIds`, `resultCount`, ...), so a recipe can write `{{steps.1.result.resultIds}}`. `results` is 20 by default, at most 50 (the limit of `clash_to_revit`).

## Recipes

### One format for recipes and T12 workflows

A recipe is a named list of steps. A T12 workflow is a recipe whose steps are all routines: the fixed values are literals in `arguments`, "ask once" values are recipe `parameters`, and "output of the previous step" is `{{steps.N.result...}}`. T12 needs no second format.

```json
{
  "format_version": 1,
  "id": "ducts-vs-framing",
  "name": "Ducts vs framing",
  "description": "",
  "author": "loay",
  "created": "2026-12-23T10:00:00Z",
  "updated": "2026-12-23T10:00:00Z",
  "parameters": [ { "name": "level", "type": "string", "description": "Level name", "required": true } ],
  "steps": [
    { "tool": "clash_between", "app": "navisworks", "arguments": {
        "name": "Ducts vs framing {{level}}", "tolerance_mm": 10,
        "a": [ { "category": "Element", "property": "Category", "op": "equals", "value": "Ducts" },
               { "category": "Element", "property": "Reference Level", "op": "equals", "value": "{{level}}" } ],
        "b": [ { "category": "Element", "property": "Category", "op": "equals", "value": "Structural Framing" } ] } },
    { "tool": "clash_to_revit", "app": "server", "skip_if_empty": true, "arguments": {
        "test": "{{steps.1.result.testId}}", "result_ids": "{{steps.1.result.resultIds}}", "action": "color" } }
  ]
}
```

A step is `{tool, app: revit|navisworks|server, arguments}` or `{routine, arguments, store?}`; both take `skip_if_empty`. Parameters use the routine definitions and binder, except that **`length_mm` stays in millimetres** (tools take mm; `run_routine` converts for the script itself). At most 30 steps, 40 parameters.

### Placeholders

`{{name}}` and `{{steps.N.result.key[0].key}}`, N an earlier step. It is substitution only:
- nothing is evaluated; a path follows JSON keys and list indexes, nothing else;
- only argument **values** are filled; tool, app, routine id and argument names are literal;
- a filled value is never scanned again, so a parameter containing `{{...}}` stays text;
- a string that is one placeholder keeps the value's type; inside longer text only single values fit;
- an optional parameter without a value removes the argument (or list item) that is only that placeholder;
- malformed or unknown placeholders are refused when saving. There is no escape for a literal `{{`.

### What cannot be a step

`run_code` (a parameter would become part of a script, and it would skip the compile and permission check of `save_routine`), `run_routine` (use a routine step), routine and recipe management, and session tools. Server steps: `clash_to_revit`, `list_sessions`. A risky routine cannot be acknowledged from a recipe.

### Storage

Beside the routines: `%APPDATA%\BIMRadar\Mcp\recipes\<id>\recipe.json`; team: `<teamRoutinesFolder>\recipes\<id>\recipe.json` (inside the folder the user chose, never its parent). Same rules as T9: slug ids, new folder swapped in by rename, replaced and deleted versions in `recipes\.trash`, damaged files listed with an error. The routine store ignores a `recipes` folder that has no routine files and refuses to overwrite or delete it. An **older** add-in sharing the team folder lists it as one damaged routine; it cannot run it, but its `save_routine` with id `recipes` and `overwrite=true` would move it to `.trash`.

### Running

- `run_recipe` uses the attached sessions. All steps are looked up before the first one runs. It stops at the first failure; a tool error, a failed `clash_to_revit` action and `ok: false` from a routine are failures. Each step reports status (`ok`, `failed`, `skipped`, `not_run`), time, the arguments used and the result (very large ones are only named).
- `dry_run` defaults to **true**, like every write tool. True: every step that supports `dry_run` gets `true`; a step without it runs only if read-only. A step that needs a value only an applied step produces is `skipped`. False: steps that support it get `false`, except a step that sets its own `dry_run`.
- All permission switches and confirmations are the applications' own.
- **A recipe is not one undo step.** Each step is its own undo step, and steps before a failure stay applied. One Ctrl+Z for a whole run is only possible later, for recipes made only of Revit routines run as a T12 workflow.
- `save_recipe` needs no switch (it stores data; every step is gated when run). `delete_recipe` needs `allowDelete`, like `delete_routine`.

## Follow-ups
- Recipes in the T10 ribbon dropdown (Revit-only recipes can run without the server; others need a runner outside it).
- T12: run a routine-only recipe inside one Revit transaction group.
