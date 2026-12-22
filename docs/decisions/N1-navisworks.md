# N1 decisions: Navisworks plugin (#41, #42)

## Compiling without Navisworks

CI has no Navisworks, and the plugin must derive from real Autodesk base classes (`EventWatcherPlugin`, `AddInPlugin`), so it needs compile-time references.

**Chosen: our own reference stubs, then re-target the reference.**

1. `src/Navisworks.Api.Stubs` declares only the types and members we call, with empty bodies, under the assembly name `Autodesk.Navisworks.Api`. It is written by us from the public API descriptions (names and signatures needed to interoperate); no Autodesk binary, code or documentation text is copied into the repository. It is never shipped (`Private=false`, and `scripts/build-navisworks.ps1` fails if an `Autodesk.*` file is in the bundle).
2. Autodesk's assembly is strong named, so the plugin's reference must carry Autodesk's public key token and the right version, or .NET Framework will not bind it. We cannot sign a stub with Autodesk's key. The stubs are *public-signed* with a throwaway public key (`stub-public.snk`, public half only), which gives the reference an 8-byte token slot.
3. `BIMRadar.Mcp.Server.exe --retarget-navisworks <plugin.dll> ...` overwrites that slot with Autodesk's token (`d85e58fa5af9b484`) and sets the version, in place. CI writes `<major>.0.0.0` (19 = 2022 ... 24 = 2027); `deploy/navisworks/install-navisworks.ps1` rewrites it to the exact version and token read from the installed `Autodesk.Navisworks.Api.dll`.

The only thing changed is a reference inside **our own, unsigned** DLL. Autodesk's files are not modified, copied or redistributed, and no signature check is defeated: nothing claims to be signed by Autodesk. (This is an engineering view, not legal advice.)

Rejected:
- Unsigned stubs: the reference cannot bind to a strong-named assembly, and an `AssemblyResolve` handler cannot help, because the base types are needed before any of our code runs.
- Late binding only: the plugin classes must still derive from the real base types at compile time.
- A third-party package redistributing Autodesk's reference assemblies: the redistribution rights are unclear.

**Risks**
- A stub signature that differs from the real one fails only at run time (`MissingMethodException` / `TypeLoadException`). CI cannot catch it. See `docs/verification/N1a.md`.
- If the installed assembly version is not `<major>.0.0.0` and the bundle was copied by hand without the install script, the plugin will not load. Run the script.
- A Navisworks update that changes the assembly version needs the script run again.
- Fallback if this fails live: build on a PC with Navisworks, replacing the stub `ProjectReference` by a `Reference` to the installed DLL. The source does not change.
- Enum values are compiled into callers. The only one used is `AddInLocation.AddIn` (assumed 1). `Units` is only turned into text.

## Plugin shape

- One net48 build per year (`-p:NavisworksYear=`), output `dist/Nw<yy>/`; kept out of the Revit solution.
- `EventWatcherPlugin` starts the listener at load. Start, Stop and Status are three `AddInPlugin` commands (Tool Add-ins tab). No custom ribbon tab: it needs extra XAML and localisation files and adds risk for no function.
- Pipe `BIMRadarMcp-nw-<pid>`, mutex `Local\BIMRadarMcp-nw-<pid>`. The pipe server and ACL sources are the Revit ones, compiled into both.
- Main thread: a hidden WinForms control created at load; `BeginInvoke` drains the shared `SerialQueue` (30 s timeout, abandoned requests never run). Posted messages are also delivered while modal dialogs pump messages (unlike Revit's external events), so work is refused as busy while the main window is disabled, and a drain never nests.
- Writes: `WriteRunner` on one `Document` transaction = one undo step, named `BIMRadar: <action> #<n>`. Navisworks transactions cannot be aborted, so a failure commits and then calls `Rollback()`, only when the top of the undo list is our unique name; otherwise the result says the rollback could not be confirmed. No write tool exists yet.
- `isManage` = `Autodesk.Navisworks.Clash.dll` loads from the API's folder.

## Sessions: one Revit and one Navisworks at once

- Discovery files gain `app` (`revit` | `navisworks`) and `appYear`. A file without `app` is Revit; Revit files keep `revitYear`.
- The server keeps one attachment per application. `attach_session(pid)` attaches by the session's application and leaves the other one alone. Without `pid`: the only Revit session and the only Navisworks session are attached; with only Navisworks running, it is attached.
- Revit tools behave as before (listed directly, `list_revit_tools`, `call_revit_tool`). Navisworks tools are reached **only** through `list_navisworks_tools` / `call_navisworks_tool`, so names can never collide with Revit tools.
- Known limit: a server older than this change reads a Navisworks session file as a Revit session. Update the server together with the plugin.

## Not in N1a

Installer support (N1e); until then, `navisworks/install-navisworks.ps1` from the release zip.
