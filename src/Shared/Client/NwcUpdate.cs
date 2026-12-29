using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BIMRadar.Mcp.Shared.Matrix;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Why the user has to choose the NWC file again.</summary>
    internal enum NwcAsk { No, FirstTime, ViewGone, FolderGone }

    /// <summary>The questions and texts of 'Update Navisworks' in Revit. Pure, unit-tested.</summary>
    internal static class NwcRules
    {
        internal static NwcAsk WhetherToChoose(MatrixRecent recent, Func<string, bool> viewExists, Func<string, bool> folderExists)
        {
            if (string.IsNullOrEmpty(recent.NwcFile)) { return NwcAsk.FirstTime; }
            if (!folderExists(Path.GetDirectoryName(recent.NwcFile))) { return NwcAsk.FolderGone; }
            if (recent.NwcView != null && !viewExists(recent.NwcView)) { return NwcAsk.ViewGone; }
            return NwcAsk.No;
        }

        internal static string WhyText(NwcAsk why, MatrixRecent recent)
        {
            if (why == NwcAsk.ViewGone) { return "The 3D view '" + recent.NwcViewName + "' is not in the model any more. Choose again what to export."; }
            if (why == NwcAsk.FolderGone) { return "The folder of '" + recent.NwcFile + "' cannot be reached. Choose the NWC file again."; }
            return null;
        }

        /// <summary>Asked once per model and file, before an existing file is replaced for the first time.</summary>
        internal static bool MustConfirm(MatrixRecent recent, string target, bool exists)
        {
            return exists && !string.Equals(recent.NwcConfirmed, target, StringComparison.OrdinalIgnoreCase);
        }

        internal static string ConfirmText(string target, DateTime lastWrite)
        {
            return target + "\nLast changed: " + lastWrite.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                + "\n\nThe file is replaced by a new export of this model. This cannot be undone. BIMRadar asks this once for this file.";
        }

        /// <summary>Of the rows the user chose by hand, those whose element is not what the model holds. A null current value is nothing or several values.</summary>
        internal static int NotFilled(IEnumerable<KeyValuePair<string, string>> currentAndChosen)
        {
            int n = 0;
            foreach (KeyValuePair<string, string> row in currentAndChosen) { if (!string.Equals(row.Key, row.Value, StringComparison.Ordinal)) { n++; } }
            return n;
        }

        internal static string NotFilledText(int rows)
        {
            return "What you chose here for " + rows + " row(s) is not in the model. The export takes the model as it is, and this window "
                + "closes without keeping those choices. Filling is optional.";
        }

        /// <summary>
        /// The call of export_nwc. The settings saved for the model are passed on; without any, the tool's defaults apply.
        /// </summary>
        internal static Dictionary<string, object> ExportArguments(string folder, string target, long? viewId, bool links = false, NwcSettings settings = null)
        {
            var args = new Dictionary<string, object>
            {
                { "folder", folder }, { "file_name", Path.GetFileName(target) }, { "scope", viewId.HasValue ? "view" : "model" }, { "dry_run", false }
            };
            if (viewId.HasValue) { args["view_id"] = viewId.Value; }
            if (links) { args["export_links"] = true; }
            if (settings != null) { settings.Apply(args); }
            return args;
        }
    }

    /// <summary>The file operations of a replacement; virtual so that a test can make any step fail.</summary>
    internal class NwcFiles
    {
        internal virtual bool Exists(string path) { return File.Exists(path); }

        /// <summary>Size and time, to see whether a failed write touched the file.</summary>
        internal virtual string Stamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length + " " + info.LastWriteTimeUtc.Ticks : "";
        }

        /// <summary>Never replaces a file.</summary>
        internal virtual void Copy(string from, string to) { File.Copy(from, to, false); }

        internal virtual void Move(string from, string to) { File.Move(from, to); }

        /// <summary>Writes the content into the file that is there, as the exporter itself does.</summary>
        internal virtual void WriteOver(string from, string to)
        {
            using (var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = new FileStream(to, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                target.SetLength(0);
                source.CopyTo(target);
            }
            File.SetLastWriteTimeUtc(to, DateTime.UtcNow);
        }

        internal virtual void Delete(string path) { File.Delete(path); }

        internal virtual void DeleteFolder(string path) { if (Directory.Exists(path)) { Directory.Delete(path, true); } }
    }

    internal sealed class NwcResult
    {
        internal bool Done;
        internal string Message;
    }

    /// <summary>
    /// Export to a temporary folder next to the target, then put the new content into the old file. The content is copied
    /// into the file and not renamed over it: writing into the free file is what was tried live with Navisworks. A backup
    /// is kept until the copy succeeded.
    /// </summary>
    internal static class NwcReplace
    {
        /// <param name="export">Exports into the given folder and returns the file it wrote; throws when it cannot.</param>
        /// <param name="id">Makes the names of the temporary folder and the backup unique.</param>
        internal static NwcResult Run(NwcFiles files, string target, Func<string, string> export, string id)
        {
            string blocked = Blocked(files, target);
            if (blocked != null) { return Failed(blocked); }
            bool existed = files.Exists(target);
            string temporary = Path.Combine(Path.GetDirectoryName(target), "bimradar-export-" + id);
            try
            {
                string written;
                try { written = export(temporary); }
                catch (Exception ex) { return Failed("The export failed" + (existed ? "; the old file is unchanged" : "") + ".\n" + ex.Message); }
                if (written == null || !files.Exists(written)) { return Failed("The export wrote no file" + (existed ? "; the old file is unchanged" : "") + "."); }
                if (existed && files.Exists(target)) { return Overwrite(files, written, target, id); }
                try { files.Move(written, target); }
                catch (Exception ex) { return Failed("The export worked, but the file could not be put at '" + target + "': " + ex.Message); }
                return Exported(target);
            }
            finally
            {
                try { files.DeleteFolder(temporary); }
                catch (Exception) { } // a left-over folder does no harm
            }
        }

        /// <summary>Null, or why nothing may be exported over the file (the same check as export_nwc).</summary>
        internal static string Blocked(NwcFiles files, string target)
        {
            var plan = new ExportFilePlan { Folder = Path.GetDirectoryName(target) };
            plan.Files.Add(new PlannedFile { Path = target, Exists = files.Exists(target) });
            return ExportPlanner.CheckNwcWritable(plan);
        }

        private static NwcResult Overwrite(NwcFiles files, string written, string target, string id)
        {
            string backup = target + "." + id + ".bak";
            string before;
            try
            {
                before = files.Stamp(target);
                files.Copy(target, backup);
            }
            catch (Exception ex) { return Failed("No backup of the old file could be made, so it was not replaced: " + ex.Message); }
            try { files.WriteOver(written, target); }
            catch (Exception ex)
            {
                string why = "The new file could not be written over the old one: " + ex.Message;
                try
                {
                    if (files.Stamp(target) != before) { files.WriteOver(backup, target); }
                }
                catch (Exception restore)
                {
                    return Failed(why + "\n\nThe old file could not be put back either (" + restore.Message + "). It is saved here:\n" + backup
                        + "\nClose Navisworks and rename it to the NWC name.");
                }
                Tidy(files, backup);
                return Failed(why + "\nThe old file is unchanged.");
            }
            Tidy(files, backup);
            return Exported(target);
        }

        private static void Tidy(NwcFiles files, string backup)
        {
            try { files.Delete(backup); }
            catch (Exception) { } // a left-over backup does no harm
        }

        private static NwcResult Exported(string target) { return new NwcResult { Done = true, Message = "Exported: " + target }; }

        private static NwcResult Failed(string message) { return new NwcResult { Message = message }; }
    }
}
