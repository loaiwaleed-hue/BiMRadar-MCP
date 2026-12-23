# N1e decisions: installer support for Navisworks (#46)

## One implementation each
- **Detection:** `scripts/navisworks-detect.ps1`, used by the Setup wizard, `install.ps1` and `install-navisworks.ps1`.
- **Install and bind:** `BIMRadar.Mcp.Server.exe --install-navisworks --source <bundle> --target <bundle> --year <yyyy>=<folder> ...`
  (`NavisworksBundle.cs`, unit tested). It copies the chosen years, keeps only their components in `PackageContents.xml`,
  removes the "from the internet" file mark, and binds each DLL with the existing `NavisworksRetarget` code. All three
  installers call it. The result is built in `BIMRadar.Mcp.bundle.new` and swapped in at the end.

## Detection (guesses, to verify on a real PC)
A year counts as found only when a folder with `Roamer.exe` is known for it. Sources, in order:
1. `HKLM\SOFTWARE\Autodesk\Navisworks Manage` / `Navisworks Simulate`, subkeys named like `<year-2003>.*` or containing the year, values `InstallDir`, `InstallLocation` or `Path`. **Key and value names to verify.**
2. Uninstall entries whose DisplayName starts with `Autodesk Navisworks Manage <year>` / `Simulate <year>`, value `InstallLocation`. **To verify.**
3. `C:\Program Files\Autodesk\Navisworks Manage <year>\Roamer.exe` (or Simulate).

Manage and Simulate of one year share one task and one component; the plugin is bound to the Manage folder's API when both exist
(assumed to be the same version, to verify).

## Behaviour
- One Setup task per year (`nw2022` ... `nw2027`); years not found are greyed out, like Revit years.
- A year that cannot be bound (no readable `Autodesk.Navisworks.Api.dll`) is left out and reported: finish page and `install.log` (wizard), exit code 4 (`install.ps1`). If every year fails, an existing bundle is left as it is.
- Unticking every Navisworks year on a re-run leaves an existing bundle (same as unticked Revit years). The bundle is otherwise rebuilt with exactly the selected years.
- Uninstall always removes `%APPDATA%\Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle`, also one installed by hand with `install-navisworks.ps1`.
- A running `Roamer.exe` blocks Setup, uninstall and `install.ps1`, whether or not a Navisworks task is selected; nothing is force-closed (T11b).
- The release bundle is also kept in `%LOCALAPPDATA%\BIMRadar\Mcp\navisworks` as the source the server exe copies from.

## Testing
Unit tests cover the bundle command with generated stand-in assemblies. The CI smoke test builds a stand-in `Autodesk.Navisworks.Api.dll`
(our stubs, with version 22.5.1.0) beside an empty `Roamer.exe`, and checks install, binding, repair, the running-app block and uninstall.
Not covered without a real Navisworks: detection through the registry, the wizard page, and the plugin loading.
