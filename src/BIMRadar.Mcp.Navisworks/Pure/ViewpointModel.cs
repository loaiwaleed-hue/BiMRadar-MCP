using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    public enum ViewKind { Folder, Viewpoint, Other }

    /// <summary>One entry of the Saved Viewpoints window.</summary>
    public sealed class ViewNode
    {
        public string Name;
        public ViewKind Kind;
        /// <summary>Guid.Empty when the host gives none.</summary>
        public Guid Guid;
        /// <summary>Names of the folders above this entry, top first.</summary>
        public List<string> Folder = new List<string>();
        /// <summary>Child index at every level, top first. Valid until the viewpoints are edited.</summary>
        public int[] IndexPath = new int[0];
        public List<ViewNode> Children = new List<ViewNode>();
        /// <summary>Set by <see cref="Viewpoints.All"/>: the GUID, or "path:0/2" when there is none or it is not unique.</summary>
        public string Id;

        public string Path { get { return string.Join("/", new List<string>(Folder) { Name }); } }
        public string KindName { get { return Kind == ViewKind.Folder ? "folder" : Kind == ViewKind.Viewpoint ? "viewpoint" : "other"; } }
    }

    /// <summary>The Saved Viewpoints as the tools see them. The plugin implements it; tests fake it.</summary>
    public interface IViewpointStore
    {
        /// <summary>The top-level entries, folders with their children.</summary>
        IList<ViewNode> Tree();
        /// <summary>Shows the saved viewpoint, as clicking it does.</summary>
        void GoTo(ViewNode node);
        /// <summary>
        /// Saves a copy of the current view under this folder path (missing folders are created), replacing the
        /// viewpoint of the same name in that folder if there is one.
        /// </summary>
        void SaveCurrentView(IList<string> folder, string name);
    }

    /// <summary>What create_clash_viewpoints does to the 3D view besides saving.</summary>
    public interface IClashViewStore<T> : IViewpointStore where T : class
    {
        /// <summary>The camera now, to be given back to <see cref="RestoreView"/>.</summary>
        object CaptureView();
        void RestoreView(object view);
        /// <summary>Zooms to the items, red and green, the rest faded (temporary). Null, or what failed.</summary>
        string Show(IList<T> red, IList<T> green);
        /// <summary>Removes the temporary colours of <see cref="Show"/>.</summary>
        void ClearColours();
    }

    public static class Viewpoints
    {
        public const string IdPrefix = "path:";

        /// <summary>Every entry, folders before their children, with its <see cref="ViewNode.Id"/> set.</summary>
        public static List<ViewNode> All(IList<ViewNode> tree)
        {
            var all = new List<ViewNode>();
            Collect(tree, all);
            var seen = new Dictionary<Guid, int>();
            foreach (ViewNode n in all)
            {
                int count;
                seen.TryGetValue(n.Guid, out count);
                seen[n.Guid] = count + 1;
            }
            foreach (ViewNode n in all)
            {
                n.Id = n.Guid != Guid.Empty && seen[n.Guid] == 1 ? n.Guid.ToString("D") : PathId(n.IndexPath);
            }
            return all;
        }

        private static void Collect(IList<ViewNode> nodes, List<ViewNode> into)
        {
            foreach (ViewNode n in nodes)
            {
                into.Add(n);
                Collect(n.Children, into);
            }
        }

        private static string PathId(int[] path)
        {
            var parts = new string[path.Length];
            for (int i = 0; i < path.Length; i++) { parts[i] = path[i].ToString(CultureInfo.InvariantCulture); }
            return IdPrefix + string.Join("/", parts);
        }

        /// <summary>A saved viewpoint by id, else by "Folder/Name", else by name. Several candidates are refused.</summary>
        public static ViewNode Find(IList<ViewNode> tree, string reference)
        {
            string wanted = (reference ?? "").Trim();
            List<ViewNode> all = All(tree);
            var found = all.FindAll(n => SetPaths.Same(n.Id, wanted));
            if (found.Count == 0) { found = all.FindAll(n => n.Kind == ViewKind.Viewpoint && SetPaths.Same(n.Path, wanted.Trim('/'))); }
            if (found.Count == 0) { found = all.FindAll(n => n.Kind == ViewKind.Viewpoint && SetPaths.Same(n.Name, wanted)); }
            if (found.Count == 1)
            {
                if (found[0].Kind != ViewKind.Viewpoint)
                {
                    throw Bad("'" + found[0].Path + "' is not a saved viewpoint (" + found[0].KindName + ").");
                }
                return found[0];
            }
            if (found.Count > 1)
            {
                var ids = new List<string>();
                foreach (ViewNode n in found) { ids.Add(n.Path + " (id " + n.Id + ")"); }
                throw Bad("Several viewpoints match '" + TextLimit.Cap(wanted, 100) + "': " + string.Join(", ", ids) + ". Use the id.");
            }
            throw Bad("No saved viewpoint '" + TextLimit.Cap(wanted, 100) + "'. Use list_viewpoints for ids and names "
                + "(path ids change when viewpoints are added or removed).");
        }

        /// <summary>
        /// The entries named <paramref name="name"/> in the folder path. Empty when the folder or the entry does not
        /// exist. Refuses a folder path that is ambiguous.
        /// </summary>
        public static List<ViewNode> Named(IList<ViewNode> tree, IList<string> folder, string name)
        {
            IList<ViewNode> level = tree;
            foreach (string part in folder)
            {
                var next = new List<ViewNode>();
                foreach (ViewNode n in level)
                {
                    if (n.Kind == ViewKind.Folder && SetPaths.Same(n.Name, part)) { next.Add(n); }
                }
                if (next.Count == 0) { return new List<ViewNode>(); }
                if (next.Count > 1) { throw Bad("Several folders are named '" + part + "'; rename one in Navisworks."); }
                level = next[0].Children;
            }
            var found = new List<ViewNode>();
            foreach (ViewNode n in level)
            {
                if (n.Kind != ViewKind.Folder && SetPaths.Same(n.Name, name)) { found.Add(n); }
            }
            return found;
        }

        /// <summary>Why a viewpoint cannot be saved under this name; null when it can.</summary>
        public static string Conflict(IList<ViewNode> existing, string path, bool overwrite)
        {
            if (existing.Count == 0) { return null; }
            if (existing.Count > 1) { return "Several entries are named '" + path + "'; rename them in Navisworks or choose another name."; }
            if (existing[0].Kind != ViewKind.Viewpoint) { return "'" + path + "' is not a plain viewpoint and is not replaced."; }
            return overwrite ? null : "A viewpoint '" + path + "' already exists. Pass overwrite=true to replace it.";
        }

        internal static RpcException Bad(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }
    }
}
