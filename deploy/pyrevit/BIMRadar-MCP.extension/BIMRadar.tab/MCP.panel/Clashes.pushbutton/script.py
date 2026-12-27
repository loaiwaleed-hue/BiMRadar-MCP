# -*- coding: utf-8 -*-
# Clashes button (pyRevit route). Opens the same panel as the add-in's button, as a window; all logic is in the DLL.
import bimradar_loader
from Autodesk.Revit.UI import TaskDialog

try:
    bimradar_loader.toggle_clashes(__revit__)
except Exception as ex:
    TaskDialog.Show("BIMRadar Clashes", "Could not open Clashes: %r" % (ex,))
