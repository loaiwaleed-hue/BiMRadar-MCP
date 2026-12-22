using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.SettingsUi;

namespace BIMRadar.Mcp.Revit.Commands
{
    /// <summary>Settings button. Opens the permission switches; it writes settings.json only and never touches the model.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class SettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            SettingsWindow.Open(commandData.Application);
            return Result.Succeeded;
        }
    }
}
