# -*- coding: utf-8 -*-
# Status button (pyRevit route). Uses the Host that startup.py already loaded and started; if the DLL is
# not loaded yet it loads bin/R<yy>/ itself the same way (shared helper), and then reports "(not started)".
import bimradar_loader
from Autodesk.Revit.UI import TaskDialog

dialog = TaskDialog("BIMRadar MCP - Status")
dialog.MainInstruction = "BIMRadar MCP (T1 spike)"
try:
    host = bimradar_loader.load_host(__revit__.Application)
    host.RaisePing("status button (pyRevit)")
    dialog.MainContent = host.Status()
except Exception as ex:
    dialog.MainContent = "Could not load the BIMRadar MCP DLL: %r" % (ex,)
dialog.Show()
