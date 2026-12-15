# T9 decisions: routine store and the routine tools (#18)

## What it is

A **routine** is a saved, named, parameterised script. It is created or edited by the AI (`save_routine`) or by a person editing two small files, and it is re-run later **without any AI**: through `run_routine`, and (T10) from the ribbon dropdown. Running goes straight to the T8 engine (`ScriptEngine.Compile` / `Run`, cached by the hash of the code); there is no call to any model, no network and no dependency on the MCP pipe.

Where things live:

| Piece | Where | Revit needed? |
|---|---|---|
| Model, validation, JSON, parameter conversion, stores, catalog (personal + team) | `src/Shared/Routines/` (compiled into the Revit DLL, the server and the test project) | no |
| `RoutineService` (the door for the tools and for the ribbon) | `src/BIMRadar.Mcp.Revit/Routines/` | yes (it runs scripts) |
| The five MCP tools | `src/BIMRadar.Mcp.Revit/Tools/Routines/` | yes |
| `teamRoutinesFolder` setting | `src/Shared/Settings.cs` | no |

The ticket names `src/BIMRadar.Mcp.Revit/Routines/` for Store, Model and Settings. The Revit-free parts live in `src/Shared/Routines/` instead so the existing shared test project compiles and tests them (the Revit DLL cannot be built or run here). The Revit project links `src/Shared` as it always did, so nothing changes for the add-in.

## Format (version 1)

One folder per routine, the folder name is the id:

```
%APPDATA%\BIMRadar\Mcp\routines\
  renumber-doors\
    routine.json     metadata and parameter definitions
    code.cs          the script body, exactly the text run_code takes (T8 shape)
  .trash\            replaced and deleted routines (created on demand)
```

`routine.json` (indented, fixed key order, snake_case):

```json
{
  "format_version": 1,
  "id": "renumber-doors",
  "name": "Renumber doors",
  "description": "Numbers the doors of each level in reading order.",
  "group": "Doors",
  "author": "loay",
  "modifies_model": true,
  "created": "2026-12-15T10:00:00Z",
  "updated": "2026-12-15T10:00:00Z",
  "engine_version": "1+roslyn4.8",
  "template_version": "1",
  "parameters": [
    {
      "name": "prefix",
      "type": "string",
      "description": "Text before the number",
      "required": false,
      "default": "D-"
    },
    {
      "name": "start",
      "type": "integer",
      "description": "First number",
      "required": true,
      "default": 1,
      "min": 0,
      "max": 9999
    },
    {
      "name": "mode",
      "type": "choice",
      "description": "Order of numbering",
      "required": false,
      "default": "Level",
      "options": ["Level", "Room"]
    }
  ]
}
```

