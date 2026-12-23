using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Recipes
{
    public sealed class RecipeEntry
    {
        public string Store;
        public string Id;
        public RecipeDefinition Definition;   // null when Error is set
        public string Error;
    }

    /// <summary>
    /// One folder of recipes, <c>&lt;root&gt;\&lt;id&gt;\recipe.json</c>, with the routine store's rules: validated ids, a new
    /// folder swapped in by rename, replaced and deleted versions kept in .trash.
    /// </summary>
    public sealed class RecipeStore
    {
        public const string FileName = "recipe.json";
        public const string FolderName = "recipes";

        private readonly string _root;
        private readonly Func<DateTime> _utcNow;
        /// <summary>The team folder itself: recipes are only created inside it when it exists.</summary>
        private readonly string _mustExist;

        public RecipeStore(string root, string label, string mustExist, Func<DateTime> utcNow)
        {
            _root = root;
            Label = label;
            _mustExist = mustExist;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public string Label { get; private set; }
        public string Root { get { return _root; } }

        public string FolderFor(string id)
        {
            string problem = RoutineValidation.SlugProblem(id);
            if (problem != null) { throw new RecipeException("not a valid recipe id: " + problem); }
            string full = Path.GetFullPath(Path.Combine(_root, id));
            string parent = Path.GetDirectoryName(full);
            if (parent == null || !string.Equals(parent.TrimEnd('\\', '/'), Path.GetFullPath(_root).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                throw new RecipeException("not a valid recipe id (it would leave the recipes folder)");
            }
            return full;
        }

        public IList<RecipeEntry> List()
        {
            var list = new List<RecipeEntry>();
            string[] dirs;
            try
            {
                if (!Directory.Exists(_root)) { return list; }
                dirs = Directory.GetDirectories(_root);
            }
            catch (Exception) { return list; }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (!name.StartsWith(".", StringComparison.Ordinal)) { list.Add(ReadFolder(dir, name)); }
            }
            return list;
        }

        /// <summary>Null when there is no folder of that name.</summary>
        public RecipeEntry Read(string id)
        {
            string dir = FolderFor(id);
            return Directory.Exists(dir) ? ReadFolder(dir, id) : null;
        }

        private RecipeEntry ReadFolder(string dir, string name)
        {
            var e = new RecipeEntry { Store = Label, Id = name };
            try
            {
                string slug = RoutineValidation.SlugProblem(name);
                if (slug != null) { e.Error = "folder name is not a valid recipe id: " + slug; return e; }
                var file = new FileInfo(Path.Combine(dir, FileName));
                if (!file.Exists) { e.Error = FileName + " is missing"; return e; }
                if (file.Length > RecipeValidation.MaxJsonChars * 4L) { e.Error = FileName + " is too large"; return e; }
                RecipeDefinition d = RecipeJson.FromJson(File.ReadAllText(file.FullName, Encoding.UTF8));
                if (!string.Equals(d.Id, name, StringComparison.Ordinal)) { e.Error = "the id in " + FileName + " does not match the folder name"; return e; }
                List<string> problems = RecipeValidation.Validate(d);
                if (problems.Count > 0) { e.Error = string.Join("; ", problems.ToArray()); return e; }
                e.Definition = d;
            }
            catch (RecipeException ex) { e.Error = ex.Message; }
            catch (Exception ex) { e.Error = "could not be read (" + ex.GetType().Name + ": " + ex.Message + ")"; }
            return e;
        }

        public RecipeEntry Save(RecipeDefinition d, bool overwrite)
        {
            List<string> problems = RecipeValidation.Validate(d);
            if (problems.Count > 0) { throw new RecipeException("the recipe is not valid: " + string.Join("; ", problems.ToArray())); }
            if (_mustExist != null && !Directory.Exists(_mustExist)) { throw new RecipeException("the team folder was not found: " + _mustExist); }
            string dest = FolderFor(d.Id);
            bool exists = Directory.Exists(dest);
            if (exists && !overwrite)
            {
                throw new RecipeException("a recipe '" + d.Id + "' already exists in the " + Label + " store. Use overwrite=true to replace it (the old version is kept in .trash).");
            }

            string now = RoutineValidation.Timestamp(_utcNow());
            RecipeEntry old = exists ? ReadFolder(dest, d.Id) : null;
            d.FormatVersion = RecipeDefinition.CurrentFormat;
            d.Created = old != null && old.Definition != null && RoutineValidation.IsTimestamp(old.Definition.Created) ? old.Definition.Created : now;
            d.Updated = now;

            string temp = Path.Combine(_root, ".tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temp);
                File.WriteAllText(Path.Combine(temp, FileName), RecipeJson.ToJson(d), new UTF8Encoding(false));
                string backup = null;
                if (exists)
                {
                    backup = TrashPath(d.Id);
                    Directory.Move(dest, backup);
                }
                try { Directory.Move(temp, dest); }
                catch (Exception)
                {
                    if (backup != null) { try { Directory.Move(backup, dest); } catch (Exception) { /* stays in .trash */ } }
                    throw;
                }
            }
            catch (Exception ex)
            {
                throw new RecipeException("the recipe could not be saved (" + ex.GetType().Name + ": " + ex.Message + "). Nothing was changed.");
            }
            finally
            {
                try { if (Directory.Exists(temp)) { Directory.Delete(temp, true); } } catch (Exception) { }
            }
            return ReadFolder(dest, d.Id);
        }

        /// <summary>Moves the recipe to .trash and returns where it went.</summary>
        public string MoveToTrash(string id)
        {
            string dir = FolderFor(id);
            if (!Directory.Exists(dir)) { throw new RecipeException("there is no recipe '" + id + "' in the " + Label + " store"); }
            try
            {
                string target = TrashPath(id);
                Directory.Move(dir, target);
                return target;
            }
            catch (Exception ex)
            {
                throw new RecipeException("the recipe could not be moved to the trash (" + ex.GetType().Name + ": " + ex.Message + "). It was not deleted.");
            }
        }

        private string TrashPath(string id)
        {
            string trash = Path.Combine(_root, RoutineStore.TrashFolder);
            Directory.CreateDirectory(trash);
            string stamp = _utcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string path = Path.Combine(trash, id + "-" + stamp);
            for (int n = 2; Directory.Exists(path); n++) { path = Path.Combine(trash, id + "-" + stamp + "-" + n); }
            return path;
        }
    }

    /// <summary>Personal and team recipes, beside the routines; neither store hides the other.</summary>
    public sealed class RecipeCatalog
    {
        public RecipeStore Personal { get; private set; }
        /// <summary>Null when no team folder is set.</summary>
        public RecipeStore Team { get; private set; }

        public RecipeCatalog(RecipeStore personal, RecipeStore team)
        {
            Personal = personal;
            Team = team;
        }

        /// <summary>
        /// Personal: the "recipes" folder next to the personal routines. Team: "recipes" INSIDE teamRoutinesFolder, so
        /// nothing is written outside the folder the user chose.
        /// </summary>
        public static RecipeCatalog FromSettings(McpSettings settings, string personalRoutinesRoot, Func<DateTime> utcNow)
        {
            string routines = personalRoutinesRoot ?? RoutineStore.DefaultPersonalRoot();
            var personal = new RecipeStore(Path.Combine(Path.GetDirectoryName(routines), RecipeStore.FolderName),
                RoutineStore.Personal, null, utcNow);
            RecipeStore team = null;
            if (settings != null && !string.IsNullOrEmpty(settings.TeamRoutinesFolder))
            {
                team = new RecipeStore(Path.Combine(settings.TeamRoutinesFolder, RecipeStore.FolderName), RoutineStore.Team,
                    settings.TeamRoutinesFolder, utcNow);
            }
            return new RecipeCatalog(personal, team);
        }

        public RecipeStore StoreByName(string name)
        {
            if (string.Equals(name, RoutineStore.Personal, StringComparison.OrdinalIgnoreCase)) { return Personal; }
            if (string.Equals(name, RoutineStore.Team, StringComparison.OrdinalIgnoreCase))
            {
                if (Team == null) { throw new RecipeException("no team routines folder is set: set it in " + Switches.Where); }
                return Team;
            }
            throw new RecipeException("store must be 'personal' or 'team'");
        }

        public IList<RecipeEntry> List()
        {
            var all = new List<RecipeEntry>(Personal.List());
            if (Team != null) { all.AddRange(Team.List()); }
            return all;
        }

        /// <summary>Null when not found; an id present in both stores needs the store named.</summary>
        public RecipeEntry Find(string id, string store)
        {
            if (!string.IsNullOrEmpty(store)) { return StoreByName(store).Read(id); }
            RecipeEntry p = Personal.Read(id);
            RecipeEntry t = Team != null ? Team.Read(id) : null;
            if (p != null && t != null)
            {
                throw new RecipeException("a recipe '" + id + "' exists in both stores: say which one with store='personal' or store='team'");
            }
            return p ?? t;
        }
    }
}
