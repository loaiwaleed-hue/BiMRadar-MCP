using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BIMRadar.Mcp.Revit.Commands
{
    /// <summary>
    /// Status button (both routes). Reads only: shows host state and raises the ping ExternalEvent.
    /// It never opens a transaction and never touches the model.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class StatusCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Host.RaisePing("status button");
            var dialog = new TaskDialog("BIMRadar MCP - Status");
            dialog.MainInstruction = "BIMRadar MCP (T1 spike)";
            dialog.MainContent = Host.Status();
            dialog.Show();
            return Result.Succeeded;
        }
    }
}
