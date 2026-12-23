using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>The document calls behind open_file and append_files. False from a Try call = Navisworks refused the file.</summary>
    public interface IFileStore
    {
        /// <summary>True when anything is loaded. The API does not tell whether it was changed since it was saved.</summary>
        bool HasContent { get; }
        string Title { get; }
        bool TryOpen(string path);
        bool TryAppend(string path);
        /// <summary>File names of the loaded models.</summary>
        IList<string> ModelFiles();
    }

    /// <summary>
    /// open_file and append_files. They do not go through the WriteRunner: Navisworks loads files outside any
    /// transaction and nothing here can be undone, so the runner's undo step would be a false promise. Same rules
    /// otherwise: dry_run true by default, the write switch, a confirmation and an audit line. Main thread only.
    /// </summary>
    public sealed class FileOps
    {
        public const string OpenName = "open_file";
        public const string AppendName = "append_files";
        public const int MaxFiles = 50;

        public const string UnsavedWarning =
            "Opening replaces what is loaded now, and Navisworks does not tell whether it has unsaved changes: save first if in doubt.";
        public const string NoUndo = "This cannot be undone with Ctrl+Z.";

        private static readonly string[] Extensions = { ".nwc", ".nwd", ".nwf", ".rvt", ".dwg" };

        private readonly Func<McpSettings> _settings;
        private readonly IAuditSink _audit;
        private readonly IConfirm _confirm;
        private readonly Func<string> _user;

        public FileOps(Func<McpSettings> settings, IAuditSink audit, IConfirm confirm, Func<string> user)
        {
            _settings = settings;
            _audit = audit;
            _confirm = confirm;
            _user = user;
        }

        public const string OpenDescription =
            "Opens one NWC, NWD, NWF, RVT or DWG file, REPLACING everything loaded in Navisworks. Needs a full path to an existing file. "
            + "Irreversible: asks the user to confirm in Navisworks when something is loaded. Returns the loaded models.";

        public const string AppendDescription =
            "Appends NWC, NWD, NWF, RVT or DWG files to the open Navisworks document, in the order given. Needs full paths to existing files. "
            + "Irreversible: asks the user to confirm in Navisworks. A file Navisworks refuses is reported and the others still load. Returns the loaded models.";

        public const string PermissionText =
            " dry_run defaults to true: the call only lists the files and their sizes. Applying needs the switch 'Allow changes to the model'. "
            + "IRREVERSIBLE: there is no undo. Large files can take minutes; if the call times out, check Navisworks before repeating it.";

        public static Dictionary<string, object> Schema(bool append)
        {
            var props = new Dictionary<string, object>();
            if (append)
            {
                props["paths"] = new Dictionary<string, object>
                {
                    { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } },
                    { "minItems", 1 }, { "maxItems", MaxFiles }, { "description", "Full paths of the files to append." }
                };
            }
            else
            {
                props["path"] = new Dictionary<string, object> { { "type", "string" }, { "description", "Full path of the file to open." } };
            }
            props["dry_run"] = new Dictionary<string, object>
            {
                { "type", "boolean" }, { "default", true }, { "description", "true (default): only check and list the files. false: load them." }
            };
            return new Dictionary<string, object>
            {
                { "type", "object" }, { "properties", props },
                { "required", new List<object> { append ? "paths" : "path" } }, { "additionalProperties", false }
            };
        }

        public Dictionary<string, object> Run(IFileStore store, bool append, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            string tool = append ? AppendName : OpenName;
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            string model = store.Title;

            IList<KeyValuePair<string, long>> files;
            try { files = Files(args, append); }
            catch (RpcException ex)
            {
                Log(model, tool, args, dryRun, "refused", ex.Message);
                throw;
            }

            bool hasContent = store.HasContent;
            var warnings = new List<object>();
            if (!append && hasContent) { warnings.Add(UnsavedWarning); }
            warnings.Add(NoUndo);

            var list = new List<object>();
            long total = 0;
            foreach (KeyValuePair<string, long> f in files)
            {
                total += f.Value;
                list.Add(new Dictionary<string, object> { { "path", f.Key }, { "bytes", f.Value } });
            }

            var d = new Dictionary<string, object>();
            d["tool"] = tool;
            d["dryRun"] = dryRun;
            d["files"] = list;
            d["totalBytes"] = total;
            d["warnings"] = warnings;

            string denied = PermissionGate.Check(tool, PermissionLevel.Write, _settings());
            if (dryRun)
            {
                d["applyEnabled"] = denied == null;
                d["canApply"] = true;
                d["models"] = Models(store);
                d["note"] = "Preview only: nothing was loaded ('models' is what is loaded now). Call again with dry_run=false to "
                    + (append ? "append." : "open.") + (denied == null ? "" : " Applying is currently disabled: " + denied);
                Warn(d, Log(model, tool, args, true, "preview", files.Count + " file(s), " + total + " bytes"));
                return d;
            }

            if (denied != null)
            {
                Log(model, tool, args, false, "denied", denied);
                throw new RpcException(ErrorCodes.Disabled, denied);
            }

            // Opening into an empty window loses nothing, so there is nothing to confirm.
            if ((append || hasContent) && !_confirm.Confirm("BIMRadar: confirm irreversible action", Question(append, files)))
            {
                string cancelled = "Cancelled by the user in Navisworks; nothing was loaded.";
                Log(model, tool, args, false, "cancelled", cancelled);
                throw new RpcException(ErrorCodes.ToolFailed, cancelled);
            }

            var loaded = new List<object>();
            var failed = new List<object>();
            foreach (KeyValuePair<string, long> f in files)
            {
                string problem = null;
                try
                {
                    if (!(append ? store.TryAppend(f.Key) : store.TryOpen(f.Key))) { problem = "Navisworks could not load the file"; }
                }
                catch (Exception ex) { problem = ex.GetType().Name + ": " + ex.Message; }
                if (problem == null) { loaded.Add(f.Key); }
                else { failed.Add(new Dictionary<string, object> { { "path", f.Key }, { "error", problem } }); }
            }

            if (loaded.Count == 0)
            {
                var first = (Dictionary<string, object>)failed[0];
                string msg = "Nothing was loaded: " + first["path"] + ": " + first["error"] + (failed.Count > 1 ? " (" + failed.Count + " files failed)" : "")
                    + (append ? "." : ". Check what Navisworks shows now before going on.");
                Log(model, tool, args, false, "failed", msg);
                throw new RpcException(ErrorCodes.ToolFailed, msg);
            }

            d["applied"] = true;
            d["ok"] = failed.Count == 0;
            d[append ? "appended" : "opened"] = loaded;
            if (failed.Count > 0)
            {
                d["failed"] = failed;
                d["error"] = failed.Count + " of " + files.Count + " file(s) could not be loaded; the others are loaded.";
            }
            IList<object> models = Models(store);
            d["models"] = models;
            d["modelCount"] = models.Count;
            d["note"] = loaded.Count + " file(s) " + (append ? "appended" : "opened") + ". " + NoUndo;
            Warn(d, Log(model, tool, args, false, failed.Count == 0 ? "applied" : "partly_applied", loaded.Count + " loaded, " + failed.Count + " failed"));
            return d;
        }

        /// <summary>Full paths of existing files of a supported type, with their sizes; duplicates dropped.</summary>
        private static IList<KeyValuePair<string, long>> Files(Dictionary<string, object> args, bool append)
        {
            string key = append ? "paths" : "path";
            foreach (string k in args.Keys)
            {
                if (k != key && k != "dry_run") { throw Bad("Unknown argument '" + k + "'. Expected: " + key + ", dry_run."); }
            }

            var given = new List<string>();
            if (append)
            {
                object v;
                var list = args.TryGetValue(key, out v) ? v as List<object> : null;
                if (list == null || list.Count == 0) { throw Bad("'paths' is required: an array of full file paths."); }
                if (list.Count > MaxFiles) { throw Bad("'paths' takes at most " + MaxFiles + " files (got " + list.Count + ")."); }
                foreach (object item in list)
                {
                    var s = item as string;
                    if (string.IsNullOrEmpty(s)) { throw Bad("'paths' must contain file paths only."); }
                    given.Add(s);
                }
            }
            else
            {
                given.Add(ReadArgs.Text(args, key, true));
            }

            var files = new List<KeyValuePair<string, long>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in given)
            {
                if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(path)) { throw Bad("'" + path + "' is not a full path."); }
                if (Array.IndexOf(Extensions, Path.GetExtension(path).ToLowerInvariant()) < 0)
                {
                    throw Bad("'" + path + "' is not an NWC, NWD, NWF, RVT or DWG file.");
                }
                var info = new FileInfo(path);
                if (!info.Exists) { throw Bad("There is no file '" + path + "' on this computer."); }
                if (seen.Add(info.FullName)) { files.Add(new KeyValuePair<string, long>(info.FullName, info.Length)); }
            }
            return files;
        }

        private static string Question(bool append, IList<KeyValuePair<string, long>> files)
        {
            var sb = new StringBuilder();
            sb.Append(append ? "Append " + files.Count + " file(s) to the open document:" : "Replace what is loaded with:").Append('\n');
            for (int i = 0; i < files.Count && i < 10; i++) { sb.Append("  ").Append(files[i].Key).Append('\n'); }
            if (files.Count > 10) { sb.Append("  ... and ").Append(files.Count - 10).Append(" more\n"); }
            sb.Append('\n');
            if (!append) { sb.Append(UnsavedWarning).Append(' '); }
            sb.Append(NoUndo).Append("\n\nContinue?");
            return sb.ToString();
        }

        private static IList<object> Models(IFileStore store)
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
