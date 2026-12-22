using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.ExportTools
{
    /// <summary>Exports sheets and views to PDF with Revit's own PDF exporter (Revit 2022 and later).</summary>
    internal sealed class ExportPdf : ExportTool
    {
        private sealed class State
        {
            internal List<ElementId> Views = new List<ElementId>();
            internal bool Combine;
            internal string FileBase;
            internal ExportPaperFormat? Paper;
            internal ColorDepthType? Color;
        }

        public override string Name { get { return "export_pdf"; } }

        public override string Description
        {
            get
            {
                return "Exports sheets and/or views to PDF with Revit's PDF exporter (up to " + CreateLimits.MaxExportViews + " per call, so the call finishes inside the request timeout; split bigger jobs). "
                     + "views is the list of sheet or view ids. combine=true (default) makes ONE pdf named file_name.pdf; combine=false makes one pdf per view, named by Revit. "
                     + "paper_format and color_depth are optional Revit enum names (an unknown name lists the valid ones); everything else uses Revit's PDF defaults. "
                     + "Files go into folder (default %USERPROFILE%\\Documents\\BIMRadar\\Exports\\<timestamp>, new for every call). An existing file is NEVER replaced unless overwrite=true AND the switch '" + Switches.ExportOverwrite + "' is on in " + Switches.Where + "; "
                     + "overwriting cannot be undone and there is no confirmation dialog, the flag and the setting are the confirmation. dry_run (default true) returns the plan only. "
                     + "The result lists the paths written. Does not change the model. Example: {\"views\":[4001,4002],\"file_name\":\"Set A\",\"dry_run\":false}.";
            }
        }

        protected override Dictionary<string, object> ToolProperties(out List<object> required)
        {
            required = new List<object> { "views" };
            return new Dictionary<string, object>
            {
                { "views", Schema.IdList("Sheet or view ids to export.", CreateLimits.MaxExportViews) },
                { "file_name", Schema.Str("File name without extension (combine=true only; default: the project title).") },
                { "combine", Schema.Bool("true: one PDF with all views (default). false: one PDF per view.", true) },
                { "paper_format", Schema.Str("Revit ExportPaperFormat name, for example Default, ISO_A3, ISO_A1 (optional).") },
                { "color_depth", Schema.Str("Revit ColorDepthType name, for example Color, GrayScale, BlackLine (optional).") }
            };
        }

        protected override ExportJob Prepare(Document doc, Dictionary<string, object> args)
        {
            List<IdRef> refs = IdRef.ParseList(Arg.Get(args, "views"), CreateLimits.MaxExportViews);
            var st = new State { Combine = Arg.Flag(args, "combine", true) };
            var job = new ExportJob { State = st, FilePattern = "*.pdf" };

            var seen = new HashSet<long>();
            var shown = new List<object>();
            foreach (IdRef r in refs)
            {
                var v = ElementResolver.Find(doc, r) as View;
                if (v == null) { throw new RpcException(ErrorCodes.InvalidParams, "'" + r + "' is not a view or sheet of the active document."); }
                if (v.IsTemplate) { throw new RpcException(ErrorCodes.InvalidParams, "'" + v.Name + "' is a view template; it cannot be exported."); }
                if (!v.CanBePrinted) { throw new RpcException(ErrorCodes.InvalidParams, "View '" + v.Name + "' cannot be printed or exported to PDF (for example a 3D view that is not saved, or a system browser item)."); }
                if (!seen.Add(Ids.Of(v.Id))) { continue; }
                st.Views.Add(v.Id);
                var sheet = v as ViewSheet;
                shown.Add(new Dictionary<string, object> { { "id", Ids.Of(v.Id) }, { "name", sheet != null ? sheet.SheetNumber + " - " + v.Name : v.Name }, { "kind", sheet != null ? "sheet" : v.ViewType.ToString() } });
            }
            job.Info["views"] = shown;
            job.Info["combine"] = st.Combine;

            string paper = Arg.Text(args, "paper_format", false);
            if (paper != null)
            {
                ExportPaperFormat pf;
                if (!Enum.TryParse(paper, true, out pf) || !Enum.IsDefined(typeof(ExportPaperFormat), pf))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown paper_format '" + paper + "'. Valid names: " + string.Join(", ", Enum.GetNames(typeof(ExportPaperFormat))) + ".");
                }
                st.Paper = pf;
                job.Info["paperFormat"] = pf.ToString();
            }
            string color = Arg.Text(args, "color_depth", false);
            if (color != null)
            {
                ColorDepthType cd;
                if (!Enum.TryParse(color, true, out cd) || !Enum.IsDefined(typeof(ColorDepthType), cd))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown color_depth '" + color + "'. Valid names: " + string.Join(", ", Enum.GetNames(typeof(ColorDepthType))) + ".");
                }
                st.Color = cd;
                job.Info["colorDepth"] = cd.ToString();
            }

            if (st.Combine)
            {
                string given = Arg.Text(args, "file_name", false);
                st.FileBase = ExportPlanner.SanitizeFileName(given ?? doc.Title, "BIMRadar-export");
                job.FileNames.Add(st.FileBase + ".pdf");
            }
            else
            {
                if (Arg.Get(args, "file_name") != null) { job.Warnings.Add("file_name is ignored when combine=false: Revit names one file per view."); }
                job.ScanExistingPattern = "*.pdf";
                job.Warnings.Add("combine=false: Revit chooses the file names, so any .pdf already in the folder counts as a possible overwrite.");
            }
            return job;
        }

        protected override bool Perform(Document doc, ExportJob job, string folder)
        {
            var st = (State)job.State;
            using (var options = new PDFExportOptions())
            {
                options.Combine = st.Combine;
                if (st.Combine) { options.FileName = st.FileBase; }
                if (st.Paper.HasValue) { options.PaperFormat = st.Paper.Value; }
                if (st.Color.HasValue) { options.ColorDepth = st.Color.Value; }
                return doc.Export(folder, st.Views, options);
            }
        }
    }

    /// <summary>Exports the model (or one view's elements) to IFC with Revit's IFC exporter.</summary>
    internal sealed class ExportIfc : ExportTool
    {
        private sealed class State
        {
            internal string FileBase;
            internal IFCVersion? Version;
            internal bool BaseQuantities;
            internal ElementId ViewId;
        }

        public override string Name { get { return "export_ifc"; } }

        public override string Description
        {
            get
            {
                return "Exports the model to ONE IFC file, file_name.ifc, with Revit's IFC exporter. ifc_version is an optional Revit IFCVersion name (an unknown name lists the valid ones; default: Revit's default). "
                     + "base_quantities=true adds base quantities. view_id (optional) exports only the elements visible in that view. "
                     + "Files go into folder (default %USERPROFILE%\\Documents\\BIMRadar\\Exports\\<timestamp>, new for every call). An existing file is NEVER replaced unless overwrite=true AND the switch '" + Switches.ExportOverwrite + "' is on in " + Switches.Where + "; "
                     + "overwriting cannot be undone and there is no confirmation dialog, the flag and the setting are the confirmation. dry_run (default true) returns the plan only. "
                     + "Large models can take longer than the request timeout (30 s by default); if the call times out, check the folder before repeating it. The model is not changed (the exporter's transaction is rolled back). "
                     + "Example: {\"file_name\":\"Tower-coordination\",\"ifc_version\":\"IFC4\",\"dry_run\":false}.";
            }
        }

        protected override Dictionary<string, object> ToolProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "file_name", Schema.Str("File name without extension (default: the project title).") },
                { "ifc_version", Schema.Str("Revit IFCVersion name, for example IFC2x3, IFC4 (optional).") },
                { "base_quantities", Schema.Bool("Export base quantities (default false).", false) },
                { "view_id", Schema.IdValue("Export only the elements visible in this view (optional).") }
            };
        }

        protected override ExportJob Prepare(Document doc, Dictionary<string, object> args)
        {
            var st = new State { BaseQuantities = Arg.Flag(args, "base_quantities", false) };
            var job = new ExportJob { State = st, FilePattern = "*.ifc*" };
            st.FileBase = ExportPlanner.SanitizeFileName(Arg.Text(args, "file_name", false) ?? doc.Title, "BIMRadar-export");
            job.FileNames.Add(st.FileBase + ".ifc");

            string version = Arg.Text(args, "ifc_version", false);
            if (version != null)
            {
                IFCVersion v;
                if (!Enum.TryParse(version, true, out v) || !Enum.IsDefined(typeof(IFCVersion), v))
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown ifc_version '" + version + "'. Valid names: " + string.Join(", ", Enum.GetNames(typeof(IFCVersion))) + ".");
                }
                st.Version = v;
                job.Info["ifcVersion"] = v.ToString();
            }
            job.Info["baseQuantities"] = st.BaseQuantities;

            IdRef? viewRef = Arg.Id(args, "view_id", false);
            if (viewRef.HasValue)
            {
                var view = ElementResolver.Find(doc, viewRef.Value) as View;
                if (view == null || view.IsTemplate || view is ViewSheet || view is ViewSchedule)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "'view_id' must be a model view (plan, section, elevation or 3D), not a sheet, schedule or template.");
                }
                st.ViewId = view.Id;
                job.Info["view"] = view.Name;
            }
            return job;
        }

        protected override bool Perform(Document doc, ExportJob job, string folder)
        {
            var st = (State)job.State;
            using (var options = new IFCExportOptions())
            {
                if (st.Version.HasValue) { options.FileVersion = st.Version.Value; }
                options.ExportBaseQuantities = st.BaseQuantities;
                if (st.ViewId != null) { options.FilterViewId = st.ViewId; }

                // Revit's IFC exporter needs an open transaction (it may adjust the document while it runs). The transaction is
                // always rolled back: the export must leave no change and no undo entry.
                bool ok;
                using (var t = new Transaction(doc, "BIMRadar: IFC export"))
                {
                    t.Start();
                    try { ok = doc.Export(folder, st.FileBase, options); }
                    finally { if (t.HasStarted()) { t.RollBack(); } }
                }
                return ok;
            }
        }
    }
}
