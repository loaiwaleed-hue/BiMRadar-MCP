# N1e verification: installer support for Navisworks

No Navisworks API member is used: detection reads files and the registry, and binding edits our own DLLs. There is no per-year API table.

| What | How it was checked | Writes / reads |
|---|---|---|
| `--install-navisworks` (chosen years only, manifest filtered, binding, failed year, old bundle replaced or kept) | unit test with generated stand-in assemblies (`NavisworksBundleTests.cs`) | writes (files) |
| `navisworks-detect.ps1`, `install.ps1`, `install-navisworks.ps1`, the Setup script | not run before CI (no PowerShell or Inno Setup on the build machine) | - |
| Setup and `install.ps1`: install, binding, repair, running-Navisworks block, uninstall | CI smoke test with a fake Navisworks 2025 | writes (files) |
| Registry detection, wizard page, plugin loading in Navisworks | not verified; `docs/testing/T11-checklist.md` section 11 | - |
