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
- **JSON inside Revit:** use the `Newtonsoft.Json` that Revit already ships (reference, do not copy
  into output) to avoid DLL-version clashes with other add-ins; net48 has no System.Text.Json.
- Output: `dist/R22/…/R27/` each with the core DLL; server exe is shared.
