using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.ClashUi;

namespace BIMRadar.Mcp.Revit.Commands
{
    /// <summary>Clashes button. Shows or hides the panel; the model is only touched when the user clicks a card.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ClashesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            ClashesPanel.Toggle(commandData.Application);
            return Result.Succeeded;
        }
    }
}
