# T8 decisions: the code engine and run_code (#17)

## What it is

One engine, two callers. `src/BIMRadar.Mcp.Revit/CodeEngine/` compiles C# against the running Revit and runs it. It knows nothing about MCP, so the
`run_code` tool (this ticket) and the routines of T9/T10 (re-run from the ribbon with no AI) use the same two calls:

```csharp
CompileResult c = ScriptEngine.Compile(source);                          // cached by hash; errors carry line + column of the user's text
RunResult r     = ScriptEngine.Run(c.Script, uiapp, parameters, options); // never throws for a failing script; no transaction is opened
```

- `Run` opens no transaction. The caller decides: `run_code` uses the WriteRunner (one undo step); the routine runner (T10) will do the same
  and show its own progress and Cancel in a dialog.
- Types: `CompileResult` (Success, Script, Errors, Warnings, Source = Compiled/Memory/Disk), `CompiledScript` (SourceHash, Key, Template), `RunResult`
  (Value, Output, ErrorType/Message/Line/LineText/StackSummary), `ScriptDiagnostic` (Id, Line, Column, Message, LineText).
- `ScriptEngine.WarmUpInBackground()` compiles a trivial script on a worker thread (Compile never touches the Revit API) so Roslyn is loaded before the
  first real call. It is started by `tools/list` only when `allowRunCode` is on, so nobody else pays for it.

## Script shape (documented in the tool description too)

The source is the BODY of `public override object Execute()` in a generated class deriving from `ScriptBase`. Available: `doc`, `uidoc`, `uiapp`,
`app` (Revit `Application`), `parameters` (`IDictionary<string, object>`), `Param<T>(name, fallback)`, `Id(long)` (an ElementId on every year),
`Output.WriteLine/Write/Json`. Usings: System, System.Collections.Generic, System.Linq, System.Text, Autodesk.Revit.DB, Autodesk.Revit.UI; extra
`using X;` lines at the very top are moved into the header (their lines stay, so numbering is unchanged). Local functions replace helper methods.
No async. The engine, not the script, opens the transaction: a script must not start its own `Transaction` or `TransactionGroup` (`SubTransaction` is fine).

Return value: converted by `ResultShaper` to what the in-repo `Json` writes (numbers, strings, lists, dictionaries; enums as text; `ElementId`, `Element`,
`XYZ`, `UV`, `Category` converted; anything else `ToString()`), depth 8, 500 items per collection, 4000 characters per string, 100000 characters of JSON in
total (bigger: replaced by `{truncated, preview}`). `Output` is bounded at 64 KB.

### Line numbers

No `#line` tricks: the wrapper has a fixed header, so `generated line = user line + LineOffset` (`ScriptTemplate.Wrap` returns the offset, `WrappedScript.TryMap` maps
both ways). The user's text is not indented, so columns are unchanged. A compile error in a moved `using` maps to the user's line and column of that directive.
Messages about the wrapper itself get line 0. Run-time lines come from the portable pdb (see Loading); the first stack frame that belongs to the script assembly wins
(local functions and lambdas included). Covered by unit tests and by a real compile in CI.

## Permissions (deviation from T4, deliberate)

| Call | Needs |
|---|---|
| any call (even `dry_run=true`) | `allowRunCode` |
| `modifies_model=true` and `dry_run=false` (apply) | `allowRunCode` and `allowWrites` (the WriteRunner checks both, `PermissionGate` unchanged) |

T4 says previews are allowed with a gate off. That cannot hold for run_code: **a preview executes the code** (files, network, anything), so a preview is no safer than
an apply. With `allowRunCode` off every call is refused (`Disabled`, naming the setting). `tools/list` text for run_code says this instead of "preview allowed".
A read-only script (`modifies_model=false`) needs only `allowRunCode`, not `allowWrites`. The tools/list `enabled` flag still follows `PermissionGate.IsOpen` (both flags), so it shows
`false` for a user who has only `allowRunCode`: a known cosmetic gap, the call itself works.

## Three ways to run

| `modifies_model` | `dry_run` | What happens |
|---|---|---|
| false (default) | any | Runs inside a TransactionGroup + Transaction that is **always rolled back**. Whatever the script writes is discarded; the result says so (`discarded`, `declaredReadOnlyButChanged`). |
| true | true (default) | Same rolled-back run, with a summary of added / modified / deleted elements (counts, by category, first 200 ids). `applyEnabled`, `canApply`. |
| true | false | Through the shared `WriteRunner`: one TransactionGroup "BIMRadar: Run code", assimilated = ONE Ctrl+Z; a script error or Revit error rolls everything back; audited; result carries `changes`. |

