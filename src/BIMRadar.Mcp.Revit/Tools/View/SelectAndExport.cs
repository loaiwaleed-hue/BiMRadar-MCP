using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.ViewTools
{
    /// <summary>
    /// Sets Revit's UI selection. It changes only what is selected on screen (no model change, no transaction, nothing to undo),
    /// so it is a read-level tool (see docs/decisions/T5-view-state.md).
    /// </summary>
    internal sealed class SelectElements : ReadTool
    {
        internal const int MaxElements = 2000;

        public override string Name { get { return "select_elements"; } }

        public override string Description
        {
            get
            {
                return "Selects elements in Revit's UI so the user sees them highlighted. Elements are given by ID only (ElementId integers or UniqueId strings), at most " + MaxElements + ". "
                     + "mode: replace (default, the selection becomes exactly these elements), add (keep the current selection and add these) or remove (take these out of the current selection). "
                     + "IDs that do not exist, and types, are skipped and listed in 'missing'; if none exist the selection is left unchanged and an error is returned. "
                     + "zoom (default false) also shows them: Revit zooms to the selection and may switch to another view that shows it (not with mode remove). "
                     + "Changes only the on-screen selection and view, never the model. Example: {\"elements\":[12345,12346]}.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = new List<object> { "elements" };
            return new Dictionary<string, object>
            {
                { "elements", Schema.IdList("Element IDs: ElementId integers or UniqueId strings.", MaxElements) },
                { "mode", new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object> { "replace", "add", "remove" } }, { "default", "replace" },
                        { "description", "replace (default), add or remove." }
                    }
                },
                { "zoom", Schema.Bool("Also zoom to the selected elements.", false) }
            };
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            List<IdRef> refs = IdRef.ParseList(Arg.Get(args, "elements"), MaxElements);
            string mode = Arg.Text(args, "mode", false) ?? "replace";
            mode = mode.ToLowerInvariant();
            if (mode != "replace" && mode != "add" && mode != "remove")
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'mode' must be replace, add or remove.");
            }

            var found = new List<ElementId>();
            var missing = new List<object>();
            foreach (IdRef r in refs)
            {
                Element e = ElementResolver.Find(doc, r);
                if (e == null || e is ElementType) { missing.Add(r.IsUnique ? (object)r.UniqueId : r.ElementId); }
                else { found.Add(e.Id); }
            }
            if (found.Count == 0)
            {
                throw new ToolException(ErrorCodes.ToolFailed, "None of the " + refs.Count + " element(s) exist in the active document, so the selection was left unchanged.");
            }

            var selection = app.ActiveUIDocument.Selection;
            var target = new List<ElementId>();
            if (mode == "replace") { target.AddRange(found); }
            else
            {
                var current = new List<ElementId>(selection.GetElementIds());
                if (mode == "add")
                {
                    target.AddRange(current);
                    var have = new HashSet<long>(current.Select(id => Ids.Of(id)));
                    foreach (ElementId id in found) { if (have.Add(Ids.Of(id))) { target.Add(id); } }
                }
                else
                {
                    var drop = new HashSet<long>(found.Select(id => Ids.Of(id)));
                    foreach (ElementId id in current) { if (!drop.Contains(Ids.Of(id))) { target.Add(id); } }
                }
            }
            selection.SetElementIds(target);

            var result = new Dictionary<string, object>();
            if (Arg.Flag(args, "zoom", false) && mode != "remove" && target.Count > 0)
            {
                // The selection stands even when Revit cannot show it.
                try { app.ActiveUIDocument.ShowElements(target); result["zoomed"] = true; }
                catch (Exception) { result["zoomed"] = false; }
            }
            result["mode"] = mode;
            result["requested"] = refs.Count;
            result["matched"] = found.Count;
            result["selectedNow"] = target.Count;
            result["missing"] = missing;
            return result;
        }
    }

    /// <summary>Saves a view as a PNG in the temp folder and returns the path. Never overwrites a file; never changes the model.</summary>
    internal sealed class ExportViewImage : ReadTool
    {
        internal const int DefaultPixelSize = 1600;
        internal const int MinPixelSize = 200;
        internal const int MaxPixelSize = 4096;

        public override string Name { get { return "export_view_image"; } }

        public override string Description
        {
            get
            {
                return "Saves a view as a PNG image and returns its file path (a screenshot the AI can look at). view_id is optional (default: the active view). "
                     + "pixel_size is the longer side in pixels (default " + DefaultPixelSize + ", " + MinPixelSize + " to " + MaxPixelSize + "). "
                     + "The file goes to %TEMP%\\BIMRadar\\Mcp\\images\\<timestamp>.png; an existing file is never overwritten and old images are not deleted. "
                     + "It shows the view as it is now, including colour overrides and temporary isolate. Sheets can be exported; schedules and view templates cannot. Does not change the model.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "view_id", Schema.IdValue("View to export (default: the active view).") },
                { "pixel_size", Schema.Int("Longer side of the image in pixels.", MinPixelSize, MaxPixelSize, DefaultPixelSize) }
            };
        }

        internal static string ImageDirectory()
        {
            return Path.Combine(Path.GetTempPath(), "BIMRadar", "Mcp", "images");
        }

        /// <summary>A base name (timestamp, with -2, -3 ... when taken) for which no file or folder starting with it exists yet.</summary>
        internal static string FreeBaseName(string dir, DateTime now)
        {
            string stamp = now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
            string candidate = stamp;
            for (int n = 2; Directory.GetFileSystemEntries(dir, candidate + "*").Length > 0; n++)
            {
                candidate = stamp + "-" + n;
            }
            return candidate;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            int pixels = Arg.WholeNumber(args, "pixel_size", DefaultPixelSize, MinPixelSize, MaxPixelSize);
            View view = ViewTarget.Resolve(doc, args);
            if (view.IsTemplate) { throw new RpcException(ErrorCodes.InvalidParams, "View '" + view.Name + "' is a view template and cannot be exported as an image."); }
            if (view is ViewSchedule) { throw new RpcException(ErrorCodes.InvalidParams, "View '" + view.Name + "' is a schedule; images can be made of plans, sections, elevations, 3D views, drafting views and sheets."); }

            string dir = ImageDirectory();
            Directory.CreateDirectory(dir);
            string baseName = FreeBaseName(dir, DateTime.Now);

            View active = doc.ActiveView;
            bool isActive = active != null && Ids.Of(active.Id) == Ids.Of(view.Id);

            var options = new ImageExportOptions();
            options.FilePath = Path.Combine(dir, baseName);
            options.ExportRange = isActive ? ExportRange.CurrentView : ExportRange.SetOfViews;
            if (!isActive) { options.SetViewsAndSheets(new List<ElementId> { view.Id }); }
            options.HLRandWFViewsFileType = ImageFileType.PNG;
            options.ShadowViewsFileType = ImageFileType.PNG;
            options.ImageResolution = ImageResolution.DPI_150;
            options.ZoomType = ZoomFitType.FitToPage;
            options.PixelSize = pixels;

            // ExportImage reads the document and writes a file; it is called with no transaction open and changes nothing in the model.
            doc.ExportImage(options);

            // Revit may add the view name to the file name. Settle on <base>.png without overwriting anything.
            string wanted = Path.Combine(dir, baseName + ".png");
            string produced = File.Exists(wanted)
                ? wanted
                : Directory.GetFiles(dir, baseName + "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (produced == null)
            {
                throw new ToolException(ErrorCodes.ToolFailed, "Revit finished the export but no PNG file was found in " + dir + ".");
            }
            if (!string.Equals(produced, wanted, StringComparison.OrdinalIgnoreCase) && !File.Exists(wanted))
            {
                File.Move(produced, wanted);
                produced = wanted;
            }

            var result = new Dictionary<string, object>();
            result["path"] = produced;
            result["bytes"] = new FileInfo(produced).Length;
            result["pixelSize"] = pixels;
            result["view"] = ViewTarget.Describe(view);
            result["note"] = "Saved in the temp folder; the file is not deleted automatically.";
            return result;
        }
    }
}
