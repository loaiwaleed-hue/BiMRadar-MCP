# -*- coding: utf-8 -*-
# Stop button (pyRevit route): stops this loader's listener (pipe, discovery file, mutex).
import bimradar_loader
from Autodesk.Revit.UI import TaskDialog

dialog = TaskDialog("BIMRadar MCP - Stop")
dialog.MainInstruction = "BIMRadar MCP stopped"
try:
    host = bimradar_loader.load_host(__revit__.Application)
    host.Stop()
    dialog.MainContent = host.Status()
except Exception as ex:
    dialog.MainContent = "Could not stop BIMRadar MCP: %r" % (ex,)
dialog.Show()
