# D4 — Dual delivery: .addin + pyRevit (Prototype) — #5

**Design (proposed):**
- Core DLL exposes `BIMRadar.Mcp.Host.Start(UIControlledApplication | UIApplication)`, `Stop()`,
  `Status()`.
- **Standalone:** `BIMRadar.Mcp.addin` → `App : IExternalApplication` → `Host.Start(...)` in
  `OnStartup`, adds the BIMRadar tab buttons.
- **pyRevit:** extension `BIMRadar-MCP.extension` with `startup.py` that loads the matching
  `R<year>` DLL (`clr.AddReferenceToFileAndPath`) and calls `Host.Start(__revit__)`. Buttons are
  pyRevit *invoke* bundles calling `IExternalCommand` classes in the same DLL (Start / Stop /
  Status / Routines).
- **No duplicate listener:** `Host.Start` takes a named mutex `Local\BIMRadarMcp-<pid>`. Two copies
  of the DLL (loaded from different folders) still share that OS mutex, so the second loader sees
  it taken, logs "already running", and only adds its buttons if the tab doesn't already have them.

**Needs a real Revit to prove (can't run here):** that `ExternalEvent.Create` succeeds when called
from pyRevit's `startup.py` in 2022/2024/2025/2027, and that the net8 DLL loads under pyRevit's
.NET 8/10 engines. → first implementation ticket is a small spike that verifies exactly this on your
machine before building on it.