- The rolled-back runs **commit the transaction inside the group, then roll the group back**. Revit raises `DocumentChanged` only on commit (not on rollback), and
  committing also lets Revit apply the same failure checks as a real apply. Revit warnings are dismissed and listed (`revitWarnings`), Revit errors fail the preview.
- The change summary comes from `DocumentChanged` (`ChangeTracker`), switched on only while the step runs and off before any rollback.
- A read-only document is run without a transaction (nothing can change).
- Other add-ins' `DocumentChanged` handlers see a preview's changes and the rollback. Unavoidable; noted in the checklist.
- Audit: source SHA-256, character count, first 200 characters, flags and parameter NAMES (never the whole source or values). Statuses `denied`, `refused`, `preview`, `read_only_run`, `run_failed`, `applied`, `rolled_back`.

## Danger scan (best-effort, NOT a sandbox)

`DangerScan` removes comments and string contents, then matches `Process.Start`/`ProcessStartInfo`, `File.Delete`/`Directory.Delete` without `GetTempPath` on the line,
`System.Net` and common network types, `Registry`, `DllImport`/`NativeLibrary`, `Assembly.Load*`, `Environment.Exit`. A hit refuses the call (nothing runs, any mode) with the
lines listed, until the caller repeats it with `acknowledge_risks=true`, which the tool text says to do only after the user agreed. It is bypassable (reflection, helper calls, string building);
the tool description and this file say so plainly: code runs with the user's full rights.

## Cache

Key = SHA-256 over (source hash, Revit year, engine version `1+roslyn4.8`, template version, RevitAPI file version). Memory (32 entries, least recently used out) then disk
`%LOCALAPPDATA%\BIMRadar\Mcp\cache\code\<key>.dll/.pdb` (written via temp name + move; at most 300 files and 30 days, pruned on the first write per session). Bump `EngineVersion`
when the Roslyn package or the generated code changes. Failed compiles are not cached. The compiled assembly name is `BIMRadarScript_<key prefix>`, unique per script.

## Loading and dependency isolation

Roslyn is **not** in the add-in DLL. It is in `BIMRadar.Mcp.Roslyn.dll` (a separate small project, `src/BIMRadar.Mcp.Roslyn`) with Microsoft.CodeAnalysis 4.8.0 (netstandard2.0, one version for
every year; C# 12). Only `string`, `string[]` and `byte[]` cross the boundary (called by reflection), so no Roslyn type identity is ever shared with Revit or another add-in.
All of these files are shipped in the SAME folder as `BIMRadar.Mcp.Revit.dll` (add-in folder, pyRevit `bin\R<yy>`, installer, zip).

| Revit | Runtime | Roslyn isolation | Script assembly |
|---|---|---|---|
| 2022, 2023, 2024 | .NET Framework 4.8 (one AppDomain, no load contexts) | Shim loaded by path (`Assembly.LoadFrom`: the CLR then prefers the files beside it). A narrow `AssemblyResolve` handler answers ONLY requests made by our own files (and a script asking for the add-in), never other add-ins' requests, so a different Roslyn / System.Collections.Immutable loaded by another add-in cannot be returned to us and ours is never handed to them. Different versions live side by side by identity. | Written to the cache folder and loaded with `LoadFrom` so stack traces find the pdb. Cannot be unloaded (small, capped by the cache pruning). |
| 2025, 2026 | .NET 8 | Own `AssemblyLoadContext` ("BIMRadar.Roslyn", not collectible) that resolves only files from the add-in folder; the runtime comes from the default context. Revit's built-in manifest isolation exists from 2026 but is **not used** here (reports say it does not isolate reliably, and the load context above does the job without it). | Own collectible `AssemblyLoadContext` per script (unloaded when evicted from the cache); resolves the add-in from whatever context Revit loaded it into, everything else from the default context. In-memory pdb. |
| 2027 | .NET 10 | Same load context as 2025/2026, **plus** the manifest's add-in dependency isolation: `deploy/addin/BIMRadar.Mcp.R27.addin` sets `ManifestSettings > UseRevitContext = False` and `ContextName = BIMRadar.Mcp` (semantics from the Revit 2027 API what's-new: false = load the add-in in its own isolated context instead of the default one; the same ContextName shares a context; unknown to older Revit). | As 2025/2026. |

