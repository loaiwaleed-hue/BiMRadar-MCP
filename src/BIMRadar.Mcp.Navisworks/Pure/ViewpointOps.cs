using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>list_viewpoints and go_to_viewpoint (neither changes the document's saved viewpoints).</summary>
    public static class ViewpointQueries
    {
        public static Dictionary<string, object> List(IViewpointStore store, Dictionary<string, object> args)
        {
            List<ViewNode> all = Viewpoints.All(store.Tree());
            PageWindow page = PageWindow.Create(args, all.Count, 100, 500);
            var list = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++) { list.Add(Describe(all[i])); }
            var result = new Dictionary<string, object> { { "viewpoints", list } };
            page.AddTo(result);
            return result;
        }

        public static Dictionary<string, object> GoTo(IViewpointStore store, Dictionary<string, object> args)
        {
            ViewNode node = Viewpoints.Find(store.Tree(), ReadArgs.Text(args, "viewpoint", true));
            store.GoTo(node);
            var result = new Dictionary<string, object> { { "shown", Describe(node) } };
            result["note"] = "Only the view changed, as when the viewpoint is clicked in Navisworks.";
            return result;
        }

        internal static Dictionary<string, object> Describe(ViewNode n)
        {
            var d = new Dictionary<string, object> { { "id", n.Id }, { "name", n.Name }, { "path", n.Path }, { "type", n.KindName } };
            if (n.Kind == ViewKind.Folder) { d["children"] = n.Children.Count; }
            return d;
        }
    }

    /// <summary>What the viewpoint write tools answer.</summary>
    public static class ViewpointResults
    {
        /// <summary>The shared runner promises that Ctrl+Z reverts an applied write; for viewpoints that is not verified.</summary>
        public static Dictionary<string, object> Tidy(Dictionary<string, object> result)
        {
            object applied;
            if (result.TryGetValue("applied", out applied) && Equals(applied, true))
            {
                result["note"] = "Applied as one Navisworks transaction '" + result["undoName"] + "'. " + SaveViewpointOp.UndoNotVerified;
            }
            // The item key of the shared preview is named for Revit elements; here it is the viewpoint path.
            object items;
            if (result.TryGetValue("items", out items) && items is List<object>)
            {
                foreach (object o in (List<object>)items)
                {
                    var d = (Dictionary<string, object>)o;
                    object path;
                    if (!d.TryGetValue("uniqueId", out path)) { continue; }
                    d["viewpoint"] = path;
                    d.Remove("uniqueId");
                    d.Remove("elementId");
                }
            }
            return result;
        }
    }

    /// <summary>save_viewpoint, through the shared WriteRunner (one Navisworks transaction).</summary>
    public sealed class SaveViewpointOp : IWriteOp<IViewpointStore>
    {
        public const string UndoNotVerified =
            "It has not been verified in a live Navisworks that Undo reverts changes to saved viewpoints; check with a copy of the model first.";

        public string Name { get { return "save_viewpoint"; } }
        public string ActionTitle { get { return "Save viewpoint"; } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        public Plan BuildPlan(IViewpointStore store, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            string name = SetPaths.Name(ReadArgs.Text(args, "name", true), "name");
            List<string> folder = SetPaths.Folder(ReadArgs.Text(args, "folder", false));
            bool overwrite = SetArgs.Flag(args, "overwrite");
            string path = string.Join("/", new List<string>(folder) { name });

            IList<ViewNode> existing = Viewpoints.Named(store.Tree(), folder, name);
            var plan = new Plan();
            plan.Items.Add(new PlanItem
            {
                UniqueId = path,
                Label = "viewpoint " + path,
                Before = existing.Count == 0 ? "does not exist" : "existing entry",
                After = (existing.Count == 0 ? "save" : "replace with") + " the current view",
                Error = Viewpoints.Conflict(existing, path, overwrite)
            });
            if (existing.Count > 0 && overwrite) { plan.Warnings.Add("Replacing a viewpoint drops its comments and stored settings."); }
            plan.Warnings.Add(UndoNotVerified);
            plan.State = new object[] { folder, name };
            return plan;
        }

        public Dictionary<string, object> Apply(IViewpointStore store, Plan plan)
        {
            var state = (object[])plan.State;
            var folder = (List<string>)state[0];
            var name = (string)state[1];
            store.SaveCurrentView(folder, name);
            IList<ViewNode> tree = store.Tree();
            Viewpoints.All(tree); // sets the ids
            IList<ViewNode> saved = Viewpoints.Named(tree, folder, name);
            if (saved.Count == 0) { throw new InvalidOperationException("Navisworks did not keep the viewpoint '" + name + "'."); }
            return new Dictionary<string, object> { { "saved", ViewpointQueries.Describe(saved[0]) } };
        }
    }

    /// <summary>
    /// create_clash_viewpoints: one saved viewpoint per clash result or element pair. The user's camera and the
    /// temporary colours are put back afterwards, whatever happens.
    /// </summary>
    public sealed class CreateClashViewpointsOp<T> : IWriteOp<IClashViewStore<T>> where T : class
    {
        public const int MaxViewpoints = 50;
        public const string PairFolder = "BIMRadar pairs";

        public const string ColoursNote =
            "Red (item 1), green (item 2) and the faded rest are TEMPORARY colours. It is not verified that a saved viewpoint "
            + "keeps them; expect it to hold the camera only. The temporary colours and the view are restored afterwards.";

        public const string ColoursCleared = "This removes all temporary colours now on screen, including ones you or another tool set.";

        private readonly IClashStore<T> _clashes;
        private readonly INavisModel<T> _model;
        private readonly PathCache _cache;
        private readonly ScanBudget _budget;

        public CreateClashViewpointsOp(IClashStore<T> clashes, INavisModel<T> model, PathCache cache, ScanBudget budget)
        {
            _clashes = clashes;
            _model = model;
            _cache = cache;
            _budget = budget;
        }

        public string Name { get { return "create_clash_viewpoints"; } }
        public string ActionTitle { get { return "Create clash viewpoints"; } }
        public PermissionLevel Level { get { return PermissionLevel.Write; } }
        public bool Irreversible { get { return false; } }

        private sealed class Entry
        {
            internal List<string> Folder;
            internal string Name;
            internal T Red, Green;
        }

        public Plan BuildPlan(IClashViewStore<T> store, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            object ids, pairs;
            args.TryGetValue("result_ids", out ids);
            args.TryGetValue("pairs", out pairs);
            if ((ids == null) == (pairs == null)) { throw Viewpoints.Bad("Give either 'result_ids' or 'pairs'."); }
            bool overwrite = SetArgs.Flag(args, "overwrite");
            string test = ReadArgs.Text(args, "test", false);
            string folder = ReadArgs.Text(args, "folder", false);

            List<Entry> entries;
            if (ids != null)
            {
                if (folder != null) { throw Viewpoints.Bad("'folder' goes with 'pairs'; clash results are saved in a folder named after their test."); }
                entries = FromResults(args, test);
            }
            else
            {
                // A test given with pairs must exist: the folder takes its real name, also when it was given by id.
                if (folder == null && test != null) { folder = Safe(ClashArgs.FindTest(_clashes.Tests(), test).Name, "Clash test"); }
                entries = FromPairs(pairs as List<object>, folder);
            }

            var plan = new Plan();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IList<ViewNode> tree = store.Tree();
            foreach (Entry e in entries)
            {
                // Two entries of one call never share a name, or the second would replace the first.
                string name = e.Name;
                for (int n = 2; !used.Add(PathOf(e.Folder, name)); n++) { name = e.Name + " (" + n.ToString(CultureInfo.InvariantCulture) + ")"; }
                e.Name = name;
                string path = PathOf(e.Folder, name);
                IList<ViewNode> existing = Viewpoints.Named(tree, e.Folder, name);
                string error = e.Red == null || e.Green == null ? "An item of this clash is no longer in the model."
                    : Viewpoints.Conflict(existing, path, overwrite);
                plan.Items.Add(new PlanItem
                {
                    UniqueId = path,
                    Label = "viewpoint " + path,
                    Before = existing.Count == 0 ? "does not exist" : "existing entry",
                    After = existing.Count == 0 ? "create" : "replace",
                    Error = error,
                    State = e
                });
            }
            plan.Warnings.Add(ColoursNote);
            plan.Warnings.Add(ColoursCleared);
            plan.Warnings.Add(SaveViewpointOp.UndoNotVerified);
            return plan;
        }

        public Dictionary<string, object> Apply(IClashViewStore<T> store, Plan plan)
        {
            var saved = new List<object>();
            var failed = new List<object>();
            string restoreProblem = null;
            object view = store.CaptureView(); // before anything moves: if this fails, nothing has been touched
            try
            {
                foreach (PlanItem item in plan.Items)
                {
                    var e = (Entry)item.State;
                    string problem;
                    try
                    {
                        problem = store.Show(new[] { e.Red }, new[] { e.Green });
                        if (problem == null) { store.SaveCurrentView(e.Folder, e.Name); }
                    }
                    catch (Exception ex) { problem = ex.Message; }
                    if (problem == null) { saved.Add(PathOf(e.Folder, e.Name)); }
                    else { failed.Add(new Dictionary<string, object> { { "viewpoint", PathOf(e.Folder, e.Name) }, { "error", problem } }); }
                }
            }
            finally
            {
                // Each on its own: a failure of one must not skip the other or hide the first error.
                try { store.ClearColours(); }
                catch (Exception ex) { restoreProblem = "The temporary colours could not be removed (" + ex.Message + "); use Reset All."; }
                try { store.RestoreView(view); }
                catch (Exception ex) { restoreProblem = (restoreProblem == null ? "" : restoreProblem + " ") + "The view could not be restored: " + ex.Message; }
            }
            if (saved.Count == 0)
            {
                throw new InvalidOperationException("No viewpoint was saved: " + ((Dictionary<string, object>)failed[0])["error"]
                    + (restoreProblem == null ? "" : " " + restoreProblem));
            }
            var result = new Dictionary<string, object> { { "ok", failed.Count == 0 }, { "saved", saved }, { "coloursStored", "not verified" } };
            if (failed.Count > 0) { result["failed"] = failed; }
            if (restoreProblem != null) { result["restoreWarning"] = restoreProblem; }
            return result;
        }

        private List<Entry> FromResults(Dictionary<string, object> args, string test)
        {
            IList<string> ids = ClashArgs.ResultIds(args);
            Cap(ids.Count, "result_ids");
            IList<ClashTestEntry> tests = _clashes.Tests();
            if (test != null) { tests = new List<ClashTestEntry> { ClashArgs.FindTest(tests, test) }; }
            var entries = new List<Entry>();
            foreach (var found in ClashArgs.FindResults(_clashes, tests, ids))
            {
                ClashDetails<T> d = _clashes.Details(found.Value);
                entries.Add(new Entry
                {
                    Folder = new List<string> { Safe(found.Key.Name, "Clash test") },
                    Name = Safe(found.Value.Name, "Clash"),
                    Red = d.Item1,
                    Green = d.Item2
                });
            }
            return entries;
        }

        private List<Entry> FromPairs(List<object> pairs, string folder)
        {
            if (pairs == null || pairs.Count == 0) { throw Viewpoints.Bad("'pairs' must be a non-empty array of {item1, item2}."); }
            Cap(pairs.Count, "pairs");
            List<string> at = SetPaths.Folder(folder);
            if (at.Count == 0) { at.Add(PairFolder); }
            var wanted = new List<string>();
            foreach (object o in pairs)
            {
                var pair = o as Dictionary<string, object>;
                if (pair == null) { throw Viewpoints.Bad("'pairs' must contain objects {item1, item2}."); }
                wanted.Add(ReadArgs.Text(pair, "item1", true));
                wanted.Add(ReadArgs.Text(pair, "item2", true));
            }
            IList<Located<T>> items = new ItemLocator<T>(_model, _cache).Resolve(wanted, _budget);
            var entries = new List<Entry>();
            for (int i = 0; i + 1 < items.Count; i += 2)
            {
                T red = items[i].Item, green = items[i + 1].Item;
                string name = Safe(_model.DisplayName(red), "Item") + " - " + Safe(_model.DisplayName(green), "Item");
                entries.Add(new Entry { Folder = at, Name = Safe(name, "Pair"), Red = red, Green = green });
            }
            return entries;
        }

        private static void Cap(int count, string argument)
        {
            if (count > MaxViewpoints) { throw Viewpoints.Bad("'" + argument + "' takes at most " + MaxViewpoints + " (got " + count + ")."); }
        }

        /// <summary>A host name as a viewpoint or folder name: no '/', no control characters, not too long.</summary>
        private static string Safe(string name, string fallback)
        {
            var chars = (name ?? "").ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] == '/' || char.IsControl(chars[i])) { chars[i] = '-'; }
            }
            string s = new string(chars).Trim();
            if (s.Length > 150) { s = s.Substring(0, 150).Trim(); }
            return s.Length == 0 ? fallback : s;
        }

        private static string PathOf(IList<string> folder, string name) { return string.Join("/", new List<string>(folder) { name }); }
    }
}
