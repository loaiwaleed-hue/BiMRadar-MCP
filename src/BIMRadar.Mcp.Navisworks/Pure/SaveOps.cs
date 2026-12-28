using System;
using System.Collections.Generic;
using System.IO;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The document calls behind save_file and refresh_files.</summary>
    public interface ISaveStore
    {
        string Title { get; }
        /// <summary>False when Navisworks refused.</summary>
        bool TrySave(string path);
        /// <summary>Reloads source files that changed. False when Navisworks refused.</summary>
        bool TryRefresh();
        IList<string> ModelFiles();
    }

    /// <summary>
    /// save_file and refresh_files. Like FileOps they do not go through the WriteRunner: neither can be undone.
    /// dry_run true by default, the write switch and an audit line; a question before a file is replaced or the loaded
    /// models are reloaded. Main thread only.
    /// </summary>
    public sealed class SaveOps
    {
        public const string SaveName = "save_file";
        public const string RefreshName = "refresh_files";

        public const string NoUndo = "This cannot be undone with Ctrl+Z.";
        public const string SaveAsWarning = "Navisworks may then treat the saved file as the open document (as Save As does).";
        public const string RefreshWarning =
            "Reloading changed files can add, remove or replace items, so clash results and selection sets may need checking and tests a new run.";

        public const string SaveDescription =
            "Saves the open document as NWD or NWF, to a full path or (without path) into Documents\\BIMRadar\\Exports\\<timestamp>. "
            + "An existing file is replaced only with overwrite=true AND the switch 'Allow overwriting export files', after a confirmation "
            + "in Navisworks; a new file is saved without a question.";

        public const string RefreshDescription =
            "Reloads the loaded source files that changed on disk (Refresh), after a confirmation in Navisworks. Returns the loaded models.";

        public const string PermissionText =
            " dry_run defaults to true and only previews. Applying needs the switch 'Allow changes to the model'. "
            + "IRREVERSIBLE: there is no undo. Large models can take minutes; if the call times out, check Navisworks before repeating it.";

        private readonly Func<McpSettings> _settings;
        private readonly IAuditSink _audit;
        private readonly IConfirm _confirm;
        private readonly Func<string> _user;
        private readonly Func<string> _defaultFolder;

        /// <param name="defaultFolder">The exports folder of this call (a new timestamped one).</param>
        public SaveOps(Func<McpSettings> settings, IAuditSink audit, IConfirm confirm, Func<string> user, Func<string> defaultFolder)
        {
            _settings = settings;
            _audit = audit;
            _confirm = confirm;
            _user = user;
            _defaultFolder = defaultFolder;
        }

        public static Dictionary<string, object> SaveSchema()
        {
            return Schema(new Dictionary<string, object>
            {
                { "path", Text("Full path ending in .nwd or .nwf. Default: the BIMRadar exports folder, named after the document.") },
                { "format", new Dictionary<string, object>
                    {
                        { "type", "string" }, { "enum", new List<object> { "nwd", "nwf" } },
                        { "description", "Only without 'path'; default nwd." }
                    }
                },
                { "overwrite", new Dictionary<string, object>
                    {
                        { "type", "boolean" }, { "default", false }, { "description", "Replace an existing file." }
                    }
                }
            });
        }

        public static Dictionary<string, object> RefreshSchema() { return Schema(new Dictionary<string, object>()); }

        private static Dictionary<string, object> Schema(Dictionary<string, object> props)
        {
            props["dry_run"] = new Dictionary<string, object>
            {
                { "type", "boolean" }, { "default", true }, { "description", "true (default): preview only." }
            };
            return new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "additionalProperties", false } };
        }

        private static Dictionary<string, object> Text(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        public Dictionary<string, object> Save(ISaveStore store, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            string model = store.Title;
            string path;
            bool overwrite;
            try
            {
                overwrite = SetArgs.Flag(args, "overwrite");
                path = Target(model, ReadArgs.Text(args, "path", false), ReadArgs.Text(args, "format", false));
            }
            catch (RpcException ex)
            {
                Log(model, SaveName, args, dryRun, "refused", ex.Message);
                throw;
            }

            McpSettings settings = _settings();
            bool exists = File.Exists(path);
            string blocked = null;
            if (exists && !overwrite)
            {
                blocked = "'" + path + "' already exists. Nothing was saved. Use another path, or pass overwrite=true (also "
                    + Switches.TurnOn("allowExportOverwrite") + ").";
            }
            else if (exists && !settings.AllowExportOverwrite)
            {
                blocked = "Overwriting files is disabled. Nothing was saved. To allow it, " + Switches.TurnOn("allowExportOverwrite") + ".";
            }
            string denied = PermissionGate.Check(SaveName, PermissionLevel.Write, settings);

            var warnings = new List<object> { NoUndo, SaveAsWarning };
            var d = new Dictionary<string, object>
            {
                { "tool", SaveName }, { "dryRun", dryRun }, { "path", path }, { "exists", exists }, { "warnings", warnings }
            };
            if (dryRun)
            {
                d["canApply"] = blocked == null;
                d["applyEnabled"] = denied == null;
                d["note"] = "Preview only: nothing was saved." + (blocked == null ? "" : " " + blocked)
                    + (denied == null ? "" : " Applying is currently disabled: " + denied);
                Warn(d, Log(model, SaveName, args, true, "preview", path));
                return d;
            }

            Refuse(model, SaveName, args, denied ?? blocked);
            // A new file loses nothing; only replacing one is asked about.
            if (exists) { Ask(model, SaveName, args, "Replace the existing file:\n  " + path + "\n\n" + NoUndo); }

            long oldLength = 0;
            DateTime oldTime = DateTime.MinValue;
            if (exists)
            {
                var before = new FileInfo(path);
                oldLength = before.Length;
                oldTime = before.LastWriteTimeUtc;
            }
            string problem = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (!store.TrySave(path)) { problem = "Navisworks did not save the file."; }
            }
            catch (Exception ex) { problem = ex.GetType().Name + ": " + ex.Message; }

            var after = new FileInfo(path);
            if (problem == null && (!after.Exists || after.Length == 0)) { problem = "Navisworks reported success, but the file is missing or empty."; }
            else if (problem == null && exists && after.Length == oldLength && after.LastWriteTimeUtc == oldTime)
            {
                problem = "Navisworks reported success, but the existing file was not changed.";
            }
            if (problem != null)
            {
                string msg = "Saving '" + path + "' failed: " + problem;
                Log(model, SaveName, args, false, "failed", msg);
                throw new RpcException(ErrorCodes.ToolFailed, msg);
            }

            d["applied"] = true;
            d["bytes"] = after.Length;
            d["note"] = "Saved. " + NoUndo;
            Warn(d, Log(model, SaveName, args, false, "applied", path + ", " + after.Length + " bytes"));
            return d;
        }

        public Dictionary<string, object> Refresh(ISaveStore store, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            string model = store.Title;
            string denied = PermissionGate.Check(RefreshName, PermissionLevel.Write, _settings());
            var d = new Dictionary<string, object>
            {
                { "tool", RefreshName }, { "dryRun", dryRun }, { "warnings", new List<object> { NoUndo, RefreshWarning } }
            };
            if (dryRun)
            {
                d["canApply"] = true;
                d["applyEnabled"] = denied == null;
                d["models"] = Models(store);
                d["note"] = "Preview only: nothing was reloaded ('models' is what is loaded now; which of them changed on disk is not checked)."
                    + (denied == null ? "" : " Applying is currently disabled: " + denied);
                Warn(d, Log(model, RefreshName, args, true, "preview", "refresh"));
                return d;
            }

            Refuse(model, RefreshName, args, denied);
            Ask(model, RefreshName, args, "Reload the source files that changed on disk.\n\n" + RefreshWarning + " " + NoUndo);

            string problem = null;
            try { if (!store.TryRefresh()) { problem = "Navisworks reported that the refresh did not succeed."; } }
            catch (Exception ex) { problem = ex.GetType().Name + ": " + ex.Message; }
            if (problem != null)
            {
                string msg = "Refresh failed: " + problem + " Check what Navisworks shows now before going on.";
                Log(model, RefreshName, args, false, "failed", msg);
                throw new RpcException(ErrorCodes.ToolFailed, msg);
            }

            IList<object> models = Models(store);
            d["applied"] = true;
            d["models"] = models;
            d["modelCount"] = models.Count;
            d["note"] = "Refreshed. " + NoUndo;
            Warn(d, Log(model, RefreshName, args, false, "applied", models.Count + " model(s)"));
            return d;
        }

        /// <summary>The full target path, checked. The default folder is used when no path is given.</summary>
        private string Target(string title, string path, string format)
        {
            if (format != null && format != "nwd" && format != "nwf") { throw Bad("'format' must be nwd or nwf."); }
            if (path == null)
            {
                string name = title ?? "";
                if (name.Length > 4 && name[name.Length - 4] == '.') { name = name.Substring(0, name.Length - 4); }
                return Path.Combine(_defaultFolder(), ExportPlanner.SanitizeFileName(name, "model") + "." + (format ?? "nwd"));
            }
            path = path.Trim();
            bool windows = Path.DirectorySeparatorChar == '\\';
            bool full = path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && path.IndexOfAny(new[] { '<', '>', '"', '|', '?', '*' }) < 0
                && Path.IsPathRooted(path)
                && (!windows || path.StartsWith("\\\\", StringComparison.Ordinal) || (path.Length > 2 && path[1] == ':' && (path[2] == '\\' || path[2] == '/')));
            if (!full || Array.IndexOf(path.Split('\\', '/'), "..") >= 0) { throw Bad("'" + path + "' is not a full path (no '..')."); }
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".nwd" && extension != ".nwf") { throw Bad("'path' must end in .nwd or .nwf."); }
            if (format != null && extension != "." + format) { throw Bad("'format' does not match the extension of 'path'."); }
            string folder = Path.GetDirectoryName(path);
            if (folder == null || !Directory.Exists(folder)) { throw Bad("The folder of '" + path + "' does not exist."); }
            return path;
        }

        private void Refuse(string model, string tool, Dictionary<string, object> args, string why)
        {
            if (why == null) { return; }
            Log(model, tool, args, false, "denied", why);
            throw new RpcException(ErrorCodes.Disabled, why);
        }

        private void Ask(string model, string tool, Dictionary<string, object> args, string question)
        {
            if (_confirm.Confirm("BIMRadar: confirm irreversible action", question + "\n\nContinue?")) { return; }
            string cancelled = "Cancelled by the user in Navisworks; nothing was done.";
            Log(model, tool, args, false, "cancelled", cancelled);
            throw new RpcException(ErrorCodes.ToolFailed, cancelled);
        }

        private static IList<object> Models(ISaveStore store)
        {
            var list = new List<object>();
            foreach (string f in store.ModelFiles()) { list.Add(f); }
            return list;
        }

        private static void Warn(Dictionary<string, object> result, string problem)
        {
            if (problem != null) { result["auditWarning"] = problem; }
        }

        private string Log(string model, string tool, Dictionary<string, object> args, bool dryRun, string status, string summary)
        {
            string user;
            try { user = _user(); } catch (Exception) { user = "unknown"; }
            return _audit.Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = user, Model = model ?? "", Tool = tool, Arguments = args, DryRun = dryRun,
                Status = status, Summary = summary, UndoName = null
            });
        }

        private static RpcException Bad(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }
    }
}
