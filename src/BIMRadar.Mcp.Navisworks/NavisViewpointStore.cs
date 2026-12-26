using System;
using System.Collections;
using System.Collections.Generic;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Navisworks.Viewer;
using Autodesk.Navisworks.Api;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// The only code that touches the viewpoint API (assumptions: docs/verification/N4.md). Every new member is called
    /// by name (LooseCall), so a wrong signature fails one tool with a message and never the plugin load. Main thread only.
    /// </summary>
    internal sealed class NavisViewpointStore : IClashViewStore<ModelItem>
    {
        private readonly Document _doc;
        private readonly NavisFocus _focus = new NavisFocus();

        internal NavisViewpointStore(Document doc) { _doc = doc; }

        private object Saved { get { return LooseCall.Get(_doc, "SavedViewpoints"); } }

        private GroupItem Root { get { return (GroupItem)LooseCall.Get(Saved, "RootItem"); } }

        public IList<ViewNode> Tree() { return Read(Root, new List<string>(), new int[0]); }

        private static List<ViewNode> Read(GroupItem parent, List<string> folder, int[] path)
        {
            var list = new List<ViewNode>();
            int index = 0;
            foreach (object o in (IEnumerable)parent.Children)
            {
                var where = new int[path.Length + 1];
                path.CopyTo(where, 0);
                where[path.Length] = index++;
                var item = (SavedItem)o;
                var node = new ViewNode { Name = item.DisplayName, Guid = item.Guid, Folder = folder, IndexPath = where };
                var group = o as FolderItem;
                if (group != null)
                {
                    node.Kind = ViewKind.Folder;
                    node.Children = Read(group, new List<string>(folder) { node.Name }, where);
                }
                // By type name: animations and the like are listed but never shown or replaced.
                else { node.Kind = o.GetType().Name == "SavedViewpoint" ? ViewKind.Viewpoint : ViewKind.Other; }
                list.Add(node);
            }
            return list;
        }

        public void GoTo(ViewNode node)
        {
            SavedItem item = Root;
            foreach (int i in node.IndexPath) { item = ((GroupItem)item).Children[i]; }
            if (!string.Equals(item.DisplayName, node.Name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The viewpoints changed meanwhile ('" + node.Path + "' moved); try again.");
            }
            LooseCall.Set(Saved, "CurrentSavedViewpoint", item);
        }

        public object CaptureView() { return LooseCall.Invoke(LooseCall.Get(_doc, "CurrentViewpoint"), "CreateCopy"); }

        public void RestoreView(object view) { LooseCall.Invoke(LooseCall.Get(_doc, "CurrentViewpoint"), "CopyFrom", view); }

        public string Show(IList<ModelItem> red, IList<ModelItem> green) { return _focus.Show(_doc, red, green); }

        public void ClearColours()
        {
            string problem = _focus.Clear();
            if (problem != null) { throw new InvalidOperationException(problem); }
        }

        public void SaveCurrentView(IList<string> folder, string name)
        {
            Type type = typeof(Application).Assembly.GetType("Autodesk.Navisworks.Api.SavedViewpoint", true);
            var item = (SavedItem)Activator.CreateInstance(type, CaptureView());
            item.DisplayName = name;

            var at = new List<int>();
            foreach (string part in folder)
            {
                int index = IndexOf(Group(at), part, true);
                if (index < 0)
                {
                    var created = new FolderItem();
                    created.DisplayName = part;
                    GroupItem parent = Group(at);
                    LooseCall.Invoke(Saved, "InsertCopy", parent, Count(parent), created);
                    index = IndexOf(Group(at), part, true);
                    if (index < 0) { throw new InvalidOperationException("The new folder '" + part + "' was not found."); }
                }
                at.Add(index);
            }
            GroupItem target = Group(at);
            int existing = IndexOf(target, name, false);
            if (existing < 0) { LooseCall.Invoke(Saved, "InsertCopy", target, Count(target), item); }
            else { LooseCall.Invoke(Saved, "ReplaceWithCopy", target, existing, item); }
        }

        private GroupItem Group(List<int> path)
        {
            GroupItem group = Root;
            foreach (int i in path) { group = (GroupItem)group.Children[i]; }
            return group;
        }

        private static int Count(GroupItem parent)
        {
            int n = 0;
            foreach (object o in (IEnumerable)parent.Children) { n++; }
            return n;
        }

        private static int IndexOf(GroupItem parent, string name, bool folder)
        {
            int i = 0;
            foreach (object o in (IEnumerable)parent.Children)
            {
                if ((o is FolderItem) == folder && string.Equals(((SavedItem)o).DisplayName, name, StringComparison.OrdinalIgnoreCase)) { return i; }
                i++;
            }
            return -1;
        }
    }
}
