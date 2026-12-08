# -*- coding: utf-8 -*-
# Fallback Status button: calls the already loaded core DLL (loaded by startup.py).
from BIMRadar.Mcp.Revit import Host
from Autodesk.Revit.UI import TaskDialog

Host.RaisePing("status button (pushbutton fallback)")
dialog = TaskDialog("BIMRadar MCP - Status")
dialog.MainInstruction = "BIMRadar MCP (T1 spike)"
dialog.MainContent = Host.Status()
dialog.Show()
