using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One side of a clash as it is remembered, so that it can be named after it is gone.</summary>
    public sealed class HistoryElement
    {
        /// <summary>Id is the Revit element id, Guid the host's instance id, Path the names from the top of the tree to the element.</summary>
        public string Id, Name, File, Guid, Path;
    }

    public sealed class HistoryClash
    {
        public string Name;
        public HistoryElement One, Two;
    }

    /// <summary>A clash that stopped being open: because an element was deleted, or solved with both still there.</summary>
    public sealed class HistoryEvent
    {
        public DateTime Time;
        public string TestId, ClashId, Test, Name;
        public HistoryElement One, Two;
        public bool Deleted1, Deleted2;
        public bool Deleted { get { return Deleted1 || Deleted2; } }
    }

    /// <summary>One element that was deleted, with the clashes its deletion ended.</summary>
    public sealed class DeletedElement
    {
        public DateTime Found;
        public string Name, Id, File;
        public int Clashes;

        public static List<DeletedElement> From(IList<HistoryEvent> events)
        {
            var list = new List<DeletedElement>();
            var by = new Dictionary<string, DeletedElement>(StringComparer.OrdinalIgnoreCase);
            foreach (HistoryEvent e in events)
            {
                for (int side = 0; side < 2; side++)
                {
                    if (!(side == 0 ? e.Deleted1 : e.Deleted2)) { continue; }
                    HistoryElement x = side == 0 ? e.One : e.Two;
                    // Without an id nothing says two are the same element.
                    string key = x != null && x.Id != null ? x.Id + "|" + x.File : e.TestId + "|" + e.ClashId + "|" + side;
                    DeletedElement d;
                    if (!by.TryGetValue(key, out d))
                    {
                        by[key] = d = new DeletedElement { Found = e.Time, Name = x == null ? null : x.Name, Id = x == null ? null : x.Id, File = x == null ? null : x.File };
                        list.Add(d);
                    }
                    d.Clashes++;
                }
            }
            return list;
        }
    }

    public enum Presence { Present, Deleted, FileNotLoaded }

    /// <summary>Whether remembered elements are still in the loaded models.</summary>
    public interface IElementLook
    {
        Dictionary<HistoryElement, Presence> Look(IList<HistoryElement> elements);
    }

    /// <summary>
    /// Looks in the selection tree. An element is there when its instance id is found, or an item with its element id is at
    /// its old place. It is deleted only when its file is loaded and neither is found: an element of a file that is not
    /// loaded is never called deleted.
    /// </summary>
    public sealed class TreeElementLook<T> : IElementLook where T : class
    {
        private readonly INavisModel<T> _model;

        public TreeElementLook(INavisModel<T> model) { _model = model; }

        public Dictionary<HistoryElement, Presence> Look(IList<HistoryElement> elements)
        {
            var found = new Dictionary<HistoryElement, Presence>();
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelEntry<T> m in _model.Models)
            {
                files.Add(Bare(m.FileName));
                files.Add(Bare(m.SourceFileName));
                files.Add(Bare(Name(m.Root)));
            }
            var resolver = new ElementResolver<T>(_model, new ItemLocator<T>(_model, new PathCache()));
            var byGuid = new Dictionary<Guid, List<HistoryElement>>();
            foreach (HistoryElement e in elements)
            {
                bool loaded = e.File != null && files.Contains(Bare(e.File));
                if (AtPath(e, resolver, ref loaded)) { found[e] = Presence.Present; continue; }
                found[e] = loaded ? Presence.Deleted : Presence.FileNotLoaded;
                Guid guid;
                if (Guid.TryParse(e.Guid, out guid) && guid != Guid.Empty)
                {
                    List<HistoryElement> same;
                    if (!byGuid.TryGetValue(guid, out same)) { byGuid[guid] = same = new List<HistoryElement>(); }
                    same.Add(e);
                }
            }
            // It may have moved, to another level for example: one walk for all of those.
            var walk = new Stack<T>();
            if (byGuid.Count > 0) { foreach (T root in _model.Roots) { walk.Push(root); } }
            while (walk.Count > 0 && byGuid.Count > 0)
            {
                T item = walk.Pop();
                Guid guid = _model.InstanceGuid(item);
                List<HistoryElement> same;
                if (guid != Guid.Empty && byGuid.TryGetValue(guid, out same))
                {
                    foreach (HistoryElement e in same) { found[e] = Presence.Present; }
                    byGuid.Remove(guid);
                }
                foreach (T child in _model.Children(item)) { walk.Push(child); }
            }
            return found;
        }

        /// <param name="loaded">Set when the top of the path is one of the loaded models.</param>
        private bool AtPath(HistoryElement e, ElementResolver<T> resolver, ref bool loaded)
        {
            if (string.IsNullOrEmpty(e.Path)) { return false; }
            string[] names = e.Path.Split(new[] { " / " }, StringSplitOptions.None);
            var here = new List<T>();
            foreach (T root in _model.Roots) { if (Name(root) == names[0]) { here.Add(root); loaded = true; } }
            for (int i = 1; i < names.Length && here.Count > 0; i++)
            {
                var next = new List<T>();
                foreach (T item in here) { foreach (T child in _model.Children(item)) { if (Name(child) == names[i]) { next.Add(child); } } }
                here = next;
            }
            foreach (T item in here)
            {
                if (e.Id == null) { return true; }
                ElementInfo<T> info = resolver.Resolve(item);
                if (info.Revit != null && Convert.ToString(info.Revit.ElementId, System.Globalization.CultureInfo.InvariantCulture) == e.Id) { return true; }
            }
            return false;
        }

        private string Name(T item)
        {
            string name = _model.DisplayName(item);
            return string.IsNullOrEmpty(name) ? _model.ClassName(item) : name;
        }

        private static string Bare(string file)
        {
            if (string.IsNullOrEmpty(file)) { return ""; }
            string name = file.Substring(file.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            int dot = name.LastIndexOf('.');
            string end = dot < 0 ? "" : name.Substring(dot).ToLowerInvariant();
            return end == ".nwc" || end == ".nwd" || end == ".nwf" || end == ".rvt" || end == ".ifc" || end == ".dwg" ? name.Substring(0, dot) : name;
        }
    }
}
