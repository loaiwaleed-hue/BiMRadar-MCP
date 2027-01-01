using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Revit.Tools.ExportTools
{
    /// <summary>
    /// Exports a Navisworks cache file (NWC) with Autodesk's exporter add-in. Revit only performs this export with no
    /// transaction or group open, so nothing here (or around it) may open one. API notes: docs/verification/T57.md.
    /// </summary>
    internal sealed class ExportNwc : ExportTool, ILongRunningTool
    {
        private sealed class State
        {
            internal string FileBase;
            internal NavisworksExportScope Scope;
            internal ElementId ViewId;
            internal List<ElementId> Selection;
            internal bool Links;
            internal bool ElementIds;
            internal bool Properties;
            internal NavisworksCoordinates Coordinates;
            internal bool Rooms;
            internal bool Levels;
            internal bool RoomAttribute, Parts, Urls, MissingMaterials, Lights, CadFormats;
            internal NavisworksParameters Parameters;
            internal double Faceting;
        }

        public override string Name { get { return "export_nwc"; } }

        /// <summary>Large models take minutes.</summary>
        public int RunTimeoutSeconds { get { return 600; } }

        protected override string CheckTargets(ExportFilePlan plan) { return ExportPlanner.CheckNwcWritable(plan); }

        public override string Description
        {
            get
            {
                return "Exports the model to ONE Navisworks cache file, file_name.nwc (needs Autodesk's Navisworks NWC Export Utility for this Revit year). "
                     + "scope: model (default), view (needs view_id, a 3D view) or selection (the elements selected in Revit now). "
                     + "Defaults: export_links false, element_ids true, convert_properties true, coordinates shared, room_geometry false, divide_by_level true. "
                     + "Files go into folder (default %USERPROFILE%\\Documents\\BIMRadar\\Exports\\<timestamp>, new for every call). An existing file is NEVER replaced unless overwrite=true AND the switch '" + Switches.ExportOverwrite + "' is on in " + Switches.Where + "; "
                     + "overwriting cannot be undone and there is no confirmation dialog, the flag and the setting are the confirmation. "
                     + "A file that is held open (usually by Navisworks) is not exported over: the call returns an error that says what to do. dry_run (default true) returns the plan only. "
                     + "The result has path, bytes and seconds. The export can take minutes; this call waits up to " + RunTimeoutSeconds + " s. If it times out or the connection is lost, do NOT repeat it: Revit may still be writing, check the folder first. "
                     + "Does not change the model. Example: {\"scope\":\"model\",\"file_name\":\"Tower-ARC\",\"dry_run\":false}.";
            }
        }

        protected override Dictionary<string, object> ToolProperties(out List<object> required)
        {
            required = null;
            return new Dictionary<string, object>
            {
                { "scope", new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object> { "model", "view", "selection" } }, { "default", "model" },
                        { "description", "What to export: the whole model, one 3D view, or the current Revit selection." }
                    }
                },
                { "view_id", Schema.IdValue("The 3D view to export (scope=view only).") },
                { "file_name", Schema.Str("File name without extension (default: the document title).") },
                { "export_links", Schema.Bool("Include linked Revit models (default false).", false) },
                { "element_ids", Schema.Bool("Write Revit element ids into the file (default true; clash_to_revit needs them).", true) },
                { "convert_properties", Schema.Bool("Convert element parameters to Navisworks properties (default true).", true) },
                { "coordinates", new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object> { "shared", "internal" } }, { "default", "shared" },
                        { "description", "shared (default) or internal coordinates." }
                    }
                },
                { "room_geometry", Schema.Bool("Export room geometry (default false).", false) },
                { "divide_by_level", Schema.Bool("Divide the file into levels in the selection tree (default true).", true) },
                { "room_attribute", Schema.Bool("Write the room as an attribute of the elements in it (default true).", true) },
                { "parts", Schema.Bool("Export construction parts instead of the elements they were made from (default false).", false) },
                { "urls", Schema.Bool("Export URLs (default true).", true) },
                { "missing_materials", Schema.Bool("Try to find missing materials (default true).", true) },
                { "lights", Schema.Bool("Convert lights (default false).", false) },
                { "cad_formats", Schema.Bool("Convert linked CAD formats (default true).", true) },
                { "parameters", new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object> { "all", "elements", "none" } }, { "default", "all" },
                        { "description", "Which Revit parameters go into the file." }
                    }
                },
                { "faceting_factor", new Dictionary<string, object> { { "type", "number" }, { "default", 1 }, { "minimum", 0.1 }, { "maximum", 10 }, { "description", "Smoothness of curved surfaces; higher is smoother and larger (default 1)." } } }
            };
        }

        protected override ExportJob Prepare(Document doc, Dictionary<string, object> args)
        {
            if (!OptionalFunctionalityUtils.IsNavisworksExporterAvailable())
            {
                string year = doc.Application.VersionNumber;
                throw new ToolException(ErrorCodes.ToolFailed, "Revit has no NWC exporter: install the Navisworks NWC Export Utility for Revit " + year + " (a free Autodesk download), restart Revit, then try again. Nothing was written.");
            }

            var st = new State
            {
                Links = Arg.Flag(args, "export_links", false),
                ElementIds = Arg.Flag(args, "element_ids", true),
                Properties = Arg.Flag(args, "convert_properties", true),
                Rooms = Arg.Flag(args, "room_geometry", false),
                Levels = Arg.Flag(args, "divide_by_level", true),
                RoomAttribute = Arg.Flag(args, "room_attribute", true),
                Parts = Arg.Flag(args, "parts", false),
                Urls = Arg.Flag(args, "urls", true),
                MissingMaterials = Arg.Flag(args, "missing_materials", true),
                Lights = Arg.Flag(args, "lights", false),
                CadFormats = Arg.Flag(args, "cad_formats", true)
            };
            var given = NwcSettings.FromJson(args);
            st.Faceting = given.Faceting;
            string parameters = Arg.Text(args, "parameters", false) ?? "all";
            if (parameters != "all" && parameters != "elements" && parameters != "none") { throw new RpcException(ErrorCodes.InvalidParams, "'parameters' must be all, elements or none."); }
            st.Parameters = parameters == "all" ? NavisworksParameters.All : parameters == "elements" ? NavisworksParameters.Elements : NavisworksParameters.None;
            var job = new ExportJob { State = st, FilePattern = "*.nwc", SingleFile = true };

            string name = Arg.Text(args, "file_name", false) ?? doc.Title;
            if (name.EndsWith(".nwc", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - 4);
            }
            st.FileBase = ExportPlanner.SanitizeFileName(name, "BIMRadar-export");
            job.FileNames.Add(st.FileBase + ".nwc");

            string coordinates = Arg.Text(args, "coordinates", false) ?? "shared";
            if (coordinates != "shared" && coordinates != "internal")
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'coordinates' must be shared or internal.");
            }
            st.Coordinates = coordinates == "shared" ? NavisworksCoordinates.Shared : NavisworksCoordinates.Internal;

            string scope = Arg.Text(args, "scope", false) ?? "model";
            IdRef? viewRef = Arg.Id(args, "view_id", false);
            if (scope != "view" && viewRef.HasValue) { throw new RpcException(ErrorCodes.InvalidParams, "'view_id' only applies to scope=view."); }
            if (scope == "model")
            {
                st.Scope = NavisworksExportScope.Model;
            }
            else if (scope == "view")
            {
                if (!viewRef.HasValue) { throw new RpcException(ErrorCodes.InvalidParams, "scope=view needs 'view_id'."); }
                var view = ElementResolver.Find(doc, viewRef.Value) as View3D;
                if (view == null || view.IsTemplate) { throw new RpcException(ErrorCodes.InvalidParams, "'view_id' must be a 3D view (not a template)."); }
                st.Scope = NavisworksExportScope.View;
                st.ViewId = view.Id;
                job.Info["view"] = view.Name;
            }
            else if (scope == "selection")
            {
                st.Selection = new List<ElementId>(new UIDocument(doc).Selection.GetElementIds());
                if (st.Selection.Count == 0) { throw new RpcException(ErrorCodes.InvalidParams, "scope=selection: nothing is selected in Revit."); }
                st.Scope = NavisworksExportScope.SelectedElements;
                job.Info["selectedCount"] = st.Selection.Count;
            }
            else
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'scope' must be model, view or selection.");
            }

            job.Info["scope"] = scope;
            job.Info["coordinates"] = coordinates;
            job.Info["exportLinks"] = st.Links;
            job.Info["elementIds"] = st.ElementIds;
            job.Info["convertProperties"] = st.Properties;
            job.Info["roomGeometry"] = st.Rooms;
            job.Info["divideByLevel"] = st.Levels;
            job.Info["parameters"] = parameters;
            job.Info["facetingFactor"] = st.Faceting;
            job.Info["parts"] = st.Parts;
            return job;
        }

        protected override bool Perform(Document doc, ExportJob job, string folder)
        {
            var st = (State)job.State;
            if (doc.IsModifiable)
            {
                throw new ToolException(ErrorCodes.ToolFailed, "A transaction is open on the document; Revit does not export NWC inside one. Nothing was written.");
            }
            var options = new NavisworksExportOptions();
            try
            {
                options.ExportScope = st.Scope;
                if (st.ViewId != null) { options.ViewId = st.ViewId; }
                if (st.Selection != null) { options.SetSelectedElementIds(st.Selection); }
                options.ExportLinks = st.Links;
                options.ExportElementIds = st.ElementIds;
                options.ConvertElementProperties = st.Properties;
                options.Coordinates = st.Coordinates;
                options.ExportRoomGeometry = st.Rooms;
                options.DivideFileIntoLevels = st.Levels;
                options.ExportRoomAsAttribute = st.RoomAttribute;
                options.ExportParts = st.Parts;
                options.ExportUrls = st.Urls;
                options.FindMissingMaterials = st.MissingMaterials;
                options.ConvertLights = st.Lights;
                options.ConvertLinkedCADFormats = st.CadFormats;
                options.Parameters = st.Parameters;
                options.FacetingFactor = st.Faceting;
                // The red copies of the compare view are not part of the model: they would clash in Navisworks.
                if (Compare.CompareView.HasGhosts(doc))
                {
                    using (var t = new Transaction(doc, "BIMRadar compare clear"))
                    {
                        t.Start();
                        Compare.CompareView.RemoveGhosts(doc);
                        t.Commit();
                    }
                }
                doc.Export(folder, st.FileBase, options);
                return true;   // the NWC export reports nothing; the base class checks the file
            }
            finally
            {
                var disposable = options as IDisposable;
                if (disposable != null) { disposable.Dispose(); }
            }
        }
    }
}
