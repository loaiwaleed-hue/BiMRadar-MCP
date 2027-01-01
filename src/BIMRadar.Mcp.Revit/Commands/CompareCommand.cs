using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Compare;
using BIMRadar.Mcp.Shared.Clashes;
using BIMRadar.Mcp.Shared.Compare;

namespace BIMRadar.Mcp.Revit.Commands
{
    /// <summary>Compare button: against an older RVT or a saved snapshot, or save a snapshot for later.</summary>
    [Transaction(TransactionMode.Manual)]
    public class CompareCommand : IExternalCommand
    {
        private const string Caption = "BIMRadar Compare";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument ui = commandData.Application.ActiveUIDocument;
                if (ui == null || ui.Document.IsFamilyDocument) { TaskDialog.Show(Caption, "Open a project first."); return Result.Cancelled; }
                var ask = new TaskDialog(Caption) { MainInstruction = "What changed in this model?", CommonButtons = TaskDialogCommonButtons.Cancel };
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Compare with an older RVT file", "An earlier copy of this model. It is opened in the background and not saved.");
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Compare with a saved snapshot");
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Save a snapshot now", "So that a later day can be compared with today.");
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "Clear the compare view", "Removes the colours and the red copies.");
                switch (ask.Show())
                {
                    case TaskDialogResult.CommandLink1: WithFile(commandData.Application); break;
                    case TaskDialogResult.CommandLink2: WithSnapshot(commandData.Application); break;
                    case TaskDialogResult.CommandLink3: Save(ui.Document); break;
                    case TaskDialogResult.CommandLink4: CompareWindow.Close(); CompareView.Clear(ui.Document); break;
                    default: return Result.Cancelled;
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Logger.Error(Host.RouteAddin, "Compare: " + ex);
                TaskDialog.Show(Caption, ex.Message);
                return Result.Cancelled;
            }
        }

        private static string Folder(Document doc)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMRadar", "Mcp", "model-snapshots",
                ClashFeedStore.Hash(doc.Title));
        }

        private static void Save(Document doc)
        {
            ModelState state = ModelReader.Read(doc, null);
            Directory.CreateDirectory(Folder(doc));
            string path = Path.Combine(Folder(doc), state.Time.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + ".json");
            File.WriteAllText(path, state.ToJson(), new UTF8Encoding(false));
            TaskDialog.Show(Caption, "Snapshot of " + state.Elements.Count + " elements saved.");
        }

        private static string Pick(string filter, string folder)
        {
            var pick = new Microsoft.Win32.OpenFileDialog { Filter = filter };
            if (folder != null && Directory.Exists(folder)) { pick.InitialDirectory = folder; }
            return pick.ShowDialog() == true ? pick.FileName : null;
        }

        private static void WithSnapshot(UIApplication app)
        {
            Document doc = app.ActiveUIDocument.Document;
            if (!Directory.Exists(Folder(doc))) { TaskDialog.Show(Caption, "No snapshot of this model yet. Use 'Save a snapshot now' first."); return; }
            string path = Pick("Snapshots (*.json)|*.json", Folder(doc));
            if (path == null) { return; }
            ModelState old = ModelState.FromJson(File.ReadAllText(path, Encoding.UTF8));
            Show(app, old, null, "the snapshot of " + old.Time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture));
        }

        private static void WithFile(UIApplication app)
        {
            Document doc = app.ActiveUIDocument.Document;
            string path = Pick("Revit projects (*.rvt)|*.rvt", null);
            if (path == null) { return; }
            if (string.Equals(path, doc.PathName, StringComparison.OrdinalIgnoreCase)) { TaskDialog.Show(Caption, "That is the model that is open now. Pick an older copy."); return; }
            foreach (Document open in app.Application.Documents)
            {
                if (string.Equals(open.PathName, path, StringComparison.OrdinalIgnoreCase)) { TaskDialog.Show(Caption, "Close that file first, then try again."); return; }
            }
            BasicFileInfo info = BasicFileInfo.Extract(path);
            var options = new OpenOptions();
            if (info.IsWorkshared)
            {
                // Never touches the central model.
                options.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;
                options.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));
            }
            Document older = app.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(path), options);
            try { Show(app, ModelReader.Read(older, null), older, Path.GetFileName(path)); }
            finally { older.Close(false); }
        }

        private static void Show(UIApplication app, ModelState old, Document older, string against)
        {
            UIDocument ui = app.ActiveUIDocument;
            var ids = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            List<ElementChange> changes = ModelDiff.Compare(old, ModelReader.Read(ui.Document, ids));
            CompareWindow.Close();
            if (changes.Count == 0) { TaskDialog.Show(Caption, "No element was added, changed or deleted since " + against + "."); return; }
            bool ghosts = changes.Any(c => c.Kind == ChangeKind.Deleted);
            if (ghosts && ui.Document.IsWorkshared)
            {
                ghosts = TaskDialog.Show(Caption, "To show deleted elements, temporary red copies are placed in this shared model. "
                    + "They are removed before a sync, and by 'Clear the compare view'.\n\nPlace them?",
                    TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, TaskDialogResult.No) == TaskDialogResult.Yes;
            }
            Dictionary<string, ElementId> shown = CompareView.Make(ui, changes, ids, older, ghosts);
            CompareWindow.Show(app, against, changes, shown);
        }
    }
}
