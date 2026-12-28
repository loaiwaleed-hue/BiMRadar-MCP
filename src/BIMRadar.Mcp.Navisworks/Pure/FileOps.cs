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

    /// <summary>A file Navisworks shows as loaded: a model of the document, or a file node inside one.</summary>
    public sealed class LoadedFile
    {
        /// <summary>A full path, or only a name for a file node that gives no more.</summary>
        public string FileName;
        public string SourceFileName;
        /// <summary>The NWD this file is packed in (it cannot be refreshed there), or null.</summary>
        public string InNwd;
    }

    /// <summary>What update_nwc needs on top of open and append.</summary>
    public interface INwcStore : IFileStore
    {
        /// <summary>Path of the open document itself; empty when it has none.</summary>
        string DocumentFile { get; }
        IList<LoadedFile> LoadedFiles();
        /// <summary>Reloads source files that changed. False when Navisworks refused.</summary>
        bool TryRefresh();
        /// <summary>"Z:" to "\\server\share" for a mapped drive, else null.</summary>
        string ShareOf(string drive);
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

        public const string UpdateName = "update_nwc";

        public const string UpdateDescription =
            "Brings one NWC up to date in the open Navisworks document: refreshes it when it is loaded, else appends it (opens it "
            + "when nothing is open). Never loads it twice. Refused while an NWD is open. dry_run defaults to true. Applying needs "
            + "the switch 'Allow changes to the model'. IRREVERSIBLE: asks the user in Navisworks before a refresh or an append.";

        public static Dictionary<string, object> UpdateSchema()
        {
            Dictionary<string, object> schema = Schema(false);
            var props = (Dictionary<string, object>)schema["properties"];
            props["path"] = new Dictionary<string, object> { { "type", "string" }, { "description", "Full path of the NWC file." } };
            props["dry_run"] = new Dictionary<string, object>
            {
                { "type", "boolean" }, { "default", true }, { "description", "true (default): only say what would be done." }
            };
            return schema;
        }

        private enum Step { Refresh, Append, Open }

        /// <summary>
        /// update_nwc: refresh when the file is loaded, append when it is not, open when nothing is. Same rules as the
        /// other file tools; anything that is not clearly one of the three is refused.
        /// </summary>
        public Dictionary<string, object> Update(INwcStore store, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            bool dryRun = WriteRunner<object>.ParseDryRun(args);
            string model = store.Title;

            string path;
            long bytes;
            Step step;
            try
            {
                foreach (string k in args.Keys)
                {
                    if (k != "path" && k != "dry_run") { throw Bad("Unknown argument '" + k + "'. Expected: path, dry_run."); }
                }
                path = ReadArgs.Text(args, "path", true);
                if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(path)) { throw Bad("'" + path + "' is not a full path."); }
                if (!IsType(path, ".nwc")) { throw Bad("'" + path + "' is not an NWC file."); }
                var info = new FileInfo(path);
                if (!info.Exists) { throw Bad("The NWC file '" + path + "' is not on disk. Export it first, then try again."); }
                path = info.FullName;
                bytes = info.Length;
                step = Decide(store, info);
            }
            catch (RpcException ex)
            {
                Log(model, UpdateName, args, dryRun, "refused", ex.Message);
                throw;
            }

            var warnings = new List<object> { NoUndo };
            if (step == Step.Refresh) { warnings.Add(SaveOps.RefreshWarning); }
            string verb = step == Step.Refresh ? "refresh" : step == Step.Append ? "append" : "open";
            var d = new Dictionary<string, object>
            {
                { "tool", UpdateName }, { "dryRun", dryRun }, { "file", path }, { "bytes", bytes }, { "warnings", warnings }
            };

            string denied = PermissionGate.Check(UpdateName, PermissionLevel.Write, _settings());
            if (dryRun)
            {
                d["action"] = verb;
                d["canApply"] = true;
                d["applyEnabled"] = denied == null;
                d["note"] = "Preview only: nothing was loaded. With dry_run=false BIMRadar would " + verb + " '" + path + "'."
                    + (denied == null ? "" : " Applying is currently disabled: " + denied);
                Warn(d, Log(model, UpdateName, args, true, "preview", verb + " " + path));
                return d;
            }

            if (denied != null)
            {
                Log(model, UpdateName, args, false, "denied", denied);
                throw new RpcException(ErrorCodes.Disabled, denied);
            }

            // As open_file: opening into an empty window loses nothing.
            if (step != Step.Open && !_confirm.Confirm("BIMRadar: confirm irreversible action",
                (step == Step.Refresh ? "Refresh the open document to reload:" : "Append to the open document:") + "\n  " + path + "\n\n"
                + (step == Step.Refresh ? SaveOps.RefreshWarning + " " : "") + NoUndo + "\n\nContinue?"))
            {
                string cancelled = "Cancelled by the user in Navisworks; nothing was loaded.";
                Log(model, UpdateName, args, false, "cancelled", cancelled);
                throw new RpcException(ErrorCodes.ToolFailed, cancelled);
            }

            string problem = null;
            try
            {
                bool ok = step == Step.Refresh ? store.TryRefresh() : step == Step.Append ? store.TryAppend(path) : store.TryOpen(path);
                if (!ok) { problem = "Navisworks reported that it did not succeed."; }
            }
            catch (Exception ex) { problem = ex.GetType().Name + ": " + ex.Message; }
            if (problem != null)
            {
                string msg = "Could not " + verb + " '" + path + "': " + problem + " Check what Navisworks shows now before going on.";
                Log(model, UpdateName, args, false, "failed", msg);
                throw new RpcException(ErrorCodes.ToolFailed, msg);
            }

            string done = step == Step.Refresh ? "refreshed" : step == Step.Append ? "appended" : "opened";
            d["applied"] = true;
            d["action"] = done;
            // Refresh says nothing about single files, so nothing is claimed about what it read.
            d["note"] = step == Step.Refresh
                ? "Refreshed '" + path + "': Navisworks reloads the source files that changed on disk. BIMRadar cannot check that it read the new file."
                : (step == Step.Append ? "Appended '" : "Opened '") + path + "'.";
            Warn(d, Log(model, UpdateName, args, false, "applied", done + " " + path));
            return d;
        }

        private static Step Decide(INwcStore store, FileInfo file)
        {
            if (!store.HasContent) { return Step.Open; }
            string document = store.DocumentFile;
            if (IsType(document, ".nwd"))
            {
                throw new RpcException(ErrorCodes.ToolFailed, "The open document is an NWD ('" + document
                    + "'), which cannot be refreshed. Open the NWF, then try again. Nothing was changed.");
            }

            var loaded = new List<LoadedFile> { new LoadedFile { FileName = document } };
            loaded.AddRange(store.LoadedFiles());
            string target = SamePath.Normal(file.FullName, store.ShareOf);

            bool found = false;
            string other = null;
            LoadedFile packed = null;
            foreach (LoadedFile f in loaded)
            {
                foreach (string name in new[] { f.FileName, f.SourceFileName })
                {
                    if (!IsType(name, ".nwc")) { continue; }
                    bool same = Path.IsPathRooted(name) && string.Equals(SamePath.Normal(name, store.ShareOf), target, StringComparison.OrdinalIgnoreCase);
                    if (same && f.InNwd == null) { found = true; }
                    else if (same || string.Equals(DocumentNames.FileName(name), file.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        if (f.InNwd != null) { packed = f; }
                        else { other = name; }
                    }
                }
            }
            if (packed != null)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "'" + file.Name + "' is already loaded inside the NWD '" + packed.InNwd
                    + "', which cannot be refreshed. Open the NWF that loads the NWC itself. Nothing was changed.");
            }
            if (found) { return Step.Refresh; }
            if (other != null) { throw new RpcException(ErrorCodes.ToolFailed, Unsure(file, other)); }
            return Step.Append;
        }

        /// <summary>The same name is loaded but the path does not tell whether it is this file: say so, never guess.</summary>
        private static string Unsure(FileInfo file, string loaded)
        {
            string looks = "BIMRadar cannot tell whether it is this file";
            if (Path.IsPathRooted(loaded))
            {
                var there = new FileInfo(loaded);
                if (there.Exists)
                {
                    looks = there.Length == file.Length && there.LastWriteTimeUtc == file.LastWriteTimeUtc
                        ? "it has the same size and time, so it may be this file under another path"
                        : "its size or time differs, so it looks like another file";
                }
            }
            return "A file named '" + file.Name + "' is already loaded from '" + loaded + "'; " + looks
                + ". Nothing was changed, so that nothing is loaded twice. Press Refresh in Navisworks, or export over the loaded file, "
                + "or remove it and try again.";
        }

        private static bool IsType(string path, string extension)
        {
            return !string.IsNullOrEmpty(path) && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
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

    /// <summary>One spelling for a Windows path, so two ways of writing it compare equal (ignoring letter case).</summary>
    public static class SamePath
    {
        public static string Normal(string path, Func<string, string> shareOf)
        {
            string p = (path ?? "").Trim().Replace('/', '\\');
            if (p.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase)) { p = "\\\\" + p.Substring(8); }
            else if (p.StartsWith("\\\\?\\", StringComparison.Ordinal)) { p = p.Substring(4); }
            if (p.Length > 2 && p[1] == ':' && shareOf != null)
            {
                string share = shareOf(p.Substring(0, 2));
                if (!string.IsNullOrEmpty(share)) { p = share.TrimEnd('\\') + p.Substring(2); }
            }
            bool unc = p.StartsWith("\\\\", StringComparison.Ordinal);
            var parts = new List<string>();
            int keep = unc ? 2 : 1; // server and share, or the drive: '..' cannot leave them
            foreach (string part in p.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == ".") { continue; }
                if (part == "..") { if (parts.Count > keep) { parts.RemoveAt(parts.Count - 1); } }
                else { parts.Add(part); }
            }
            return (unc ? "\\\\" : "") + string.Join("\\", parts.ToArray());
        }
    }
}
