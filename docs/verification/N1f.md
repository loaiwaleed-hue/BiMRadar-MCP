# N1f verification: the BIMRadar ribbon tab in Navisworks (#55)

The buttons only start, stop and report the listener: **no model reads or writes**. Nothing here has been run in Navisworks.

Type-checked locally: stubs, both plugins and Shared as separate assemblies on net8.0 with C# 7.3 and a temporary
WinForms stand-in outside the repository. Unit tests (Shared, Server) pass, including the subfolder copy of
`--install-navisworks`. Needs CI: the net48 build per year, re-targeting, the bundle and package checks, the installer
smoke test (PowerShell is not available locally, so the script changes have not been run).
Not proven: anything about the Navisworks API, the XAML or the file lookup. Live checks: `docs/testing/N1a-checklist.md`.

## API and format check

No web check was made: **every row is from general knowledge and is to verify.** Confidence says how sure we are.
Namespace `Autodesk.Navisworks.Api.Plugins` unless stated.

| Member / fact | Confidence | If wrong |
|---|---|---|
| `CommandHandlerPlugin : Plugin`, `ExecuteCommand(string, params string[])` abstract, returns int | high | ribbon plugin does not load |
| `CanExecuteCommand(string)` returns `CommandState`, **virtual** (not abstract), so it need not be overridden | medium | `TypeLoadException` for `RibbonCommands`; override it then |
| `CommandState` type (stubbed as a class; may be a struct), its constructors | low | none today: not referenced by the plugin |
| `PluginAttribute(name, developerId)`, `DisplayName` | high (the N1a plugin loaded in 2024) | plugin does not load |
| `RibbonLayoutAttribute(string)` | high | no tab |
| `RibbonTabAttribute(string id)`, `DisplayName` | high | no tab or no title |
| `RibbonTabAttribute.LoadForCanExecute` (declared, not used) | medium | none |
| `CommandAttribute(string id)`, `DisplayName`, `Icon`, `LargeIcon`, `ToolTip` | high | missing text or icon, or attribute error at load |
| `CommandAttribute.ExtendedToolTip`, `CallCanExecute` (declared, not used) | medium | none |
| XAML root `RibbonControl` with `RibbonTab`, `RibbonPanel`, `RibbonPanelSource` from `clr-namespace:Autodesk.Windows;assembly=AdWindows` | medium: layouts may instead use the WPF presentation namespace as default | tab missing or a XAML error at start |
| `NWRibbonButton` in `Autodesk.Navisworks.Gui.Roamer.AIRLook`, assembly `navisworks.gui.roamer`, years 2022-2027 | medium-high | as above, on the affected year |
| Button `Id` = command id and tab `Id` = tab attribute id bind texts and icons | high | empty or dead buttons |
| Layout file read from `<dll folder>\en-US\`, fallback for other UI languages | medium | no tab (a copy is also in the DLL folder) |
| Relative `Icon` / `LargeIcon` paths resolve against the DLL folder | medium-high | tab works with blank icons |
| `.name` file: name `BIMRadar.Mcp.name`, `$utf8` header, `<id>.<property>=value` lines | low | ignored (attributes hold the same texts); a parse error is possible |
| 2027 (redesigned UI in places) accepts the same ribbon layout | low-medium | no tab on 2027 |

## Confirmed live in 2024
Navisworks Manage 2024 (API 21.0.0.0), first live run: **confirmed live in 2024**: the BIMRadar ribbon. This covers 2024 only.