- `id` is a **slug** and the folder name: 1 to 64 characters of `a-z`, `0-9` and single hyphens, no leading or trailing hyphen, not a Windows device name (`con`, `nul`, `com1` ...). No dot, slash, backslash, colon or space is possible, so an id can never leave the store (the store also checks that the resolved folder is a direct child of the root). A name without Latin letters (Arabic) cannot be turned into an id: the AI must give an explicit `id`.
- `group` is the heading in the ribbon dropdown (empty = "General"). `icon` is optional and reserved for a later ticket.
- `created` / `updated` are UTC `yyyy-MM-ddTHH:mm:ssZ`. `created` survives an overwrite.
- `engine_version` / `template_version` are informational (what compiled it last). Recompiling is decided by the T8 cache key (source, Revit year, engine, template, API version), so an engine upgrade needs no migration of routines.
- Parameter `type`: `string`, `number`, `integer`, `bool`, `length_mm`, `element_id`, `element_ids`, `choice` (needs `options`). `min` / `max` apply to the numeric types. A parameter name is a plain identifier. At most 40 parameters.
- **`length_mm`**: the person (ribbon dialog, AI) works in millimetres; the script receives **feet** (Revit's internal unit), so `Param<double>("gap", 0)` can go straight into the API. `default`, `min`, `max` are in millimetres.
- Values are converted by `ParameterBinder` (shared by `run_routine` and the T10 dialog): decimal numbers use a dot, a `bool` accepts `true`/`false` text, a `choice` matches case-insensitively and is passed with the spelling of the option, `element_ids` accepts a list or `"1, 2;3"`. A value that was not given takes the default; a required parameter without a value is an error; a name the routine does not define is an error (a typo never passes silently); all errors are reported together.
- Limits: name 80 characters on one line (it names the undo step), description 1000, group 40, code 200000 characters (same as run_code).

### Versioning and migration

- `format_version` is mandatory. This build writes and reads **1**.
- A file with a **higher** number is refused with a clear message ("newer than this build understands, update BIMRadar MCP") and listed as damaged; it is never rewritten, so an old add-in cannot destroy a newer routine.
- Unknown keys are ignored when reading (a field added in a later minor release does not break an older build) and dropped when this build rewrites the file.
- The place for an upgrade is `RoutineJson.FromJson` (marked in the code): when format 2 appears, it converts 1 to 2 in memory, and the next save writes 2. Files are never migrated behind the user's back by reading.
- The code file has no format of its own: it is the T8 script body, and `ScriptTemplate.TemplateVersion` is its version. A template change that breaks old bodies would bump `format_version` together with a conversion step.

## Stores

- **Personal**: `%APPDATA%\BIMRadar\Mcp\routines`, created on first save.
- **Team** (optional): `"teamRoutinesFolder": "\\\\server\\share\\routines"` in `settings.json` (environment variables such as `%USERPROFILE%` are expanded). Missing key, empty text = no team store. A key of the wrong type is ignored with a note (`list_routines` shows it; the status dialog shows it); it never closes a permission gate. The file stays backward compatible: an old `settings.json` loads exactly as before, the default file is unchanged, and the constructor `McpSettings(...)` keeps its old signature.
- The team folder is **never created** by us (a typo must not make an empty share folder); if it is missing the personal store keeps working and `list_routines` says the team folder was not found.
- **Read-only team**: detected by trying to create and delete a small temporary file in the folder (file attributes and ACL reads are unreliable on shares). Read-only means: listed, readable, runnable, but `save_routine`, overwrite and `delete_routine` are refused with the reason. Every listed routine carries `writable` for its store.
- **Same id in both stores**: both are listed, each labelled `personal` / `team`. Nothing overrides anything. `get_routine`, `run_routine` and `delete_routine` need `store` when the id exists in both (the error names both); with a unique id `store` is optional. `save_routine` always names its target store (default personal) and warns when the same id exists in the other one.
- **Damaged routines** (bad JSON, missing file, id different from the folder name, folder name not a slug, validation failure, newer format) are listed with an `error`, never thrown, and cannot run. Folders starting with a dot (`.trash`, `.tmp-*`) are not routines.
- **Atomic writes**: a save writes the new routine into a fresh `.tmp-<guid>` folder inside the store, then swaps it in by renaming folders (same volume, so a rename). If the id existed (overwrite) the old folder is first renamed into `.trash\<id>-<utc timestamp>`, and put back if the swap fails. A crash leaves either the old routine, the new one, or a stray `.tmp-*` folder, never half of one. Folder renames are atomic on NTFS; on a network share they are as atomic as the share makes them.
- **Delete** never erases: the folder is moved to `.trash\<id>-<yyyyMMdd-HHmmss>` (a counter is appended when two land in the same second). Restoring = move the folder back and rename it to the id. Nothing prunes `.trash`.

## MCP tools

| Tool | Permission label | What it needs in settings.json | Notes |
|---|---|---|---|
| `list_routines` | read | nothing | both stores, `store` and `group` filters, `stores` info (path, writable), `notes`, `error` per damaged routine |
| `get_routine` | read | nothing | metadata, parameters, code |
| `save_routine` | run_code | **`allowRunCode`** | compiles first; refuses to save on compile errors and returns them with line and column; refuses an existing id without `overwrite: true`; result lists the parameters |
| `run_routine` | run_code | **`allowRunCode`** for every call; `allowWrites` to apply | same rules as run_code (below) |
| `delete_routine` | delete | **`allowDelete`** only | moves to `.trash` |

### Permission choices

- **`save_routine` needs `allowRunCode`, not `allowWrites`.** Saving writes a file under the user's profile (or the team share) and compiles; it runs nothing and does not touch the model. It needs `allowRunCode` because a saved routine is code that will later run with the user's full rights, and the AI should not be able to plant it while the user has code execution switched off. It does not need `allowWrites`: that flag freezes the model, and a user who froze the model should still be able to save a read-only routine. The generic tools/list sentence for run_code ("applying also needs allowWrites") would be wrong for this tool, so tools can now supply their own permission sentence and `enabled` flag (`ICustomPermission` in `Tools/Routines/RoutineTools.cs`, used by `ToolRegistry.Describe`).
- **`delete_routine` needs `allowDelete` only**, where a model delete needs `allowWrites` and `allowDelete`. It is a delete-like action (files disappear from the store), so it stays behind the delete gate, but no model element is touched, and the folder is recoverable from `.trash`. Tying it to `allowWrites` would make routine housekeeping impossible for a read-only setup for no safety gain. (The ticket asked for allowDelete or a documented better choice: this is allowDelete, with the exact reason allowWrites is not added.)
- **`run_routine`** follows run_code to the letter (T8 decisions): `allowRunCode` for every call, even `dry_run`, because a preview executes the code; `modifies_model=true` and `dry_run=false` also needs `allowWrites` (checked by the shared WriteRunner); `dry_run` defaults to **true**; a routine with `modifies_model=false` is always run inside a group that is rolled back (a script that tries to write has its changes discarded and the result says so); applying is **one undo step named `BIMRadar: <routine name>`**; any script or Revit error rolls everything back; the danger scan applies (`acknowledge_risks`). Implementation: `RunCode.Execute` was extracted from `run_code` and takes a request with its own tool name, undo text, audit fields and advice sentences, so there is exactly one run path for both tools (no copy of the transaction logic).
- The tools/list `enabled` flag for `run_routine` shows `false` when only `allowRunCode` is on, the same known cosmetic gap as run_code (T8 notes).
- **Audit** (`%LOCALAPPDATA%\BIMRadar\Mcp\audit`): `save_routine` logs `saved` / `overwritten` / `refused` / `denied` with id, name, store, hash, length, first 200 characters of the code and parameter names (never the whole code, never values); `delete_routine` logs `deleted` / `refused` / `denied`; `run_routine` logs through the same path as run_code (`preview`, `read_only_run`, `applied`, `rolled_back`, `run_failed`, `denied`, `refused`) with `routine_id`, `routine_store` and `origin` (`mcp` or `ribbon`) added.

## RoutineService: what T10 calls

```csharp
namespace BIMRadar.Mcp.Revit.Routines
public sealed class RoutineService
{
    public RoutineService();                                   // real stores; settings.json re-read at every call
    public IList<RoutineEntry> List();                         // both stores, damaged ones with Error; never throws
    public IList<string> Notes();                              // problems with the stores themselves
    public RoutineEntry Get(string id);                        // with code; null if none; RoutineException if the id is in both stores
    public RoutineEntry Get(string id, string store);
    public RoutineRunResult Run(string id, IDictionary<string, object> values, UIApplication uiapp);
    public RoutineRunResult Run(string id, IDictionary<string, object> values, UIApplication uiapp, RoutineRunOptions options);
    public static void WarmUp();                               // loads Roslyn in the background
}
public sealed class RoutineRunOptions { string Store; bool DryRun /*false*/; bool AcknowledgeRisks; string Origin /*"api"*/; }
public sealed class RoutineRunResult { bool Ok; string Error; int ErrorCode; RoutineEntry Routine; Dictionary<string, object> Data; }
```

- No MCP pipe, dispatcher, listener or network is involved: `Run` calls the settings, the shared run path and the engine directly. It must be called on Revit's API thread (a ribbon command is). It works with Claude closed and the MCP server stopped. `Run` never throws for a refusal or a failing routine: `Ok=false`, `Error` is a sentence for a dialog, `ErrorCode` is an `ErrorCodes` value (`Disabled` when a gate is off), `Data` is the same dictionary the tool returns (value, output, changes, compile info, note).
- **Defaults differ on purpose**: the tool defaults to `dry_run=true` (an AI must preview first); the C# `Run` defaults to `DryRun=false` (a person who clicked Run in the ribbon wants it applied; E20's "model-changing routines ask me first" is the dialog T10 shows before it calls). `DryRun=true` is available for a Preview button.
- `List()` and `Get()` only read files, so the Manage window may call them from any thread; `Run` needs the API thread and the 30 s request limit of the pipe does not apply to it (T8 decisions: progress dialog and cancellation come with T10).

## Open questions for T10

1. **Do ribbon runs need `allowRunCode`?** `RoutineService.Run` applies the same gate as the tool (`allowRunCode`, plus `allowWrites` to apply). That is the safest reading of "same rules" and means a user who never enabled run_code cannot run routines from the ribbon either, which may surprise a team that shares routines. If T10 wants the ribbon to be allowed without `allowRunCode`, that is one decision in `RunCode.Execute` (a request flag), not a redesign. Left closed until decided.
2. Managing from the window (edit metadata, rename, delete, move between stores) needs public wrappers around `RoutineStore.Save` / `MoveToTrash` with the same gates as the tools; the store layer already has them.
3. Per-run progress and cancellation (`CancellationToken` on `ScriptBase`) are not in this ticket.
