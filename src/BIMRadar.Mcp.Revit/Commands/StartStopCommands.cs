using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BIMRadar.Mcp.Revit.Commands
{
    internal static class StatusDialog
    {
        internal static void Show(string title, string headline)
        {
            var dialog = new TaskDialog(title);
            dialog.MainInstruction = headline;
            dialog.MainContent = Host.Status();
            dialog.Show();
        }
    }

    /// <summary>Starts the MCP listener again (e.g. after Stop). No model access.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class StartCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Host.Start(commandData.Application, Host.LastRoute ?? Host.RouteAddin);
            StatusDialog.Show("BIMRadar MCP - Start", "BIMRadar MCP start requested");
            return Result.Succeeded;
        }
    }

    /// <summary>Stops the MCP listener of this loader: closes the pipe, removes the discovery file. No model access.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class StopCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Host.Stop();
            StatusDialog.Show("BIMRadar MCP - Stop", "BIMRadar MCP stopped");
            return Result.Succeeded;
        }
    }
}
