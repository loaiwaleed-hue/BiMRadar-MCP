using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>
    /// One folder of routines: <c>&lt;root&gt;\&lt;id&gt;\routine.json</c> and <c>code.cs</c>. Revit-free. Reads never throw (a broken routine becomes an entry with an error);
    /// writes throw <see cref="RoutineException"/> with a message to show. Anything removed or replaced goes to <c>&lt;root&gt;\.trash</c>, never into the void.
    /// </summary>
    public sealed class RoutineStore
    {
        public const string MetaFile = "routine.json";
        public const string CodeFile = "code.cs";
        public const string TrashFolder = ".trash";
        public const string Personal = "personal";
        public const string Team = "team";

        private readonly string _root;
        private readonly string _label;
        private readonly bool _createRoot;
        private readonly Func<DateTime> _utcNow;

        /// <param name="label">"personal" or "team": shown to the user and accepted as the 'store' argument.</param>
        /// <param name="createRoot">The personal store is created on first use; a team folder must already exist (we never invent a shared folder).</param>
        public RoutineStore(string root, string label, bool createRoot, Func<DateTime> utcNow)
        {
            _root = root;
            _label = label;
            _createRoot = createRoot;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public string Root { get { return _root; } }
        public string Label { get { return _label; } }

        /// <summary>%APPDATA%\BIMRadar\Mcp\routines</summary>
        public static string DefaultPersonalRoot()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "BIMRadar", "Mcp", "routines");
        }

        public bool RootExists { get { try { return Directory.Exists(_root); } catch (Exception) { return false; } } }

        // ---------------------------------------------------------------- write access

        /// <summary>
        /// Can routines be written here right now? Tries to create and delete a small file in the folder (file attributes lie on network shares,
        /// so asking the file system is the only reliable test). Never throws, never leaves a file behind. Null reason = writable.
        /// </summary>
        public bool IsWritable(out string reason)
        {
            reason = null;
            try
            {
                if (!Directory.Exists(_root))
                {
                    if (!_createRoot) { reason = "the folder does not exist: " + _root; return false; }
                    Directory.CreateDirectory(_root);
                }
                string probe = Path.Combine(_root, ".write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception ex)
            {
                reason = "no write access to " + _root + " (" + ex.GetType().Name + ")";
                return false;
            }
        }

        public bool IsWritable() { string r; return IsWritable(out r); }

        // ---------------------------------------------------------------- paths

        /// <summary>The routine's folder. The id must be a valid slug; the result is checked to be a direct child of the root.</summary>
        public string FolderFor(string id)
        {
            string problem = RoutineValidation.SlugProblem(id);
            if (problem != null) { throw new RoutineException("not a valid routine id: " + problem); }
            string full = Path.GetFullPath(Path.Combine(_root, id));
            string rootFull = Path.GetFullPath(_root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string parent = Path.GetDirectoryName(full);
            if (parent == null || !string.Equals(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), rootFull, StringComparison.OrdinalIgnoreCase))
            {
                throw new RoutineException("not a valid routine id (it would leave the routines folder)");
            }
            return full;
        }

        // ---------------------------------------------------------------- read

        public IList<RoutineEntry> List()
        {
            var list = new List<RoutineEntry>();
            string[] dirs;
            try
            {
                if (!Directory.Exists(_root)) { return list; }
                dirs = Directory.GetDirectories(_root);
            }
            catch (Exception) { return list; }
            bool writable = IsWritable();
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith(".", StringComparison.Ordinal)) { continue; }   // .trash, .tmp-* work folders
                if (IsRecipeContainer(dir, name)) { continue; }
                RoutineEntry e = ReadFolder(dir, name);
                e.StoreWritable = writable;
                list.Add(e);
            }
            return list;
        }

        /// <summary>One routine by id; null when there is no folder of that name. A damaged routine comes back with Error set.</summary>
        public RoutineEntry Read(string id)
        {
            string dir = FolderFor(id);
            if (!Directory.Exists(dir) || IsRecipeContainer(dir, id)) { return null; }
            RoutineEntry e = ReadFolder(dir, id);
            e.StoreWritable = IsWritable();
            return e;
        }

        /// <summary>A team folder also holds "recipes" (docs/decisions/N2-sets-clash-recipes.md): not a routine.</summary>
        private static bool IsRecipeContainer(string dir, string name)
        {
            return string.Equals(name, Recipes.RecipeStore.FolderName, StringComparison.OrdinalIgnoreCase)
                && !File.Exists(Path.Combine(dir, MetaFile)) && !File.Exists(Path.Combine(dir, CodeFile));
        }

        private RoutineEntry ReadFolder(string dir, string name)
        {
            var e = new RoutineEntry { Store = _label, Id = name, Folder = dir };
            try
            {
                string slugProblem = RoutineValidation.SlugProblem(name);
                if (slugProblem != null) { e.Error = "folder name is not a valid routine id: " + slugProblem; return e; }

                string meta = Path.Combine(dir, MetaFile);
                string codePath = Path.Combine(dir, CodeFile);
                if (!File.Exists(meta)) { e.Error = MetaFile + " is missing"; return e; }
                if (!File.Exists(codePath)) { e.Error = CodeFile + " is missing"; return e; }

                RoutineDefinition d = RoutineJson.FromJson(File.ReadAllText(meta, Encoding.UTF8), File.ReadAllText(codePath, Encoding.UTF8));
                if (!string.Equals(d.Id, name, StringComparison.Ordinal)) { e.Error = "the id in " + MetaFile + " ('" + d.Id + "') does not match the folder name '" + name + "'"; return e; }
                List<string> problems = RoutineValidation.Validate(d);
                if (problems.Count > 0) { e.Error = string.Join("; ", problems.ToArray()); return e; }
                e.Definition = d;
            }
            catch (RoutineException ex) { e.Error = ex.Message; }
            catch (Exception ex) { e.Error = "could not be read (" + ex.GetType().Name + ": " + ex.Message + ")"; }
            return e;
        }

        // ---------------------------------------------------------------- save

        /// <summary>
        /// Writes the routine as a new folder next to the final one and swaps it in with a rename, so a crash or a full disk never leaves half a routine.
        /// An existing routine is only replaced when <paramref name="overwrite"/> is true; the replaced version is kept in .trash. Created is kept, Updated is set to now.
        /// </summary>
        public RoutineEntry Save(RoutineDefinition d, bool overwrite)
        {
            List<string> problems = RoutineValidation.Validate(d);
            if (problems.Count > 0) { throw new RoutineException("the routine is not valid: " + string.Join("; ", problems.ToArray())); }

            string reason;
            if (!IsWritable(out reason)) { throw new RoutineException("the " + _label + " routines store is read-only: " + reason); }

            string dest = FolderFor(d.Id);
            bool exists = Directory.Exists(dest);
            if (exists && IsRecipeContainer(dest, d.Id)) { throw new RoutineException("the id '" + d.Id + "' is taken by the folder that holds the recipes; choose another id"); }
            if (exists && !overwrite)
            {
                throw new RoutineException("a routine with the id '" + d.Id + "' already exists in the " + _label + " store. Use overwrite=true to replace it (the old version is kept in " + TrashFolder + ").");
            }

            string now = RoutineValidation.Timestamp(_utcNow());
            string created = null;
            if (exists)
            {
                RoutineEntry old = ReadFolder(dest, d.Id);
                if (old.Definition != null && RoutineValidation.IsTimestamp(old.Definition.Created)) { created = old.Definition.Created; }
            }
            d.FormatVersion = RoutineDefinition.CurrentFormat;
            d.Created = created ?? (RoutineValidation.IsTimestamp(d.Created) ? d.Created : now);
            d.Updated = now;

            string temp = Path.Combine(_root, ".tmp-" + Guid.NewGuid().ToString("N"));
            var utf8 = new UTF8Encoding(false);
            try
            {
                Directory.CreateDirectory(temp);
                File.WriteAllText(Path.Combine(temp, MetaFile), RoutineJson.ToJson(d), utf8);
                File.WriteAllText(Path.Combine(temp, CodeFile), d.Code, utf8);

                string backup = null;
                if (exists)
                {
                    backup = UniqueTrashPath(d.Id, "replaced");
                    Directory.CreateDirectory(Path.GetDirectoryName(backup));
                    Directory.Move(dest, backup);
                }
                try { Directory.Move(temp, dest); }
                catch (Exception)
                {
                    if (backup != null) { try { Directory.Move(backup, dest); } catch (Exception) { /* the old version stays in .trash */ } }
                    throw;
                }
            }
            catch (RoutineException) { throw; }
            catch (Exception ex)
            {
                throw new RoutineException("the routine could not be saved (" + ex.GetType().Name + ": " + ex.Message + "). Nothing was changed.");
            }
            finally
            {
                try { if (Directory.Exists(temp)) { Directory.Delete(temp, true); } } catch (Exception) { }
            }

            RoutineEntry saved = ReadFolder(dest, d.Id);
            saved.StoreWritable = true;
            return saved;
        }

        // ---------------------------------------------------------------- delete

        /// <summary>Moves the routine's folder to .trash\&lt;id&gt;-&lt;timestamp&gt;. Returns the new path. Nothing is hard-deleted.</summary>
        public string MoveToTrash(string id)
        {
            string dest = FolderFor(id);
            if (!Directory.Exists(dest) || IsRecipeContainer(dest, id)) { throw new RoutineException("there is no routine '" + id + "' in the " + _label + " store"); }
            string reason;
            if (!IsWritable(out reason)) { throw new RoutineException("the " + _label + " routines store is read-only: " + reason); }
            string target = UniqueTrashPath(id, "deleted");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                Directory.Move(dest, target);
            }
            catch (Exception ex)
            {
                throw new RoutineException("the routine could not be moved to the trash (" + ex.GetType().Name + ": " + ex.Message + "). It was not deleted.");
            }
            return target;
        }

        private string UniqueTrashPath(string id, string kind)
        {
            string stamp = _utcNow().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            string trash = Path.Combine(_root, TrashFolder);
            string path = Path.Combine(trash, id + "-" + stamp);
            int n = 1;
            while (Directory.Exists(path)) { path = Path.Combine(trash, id + "-" + stamp + "-" + (++n)); }
            return path;
        }
    }

    /// <summary>The personal store plus the optional team store, with the rule that neither ever hides the other.</summary>
    public sealed class RoutineCatalog
    {
        private readonly RoutineStore _personal;
        private readonly RoutineStore _team;
        private readonly string _teamProblem;

        public RoutineCatalog(RoutineStore personal, RoutineStore team, string teamProblem)
        {
            _personal = personal;
            _team = team;
            _teamProblem = teamProblem;
        }

        /// <summary>Stores from the settings: personal at the default place (or <paramref name="personalRoot"/>), team from teamRoutinesFolder when set.</summary>
        public static RoutineCatalog FromSettings(McpSettings settings, string personalRoot, Func<DateTime> utcNow)
        {
            var personal = new RoutineStore(personalRoot ?? RoutineStore.DefaultPersonalRoot(), RoutineStore.Personal, true, utcNow);
            RoutineStore team = null;
            string problem = settings != null ? settings.TeamFolderProblem : null;
            if (settings != null && !string.IsNullOrEmpty(settings.TeamRoutinesFolder))
            {
                team = new RoutineStore(settings.TeamRoutinesFolder, RoutineStore.Team, false, utcNow);
            }
            return new RoutineCatalog(personal, team, problem);
        }

        public RoutineStore Personal { get { return _personal; } }
        public RoutineStore TeamStore { get { return _team; } }
        public bool HasTeam { get { return _team != null; } }

        public RoutineStore StoreByName(string name)
        {
            if (string.Equals(name, RoutineStore.Personal, StringComparison.OrdinalIgnoreCase)) { return _personal; }
            if (string.Equals(name, RoutineStore.Team, StringComparison.OrdinalIgnoreCase))
            {
                if (_team == null) { throw new RoutineException("no team routines folder is set: set it in " + Switches.Where); }
                return _team;
            }
            throw new RoutineException("store must be 'personal' or 'team' (got '" + name + "')");
        }

        /// <summary>Messages about the stores themselves (team folder missing, unreadable setting). Empty when everything is fine.</summary>
        public IList<string> Notes()
        {
            var notes = new List<string>();
            if (_teamProblem != null) { notes.Add(_teamProblem); }
            if (_team != null && !_team.RootExists) { notes.Add("the team routines folder was not found: " + _team.Root); }
            return notes;
        }

        /// <summary>Every routine of both stores, personal first. The same id in both stores is listed twice, once per store: nothing overrides anything.</summary>
        public IList<RoutineEntry> List()
        {
            var all = new List<RoutineEntry>();
            all.AddRange(_personal.List());
            if (_team != null) { all.AddRange(_team.List()); }
            all.Sort((a, b) =>
            {
                int c = string.Compare(a.Definition != null ? a.Definition.GroupOrDefault : "~", b.Definition != null ? b.Definition.GroupOrDefault : "~", StringComparison.OrdinalIgnoreCase);
                if (c != 0) { return c; }
                c = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) { return c; }
                return string.Compare(a.Store, b.Store, StringComparison.Ordinal);
            });
            return all;
        }

        /// <summary>
        /// Finds a routine. With a store name, only that store. Without one, the id must exist in exactly one store; if both have it the caller must say which
        /// (an exception names both). Returns null when not found.
        /// </summary>
        public RoutineEntry Find(string id, string store)
        {
            if (!string.IsNullOrEmpty(store)) { return StoreByName(store).Read(id); }
            RoutineEntry p = _personal.Read(id);
            RoutineEntry t = _team != null ? _team.Read(id) : null;
            if (p != null && t != null)
            {
                throw new RoutineException("a routine '" + id + "' exists in both the personal and the team store: say which one with store='personal' or store='team'");
            }
            return p ?? t;
        }
    }
}
