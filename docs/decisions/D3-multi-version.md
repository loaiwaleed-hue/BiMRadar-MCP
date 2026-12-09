# D3 — One codebase for Revit 2022–2027 (Research) — #4

| Revit | Add-in target | Notes |
|---|---|---|
| 2022, 2023, 2024 | `net48` | .NET Framework 4.8 |
| 2025, 2026 | `net8.0-windows` | Autodesk is moving 2025/2026 to the .NET 10 runtime mid-life (2026.5); a net8 build keeps loading on it — test both |
| 2027 | `net10.0-windows` | Revit 2027 runs on .NET 10; also adds optional add-in dependency isolation in the manifest |

- One SDK-style project, build configurations `R22`…`R27`, each setting `RevitVersion` and the
  target framework; Revit API referenced via the `Nice3point.Revit.Api.*` NuGet packages
  (`Version="$(RevitVersion).*"`, compile-time only, not shipped).
- Version-specific API differences behind `#if R25_OR_GREATER`-style symbols defined per config
  (e.g. `ElementId` int vs long, `ForgeTypeId` units).
- **JSON inside Revit (amended in T2, #11):** no Newtonsoft and no System.Text.Json inside Revit. The
  wire format and discovery file are read and written by a small in-repo JSON reader/writer in
  `src/Shared/Json.cs`, compiled into the Revit DLL and the server from the same source. Why this changes the
  earlier plan (reuse the Newtonsoft that Revit ships): the Newtonsoft version Revit loads differs between years
  and can be replaced by other add-ins, so referencing it ties us to whatever happens to be loaded first;
  `System.Text.Json` is not in .NET Framework 4.8 (Revit 2022-2024) without shipping extra DLLs, which is the
  clash we wanted to avoid. Our messages are tiny (objects, arrays, strings, numbers), so ~300 lines of owned code
  is cheaper than a version-matrix risk, is identical on net48/net8/net10, and is unit-tested
  (`tests/BIMRadar.Mcp.Shared.Tests`). The server may use a normal JSON library on its side; only the contract
  (`src/Shared`) must stay dependency-free.
- Output: `dist/R22/…/R27/` each with the core DLL; server exe is shared.
