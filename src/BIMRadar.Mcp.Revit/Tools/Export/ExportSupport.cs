using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.ExportTools
{
    /// <summary>What a tool decided to export: the file names it will create (with extension) and its own state for the export call.</summary>
    internal sealed class ExportJob
    {
        internal readonly List<string> FileNames = new List<string>();
        internal string FilePattern = "*.*";                 // which files in the folder belong to this export (for finding what was written)
        internal string ScanExistingPattern;                // when the file names are not known in advance: every existing file matching this counts as a possible overwrite
        internal object State;
        internal bool SingleFile;                           // exactly FileNames[0] must exist and be non-empty afterwards; the result then has path and bytes
        internal Dictionary<string, object> Info = new Dictionary<string, object>();
        internal readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Base of the export tools. They write files into a folder and never change the model.
    /// Permission level: read (like export_view_image, they write only NEW files). Overwriting an existing file is the one thing that cannot be undone:
    /// it needs overwrite=true in the call AND allowExportOverwrite=true in settings.json. There is no confirmation dialog: a dialog on Revit's API thread
    /// would run inside the request timeout (see issue #16), so the explicit flag plus the setting are the confirmation.
    /// </summary>
    internal abstract class ExportTool : ITool
    {
        private static readonly JsonlAuditLog Audit = new JsonlAuditLog(JsonlAuditLog.DefaultDirectory());

        public abstract string Name { get; }
        public abstract string Description { get; }
        public bool ReadOnly { get { return true; } }
        public PermissionLevel Level { get { return PermissionLevel.Read; } }
        public bool Irreversible { get { return false; } }

        protected abstract Dictionary<string, object> ToolProperties(out List<object> required);

        /// <summary>Validates the arguments and names the files. No file or model access beyond reading.</summary>
        protected abstract ExportJob Prepare(Document doc, Dictionary<string, object> args);

        /// <summary>Runs the Revit export into an existing folder. Returns Revit's own success flag.</summary>
        protected abstract bool Perform(Document doc, ExportJob job, string folder);

        /// <summary>Asked only when replacing is allowed. Null, or why the export must not start.</summary>
        protected virtual string CheckTargets(ExportFilePlan plan) { return null; }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                List<object> required;
                Dictionary<string, object> props = ToolProperties(out required);
                props["folder"] = Schema.Str("Target folder (full path). Default: %USERPROFILE%\\Documents\\BIMRadar\\Exports\\<yyyyMMdd-HHmmss>, a new folder for every call.");
                props["overwrite"] = Schema.Bool("true: allow replacing files that already exist (cannot be undone; also needs the switch '" + Switches.ExportOverwrite + "' in " + Switches.Where + "). Default false.", false);
                props["dry_run"] = new Dictionary<string, object>
                {
                    { "type", "boolean" }, { "default", true },
                    { "description", "true (default): only return the plan (folder, files, which exist), write nothing. false: do the export." }
                };
                return Schema.Object(props, required);
            }
        }

        internal static string DefaultFolder()
        {
            return ExportPlanner.DefaultFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DateTime.Now);
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            UIDocument uidoc = app.ActiveUIDocument;
            if (uidoc == null) { throw new ToolException(ErrorCodes.NoDocument, "No document is open in Revit. Open a project and try again."); }
            Document doc = uidoc.Document;
            var args = arguments ?? new Dictionary<string, object>();

            List<object> required;
            var allowed = new List<string>(ToolProperties(out required).Keys) { "folder", "overwrite", "dry_run" };
            Arg.Only(args, allowed);
            bool dryRun = WriteRunner<UIApplication>.ParseDryRun(args);
            bool overwrite = Arg.Flag(args, "overwrite", false);
            McpSettings settings = SafetyService.Settings();

            ExportJob job;
            string folder;
            ExportFilePlan plan;
            try
            {
                job = Prepare(doc, args);
                folder = ExportPlanner.ResolveFolder(Arg.Text(args, "folder", false), DefaultFolder());
                plan = ExportPlanner.Plan(folder, job.FileNames, File.Exists);
                if (job.ScanExistingPattern != null && Directory.Exists(folder))
                {
                    foreach (string f in Directory.GetFiles(folder, job.ScanExistingPattern))
                    {
                        plan.Files.Add(new PlannedFile { Path = f, Exists = true });
                    }
                }
            }
            catch (Exception ex)
            {
                Log(doc, args, dryRun, "refused", ex.Message);
                throw;
            }

            string message;
            ExportPlanner.OverwriteDecision decision = ExportPlanner.Decide(plan, overwrite, settings.AllowExportOverwrite, settings.Path, out message);

            string blocked = decision == ExportPlanner.OverwriteDecision.Allowed ? CheckTargets(plan) : null;

            if (dryRun)
            {
                var preview = Describe(job, plan, folder);
                preview["dryRun"] = true;
                preview["tool"] = Name;
                preview["canApply"] = decision == ExportPlanner.OverwriteDecision.Allowed && blocked == null;
                preview["note"] = decision == ExportPlanner.OverwriteDecision.Allowed && blocked == null
                    ? "Preview only: nothing was written. Call again with dry_run=false to export."
                    : "Preview only: nothing was written. Applying would be refused: " + (blocked ?? message);
                AddAuditWarning(preview, Log(doc, args, true, "preview", plan.Files.Count + " file(s), " + plan.OverwriteCount + " would be overwritten"));
                return preview;
            }

            if (decision != ExportPlanner.OverwriteDecision.Allowed)
            {
                Log(doc, args, false, decision == ExportPlanner.OverwriteDecision.NeedsGate ? "denied" : "refused", message);
                throw new ToolException(decision == ExportPlanner.OverwriteDecision.NeedsGate ? ErrorCodes.Disabled : ErrorCodes.ToolFailed, message);
            }

            if (blocked != null)
            {
                Log(doc, args, false, "refused", blocked);
                throw new ToolException(ErrorCodes.ToolFailed, blocked);
            }

            Dictionary<string, KeyValuePair<long, long>> before;
            bool success;
            var clock = new Stopwatch();
            try
            {
                Directory.CreateDirectory(folder);
                before = Snapshot(folder, job.FilePattern);
                clock.Start();
                success = Perform(doc, job, folder);
                clock.Stop();
            }
            catch (RpcException) { throw; }
            catch (ToolException) { throw; }
            catch (Exception ex)
            {
                string msg = "Revit could not export: " + ex.GetType().Name + ": " + ex.Message
                    + ". The model was not changed; files that were already written before the failure (if any) are in " + folder + ".";
                Log(doc, args, false, "failed", msg);
                throw new ToolException(ErrorCodes.ToolFailed, msg);
            }

            Dictionary<string, KeyValuePair<long, long>> after = Snapshot(folder, job.FilePattern);
            List<string> written = ExportPlanner.ChangedFiles(before, after);
            if (written.Count == 0)
            {
                string msg = "Revit " + (success ? "reported success" : "reported failure") + " but no file was written in " + folder + ". Nothing was changed in the model.";
                Log(doc, args, false, "failed", msg);
                throw new ToolException(ErrorCodes.ToolFailed, msg);
            }

            string single = null;
            if (job.SingleFile)
            {
                single = written.FirstOrDefault(p => string.Equals(Path.GetFileName(p), job.FileNames[0], StringComparison.OrdinalIgnoreCase));
                if (single == null || after[single].Key <= 0)
                {
                    string msg = "Revit returned from the export, but " + Path.Combine(folder, job.FileNames[0]) + (single == null ? " was not written." : " is empty.") + " Nothing was changed in the model.";
                    Log(doc, args, false, "failed", msg);
                    throw new ToolException(ErrorCodes.ToolFailed, msg);
                }
            }

            var result = new Dictionary<string, object>();
            result["dryRun"] = false;
            result["tool"] = Name;
            result["applied"] = true;
            result["folder"] = folder;
            var files = new List<object>();
            foreach (string path in written)
            {
                files.Add(new Dictionary<string, object> { { "path", path }, { "bytes", after[path].Key } });
            }
            if (single != null)
            {
                result["path"] = single;
                result["bytes"] = after[single].Key;
            }
            result["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
            result["paths"] = written.Cast<object>().ToList();
            result["files"] = files;
            result["fileCount"] = written.Count;
            result["revitReportedSuccess"] = success;
            foreach (var kv in job.Info) { result[kv.Key] = kv.Value; }
            string note = "Exported " + written.Count + " file(s) into " + folder + ". The model was not changed.";
            if (!success) { note += " Revit reported that not everything exported (for example a view that could not be printed); check the files."; }
            if (plan.OverwriteCount > 0) { note += " " + plan.OverwriteCount + " existing file(s) were replaced; that cannot be undone."; }
            result["note"] = note;
            if (job.Warnings.Count > 0) { result["warnings"] = job.Warnings.Cast<object>().ToList(); }
            AddAuditWarning(result, Log(doc, args, false, "applied", written.Count + " file(s) written to " + folder + (plan.OverwriteCount > 0 ? "; " + plan.OverwriteCount + " replaced" : "")));
            return result;
        }

        private Dictionary<string, object> Describe(ExportJob job, ExportFilePlan plan, string folder)
        {
            var d = new Dictionary<string, object>();
            d["folder"] = folder;
            d["folderExists"] = Directory.Exists(folder);
            var files = new List<object>();
            foreach (PlannedFile f in plan.Files) { files.Add(new Dictionary<string, object> { { "path", f.Path }, { "exists", f.Exists }, { "wouldOverwrite", f.Exists } }); }
            d["files"] = files;
            d["overwriteCount"] = plan.OverwriteCount;
            foreach (var kv in job.Info) { d[kv.Key] = kv.Value; }
            if (job.Warnings.Count > 0) { d["warnings"] = job.Warnings.Cast<object>().ToList(); }
            return d;
        }

        internal static Dictionary<string, KeyValuePair<long, long>> Snapshot(string folder, string pattern)
        {
            var d = new Dictionary<string, KeyValuePair<long, long>>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(folder)) { return d; }
            foreach (string f in Directory.GetFiles(folder, pattern))
            {
                var info = new FileInfo(f);
                d[f] = new KeyValuePair<long, long>(info.Length, info.LastWriteTimeUtc.Ticks);
            }
            return d;
        }

        private string Log(Document doc, Dictionary<string, object> args, bool dryRun, string status, string summary)
        {
            string user;
            try { user = Environment.UserDomainName + "\\" + Environment.UserName; } catch (Exception) { user = "unknown"; }
            return Audit.Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = user, Model = doc.Title, Tool = Name, Arguments = args, DryRun = dryRun,
                Status = status, Summary = summary, UndoName = null
            });
        }

        private static void AddAuditWarning(Dictionary<string, object> result, string problem)
        {
            if (problem != null) { result["auditWarning"] = problem; }
        }
    }
}
