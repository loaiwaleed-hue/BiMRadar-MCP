using Autodesk.Revit.UI;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Safety
{
    /// <summary>Confirmation before an irreversible action. Runs on Revit's API thread (the dispatcher thread).</summary>
    internal sealed class RevitConfirm : IConfirm
    {
        public bool Confirm(string title, string message)
        {
            var dialog = new TaskDialog(title);
            dialog.MainInstruction = "An AI request wants to run an action that cannot be undone.";
            dialog.MainContent = message;
            dialog.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            dialog.DefaultButton = TaskDialogResult.No;
            return dialog.Show() == TaskDialogResult.Yes;
        }
    }
}
