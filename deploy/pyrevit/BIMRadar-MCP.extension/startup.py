# -*- coding: utf-8 -*-
"""BIMRadar MCP - pyRevit route (T1 spike).

Thin wrapper only: loads the core DLL matching the running Revit year (bin/R<yy>/, see lib/bimradar_loader.py)
and calls BIMRadar.Mcp.Host.Start(__revit__, "pyRevit"). All logic lives in the DLL.

T10: it then asks the same DLL to add the ONE "Routines" dropdown to the BIMRadar / MCP panel
(RoutinesRibbon.AttachPyRevit). The dropdown does not need the listener, and is not added when the
add-in route owns the Revit session (it shows its own), so only one Routines button ever exists.
"""
import bimradar_loader

ROUTE = "pyRevit"

try:
    host = bimradar_loader.load_host(__revit__.Application)
    host.Start(__revit__, ROUTE)
except Exception as ex:  # never break pyRevit startup
    bimradar_loader.log_fallback("pyRevit startup failed: %r" % (ex,))
    print("BIMRadar MCP startup failed: %r" % (ex,))

# Routines dropdown: independent of the listener, so it is attempted even when Start failed or the listener is stopped later.
try:
    bimradar_loader.attach_routines(__revit__)
except Exception as ex:  # never break pyRevit startup
    bimradar_loader.log_fallback("pyRevit Routines dropdown failed: %r" % (ex,))
    print("BIMRadar Routines dropdown failed: %r" % (ex,))
