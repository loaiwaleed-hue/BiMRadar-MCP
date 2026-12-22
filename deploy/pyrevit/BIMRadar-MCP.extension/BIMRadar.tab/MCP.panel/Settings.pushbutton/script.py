# -*- coding: utf-8 -*-
# Settings button (pyRevit route). Opens the same window as the add-in's button; all logic is in the DLL.
import bimradar_loader
from Autodesk.Revit.UI import TaskDialog

try:
    bimradar_loader.open_settings(__revit__)
except Exception as ex:
    TaskDialog.Show("BIMRadar MCP Settings", "Could not open Settings: %r" % (ex,))