- The 2027 manifest is a separate file installed under the name `BIMRadar.Mcp.addin` into the 2027 Addins folder (the wizard and `install.ps1` pick it; Revit 2022-2026 keep the plain manifest). Reason: it is not documented that
  older Revit versions ignore an unknown `ManifestSettings` element, and a manifest that fails to parse would take the whole add-in down. Going back to the shared context is a one-file swap.
- Isolation is a belt-and-braces measure: we load our own Roslyn in its own context on every .NET 8+ year anyway. The 2027 manifest setting additionally isolates `BIMRadar.Mcp.Revit.dll` itself.
  **Not proven live** (needs Revit 2027): that RevitAPI / RevitAPIUI / AdWindows resolve normally from the isolated context (they should: Revit's own assemblies are public), and the ribbon icons / pyRevit route still work.
- If another add-in has already loaded a different `System.Collections.Immutable` on Revit 2022-2024 and the Revit.exe.config redirects it, Roslyn may fail to load. The tool then returns the load error with a pointer to this file;
  nothing else in the add-in is affected (Roslyn is only touched when run_code is used).
- The script's base class is `ScriptBase` in `BIMRadar.Mcp.Revit.dll`. If two copies of that DLL are loaded (add-in route and pyRevit route both loaded, which the single-instance mutex prevents from both
  *starting*), the type check at load fails with a clear message instead of an invalid cast.

## Time limit and the plan for routines

`run_code` runs on Revit's API thread under the dispatcher's 30 s request timeout. The first compile after Revit starts takes a few seconds (the warm-up hides most of it); cache hits take milliseconds.
A script cannot be aborted on the API thread: if it runs past 30 s the AI gets a `Timeout` error while Revit keeps working until the script returns, and the result can no longer be delivered. The tool text tells the AI to keep scripts short and to split large models over several calls; results over 15 s carry a warning.
Routines (T9/T10) do not have this limit: they are started from the ribbon on the API thread with no pipe request in between, will use the same `ScriptEngine.Compile/Run`, and are to run inside a progress dialog with cooperative cancellation (a `CancellationToken` on `ScriptBase` is the planned addition) and, for long jobs, an Idling-based chunked runner.

## Packaging

- `dist\R<yy>\` now holds: R22-R24 12 DLLs (14.2 MB: `BIMRadar.Mcp.Revit.dll` 0.4, `BIMRadar.Mcp.Roslyn.dll` 0.01, `Microsoft.CodeAnalysis.dll` 4.5, `Microsoft.CodeAnalysis.CSharp.dll` 7.6, plus netstandard support libraries System.Text.Encoding.CodePages 0.7, System.Reflection.Metadata 0.5, System.Collections.Immutable 0.2, System.Memory, System.Numerics.Vectors, ...);
  R25-R27 4 DLLs (9.4 MB: the same four, Roslyn 2.8 + 6.2, because .NET 8/10 already provide the support libraries). Resource satellites are dropped (`SatelliteResourceLanguages=en`).
- `scripts/package.ps1` copies every DLL of the year into `addin\R<yy>\` and pyRevit `bin\R<yy>\` and fails the build when one of the four required files is missing; the Setup wizard installs `addin\R<yy>\*.dll`; `install.ps1` copies `*.dll`.
  CI's installer smoke test checks that the Roslyn files are installed and removed again and that only 2027 gets the isolation manifest.
- No change to the pyRevit loader: it loads `bin\R<yy>\BIMRadar.Mcp.Revit.dll`; Roslyn is found beside it by `RoslynHost`.

## Cross-cutting files touched (ticket scope note)

New project `src/BIMRadar.Mcp.Roslyn` and its line in `BIMRadar.Mcp.sln`; `BIMRadar.Mcp.Revit.csproj` (build-only ProjectReference); `Tools/ToolRegistry.cs` (registration + warm-up);
`Safety/SafetyService.cs` (an `Audit` helper for calls that do not go through the runner); `Shared/Permissions.cs` (tool text for run_code); packaging (`package.ps1`, `install.ps1`, installer `.iss`, `test-installer.ps1`, `build.yml`); a second manifest (`deploy/addin/BIMRadar.Mcp.R27.addin`).
