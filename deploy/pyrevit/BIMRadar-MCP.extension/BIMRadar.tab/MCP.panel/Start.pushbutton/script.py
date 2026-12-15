# -*- coding: utf-8 -*-
# Start button (pyRevit route): (re)starts the listener through the already loaded core DLL.
import bimradar_loader
from Autodesk.Revit.UI import TaskDialog

dialog = TaskDialog("BIMRadar MCP - Start")
dialog.MainInstruction = "BIMRadar MCP start requested"
try:
    host = bimradar_loader.load_host(__revit__.Application)
    host.Start(__revit__, "pyRevit")
    dialog.MainContent = host.Status()
except Exception as ex:
    dialog.MainContent = "Could not start BIMRadar MCP: %r" % (ex,)
dialog.Show()
