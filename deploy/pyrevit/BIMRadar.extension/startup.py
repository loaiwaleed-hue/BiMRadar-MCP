# -*- coding: utf-8 -*-
"""BIMRadar MCP - pyRevit route (T1 spike).

Thin wrapper only: picks the core DLL that matches the running Revit year, loads it and calls
BIMRadar.Mcp.Host.Start(__revit__, "pyRevit"). All logic lives in the DLL.

Expected layout next to this file:
    bin/R22/BIMRadar.Mcp.Revit.dll   (one folder per Revit year you use: R22 ... R27)
"""
import os
import sys
import clr

DLL_NAME = "BIMRadar.Mcp.Revit.dll"
ROUTE = "pyRevit"


def _log_fallback(text):
    # Only used when the DLL itself could not be loaded, so Host's own logger is unavailable.
    try:
        base = os.path.join(os.environ.get("LOCALAPPDATA", ""), "BIMRadar", "Mcp", "logs")
        if not os.path.isdir(base):
            os.makedirs(base)
        import datetime
        name = "startup-py-" + datetime.datetime.now().strftime("%Y%m%d") + ".log"
        with open(os.path.join(base, name), "a") as f:
            f.write(datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S") + " " + text + "\n")
    except Exception:
        pass


def _load_dll(path):
    # IronPython (pyRevit 4.x / IronPython engine) has AddReferenceToFileAndPath;
    # CPython/pythonnet engines only have AddReference with a full path.
    if hasattr(clr, "AddReferenceToFileAndPath"):
        clr.AddReferenceToFileAndPath(path)
    else:
        clr.AddReference(path)


def _start():
    year = str(__revit__.Application.VersionNumber)  # e.g. "2022"
    folder = "R" + year[-2:]
    dll = os.path.join(os.path.dirname(os.path.abspath(__file__)), "bin", folder, DLL_NAME)
    if not os.path.isfile(dll):
        _log_fallback("pyRevit startup: DLL not found for Revit %s: %s" % (year, dll))
        print("BIMRadar MCP: DLL not found for Revit %s: %s" % (year, dll))
        return
    _load_dll(dll)
    from BIMRadar.Mcp.Revit import Host
    Host.Start(__revit__, ROUTE)


try:
    _start()
except Exception as ex:  # never break pyRevit startup
    _log_fallback("pyRevit startup failed: %r" % (ex,))
    print("BIMRadar MCP startup failed: %r" % (ex,))
