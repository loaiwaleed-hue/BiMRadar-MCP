# -*- coding: utf-8 -*-
"""Shared loader for the BIMRadar MCP pyRevit route (used by startup.py and the Status button).

Loads bin/R<yy>/BIMRadar.Mcp.Revit.dll for the running Revit year and returns the Host class.
Loading the same DLL path twice in one process is harmless, so every caller ends up with the SAME
Host (and the same static state) that startup.py started.
"""
import os
import clr

DLL_NAME = "BIMRadar.Mcp.Revit.dll"
_EXT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # BIMRadar-MCP.extension


def log_fallback(text):
    """Used only when the DLL itself could not be loaded, so Host's own logger is unavailable."""
    try:
        import datetime
        base = os.path.join(os.environ.get("LOCALAPPDATA", ""), "BIMRadar", "Mcp", "logs")
        if not os.path.isdir(base):
            os.makedirs(base)
        name = "startup-py-" + datetime.datetime.now().strftime("%Y%m%d") + ".log"
        with open(os.path.join(base, name), "a") as f:
            f.write(datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S") + " " + text + "\n")
    except Exception:
        pass


def dll_path(revit_app):
    year = str(revit_app.VersionNumber)  # e.g. "2022"
    return os.path.join(_EXT_ROOT, "bin", "R" + year[-2:], DLL_NAME)


def load_host(revit_app):
    """Load the matching DLL (if not loaded yet) and return the Host class. Raises if the DLL is missing."""
    dll = dll_path(revit_app)
    if not os.path.isfile(dll):
        raise IOError("DLL not found for Revit %s: %s" % (revit_app.VersionNumber, dll))
    # IronPython has AddReferenceToFileAndPath; CPython/pythonnet engines only AddReference with a full path.
    if hasattr(clr, "AddReferenceToFileAndPath"):
        clr.AddReferenceToFileAndPath(dll)
    else:
        clr.AddReference(dll)
    from BIMRadar.Mcp.Revit import Host
    return Host


def attach_routines(uiapp):
    """Ask the core DLL to add the Routines dropdown to the BIMRadar / MCP panel (pyRevit route).

    Single implementation: the DLL does everything (layout, rows, clicks, Manage window); this is only the call.
    Safe to call again after a pyRevit Reload: the DLL adds the dropdown again if pyRevit's rebuild removed it.
    """
    load_host(uiapp.Application)  # makes sure the DLL is loaded (same assembly as startup.py's Host)
    from BIMRadar.Mcp.Revit.Ribbon import RoutinesRibbon
    RoutinesRibbon.AttachPyRevit(uiapp)


def open_settings(uiapp):
    """Ask the core DLL to show the Settings window (permission switches, team routines folder)."""
    load_host(uiapp.Application)  # makes sure the DLL is loaded
    from BIMRadar.Mcp.Revit.SettingsUi import SettingsWindow
    SettingsWindow.Open(uiapp)


def toggle_clashes(uiapp):
    """Ask the core DLL to show or hide the Clashes panel."""
    load_host(uiapp.Application)  # makes sure the DLL is loaded
    from BIMRadar.Mcp.Revit.ClashUi import ClashesPanel
    ClashesPanel.Toggle(uiapp)
