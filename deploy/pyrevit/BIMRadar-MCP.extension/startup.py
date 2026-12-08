# -*- coding: utf-8 -*-
"""BIMRadar MCP - pyRevit route (T1 spike).

Thin wrapper only: loads the core DLL matching the running Revit year (bin/R<yy>/, see lib/bimradar_loader.py)
and calls BIMRadar.Mcp.Host.Start(__revit__, "pyRevit"). All logic lives in the DLL.
"""
import bimradar_loader

ROUTE = "pyRevit"

try:
    host = bimradar_loader.load_host(__revit__.Application)
    host.Start(__revit__, ROUTE)
except Exception as ex:  # never break pyRevit startup
    bimradar_loader.log_fallback("pyRevit startup failed: %r" % (ex,))
    print("BIMRadar MCP startup failed: %r" % (ex,))
