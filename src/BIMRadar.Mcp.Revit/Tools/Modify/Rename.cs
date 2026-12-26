using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Modify
{
    /// <summary>Renames views, sheets, levels, grids, rooms and types. Several renames can go in one call (one undo step).</summary>
    internal sealed class RenameElement : WriteTool
    {
        private sealed class Change { internal Element Element; internal string Property; internal string NewValue; }

        public override string Name { get { return "rename_element"; } }
        public override string ActionTitle { get { return "Rename elements"; } }

        public override string Description
        {
            get
            {
                return "Renames up to " + ModifyLimits.MaxRenames + " elements: views (and view templates), sheets, levels, grids, rooms and types (family types and system types). "
                     + "'renames' is a list of {element, new_name, property}. property is 'name' (default) or 'number' (sheets: sheet number; rooms: room number). "
                     + "Elements by ID only. Names must be unique the way Revit requires: a name that is already taken is refused in the preview, and if Revit still refuses it while applying, "
                     + "its own message is returned and everything is rolled back. Characters \\ : { } [ ] | ; < > ? ` ~ are not allowed. "
                     + "Example: {\"renames\":[{\"element\":12345,\"new_name\":\"Level 1 - Podium\"},{\"element\":777,\"property\":\"number\",\"new_name\":\"A-101\"}]}.";
            }
        }

        protected override Dictionary<string, object> ArgumentProperties(out List<object> required)
        {
            required = new List<object> { "renames" };
            var entry = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "element", Schema.IdValue("ElementId integer or UniqueId string of the view, sheet, level, grid, room or type.") },
                        { "new_name", Schema.Str("The new name (or number, with property 'number').") },
                        { "property", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "name", "number" } }, { "default", "name" },
                            { "description", "'name' (default) or 'number' (sheets and rooms only)." } } }
                    }
                },
                { "required", new List<object> { "element", "new_name" } },
                { "additionalProperties", false }
            };
            return new Dictionary<string, object>
            {
                { "renames", new Dictionary<string, object> { { "type", "array" }, { "minItems", 1 }, { "maxItems", ModifyLimits.MaxRenames }, { "items", entry } } }
            };
        }

        private sealed class Request { internal IdRef Id; internal string Property; internal string NewValue; internal string Problem; }

        public override Plan BuildPlan(UIApplication app, Dictionary<string, object> args)
        {
            Document doc = RequireDocument(app);
            Arg.Only(args, new[] { "renames" });
            var list = Arg.Get(args, "renames") as List<object>;
            if (list == null || list.Count == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'renames' must be a non-empty array of {element, new_name, property}.");
            }
            if (list.Count > ModifyLimits.MaxRenames)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Too many renames (" + list.Count + "). At most " + ModifyLimits.MaxRenames + " per call.");
            }

            var requests = new List<Request>();
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i] as Dictionary<string, object>;
                if (d == null) { throw new RpcException(ErrorCodes.InvalidParams, "Rename " + (i + 1) + " must be an object {element, new_name, property}."); }
                foreach (string key in d.Keys)
                {
                    if (key != "element" && key != "new_name" && key != "property")
                    {
                        throw new RpcException(ErrorCodes.InvalidParams, "Rename " + (i + 1) + ": unknown key '" + key + "'. Expected: element, new_name, property.");
                    }
                }
                var r = new Request();
                try { r.Id = IdRef.Parse(Arg.Get(d, "element")); }
                catch (RpcException ex) { throw new RpcException(ErrorCodes.InvalidParams, "Rename " + (i + 1) + ": " + ex.Message); }
                string prop = Arg.Get(d, "property") as string;
                r.Property = prop == null ? "name" : prop.Trim().ToLowerInvariant();
                if (r.Property != "name" && r.Property != "number")
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Rename " + (i + 1) + ": 'property' must be 'name' or 'number'.");
                }
                string problem;
                r.NewValue = NameRules.Clean(Arg.Get(d, "new_name"), out problem);
                r.Problem = problem;
                requests.Add(r);
            }

            var plan = new Plan();
            var changing = new List<KeyValuePair<PlanItem, Element>>();
            var groups = new List<string>();      // group key per entry of 'changing'
            var current = new List<string>();     // current value per entry of 'changing'
            var movedIds = new HashSet<long>();   // elements renamed in this call: their old names are free
            var seen = new HashSet<string>();

            foreach (Request r in requests)
            {
                Element e = ElementResolver.Find(doc, r.Id);
                if (e == null) { plan.Items.Add(ElementResolver.NotFound(r.Id)); continue; }
                long eid = ElementResolver.ValueOf(e.Id);
                var item = new PlanItem { UniqueId = e.UniqueId, ElementId = eid, Label = ElementResolver.LabelOf(e) };
                plan.Items.Add(item);

                if (!seen.Add(eid + "|" + r.Property)) { item.Error = "This element and property appear twice in 'renames'; send each once."; continue; }
                if (r.Problem != null) { item.Error = "Cannot rename: " + r.Problem + "."; continue; }

                string group, before, kind;
                string unsupported = Describe(e, r.Property, out group, out before, out kind);
                if (unsupported != null) { item.Error = unsupported; continue; }

                item.Label = ElementResolver.LabelOf(e) + " (" + r.Property + ")";
                item.Before = before;
                item.After = r.NewValue;
                item.Unchanged = string.Equals(before, r.NewValue, StringComparison.Ordinal);
                item.State = new Change { Element = e, Property = r.Property, NewValue = r.NewValue };
                if (!item.Unchanged)
                {
                    changing.Add(new KeyValuePair<PlanItem, Element>(item, e));
                    groups.Add(group);
                    current.Add(before);
                    movedIds.Add(eid);
                }
            }

            CheckUnique(doc, plan, changing, groups, movedIds);
            plan.Warnings.Add("Names must be unique per kind (for example level names across all levels). Swapping two names in one call is refused by Revit; use a temporary name first.");
            return plan;
        }

        /// <summary>What kind of thing this is and where its uniqueness is decided. Null when fine; otherwise why it cannot be renamed.</summary>
        private static string Describe(Element e, string property, out string group, out string before, out string kind)
        {
            group = null; before = null; kind = null;
            bool number = property == "number";

            var sheet = e as ViewSheet;
            if (sheet != null)
            {
                kind = "sheet";
                if (number) { group = "sheet number"; before = sheet.SheetNumber; }
                else { group = "sheet name"; before = sheet.Name; }
                return null;
            }
            var room = e as Room;
            if (room != null)
            {
                kind = "room";
                group = number ? "room number" : "room name";
                before = number ? room.Number : RoomName(room);
                return null;
            }
            if (number) { return "Only sheets and rooms have a number. Use property 'name' for this element."; }

            var view = e as View;
            if (view != null)
            {
                if (view.ViewType == ViewType.Internal || view.ViewType == ViewType.ProjectBrowser || view.ViewType == ViewType.SystemBrowser || view.ViewType == ViewType.Undefined)
                {
                    return "This is a system view and cannot be renamed.";
                }
                kind = view.IsTemplate ? "view template" : "view";
                group = (view.IsTemplate ? "template:" : "view:") + view.ViewType;
                before = view.Name;
                return null;
            }
            if (e is Level) { kind = "level"; group = "level"; before = e.Name; return null; }
            if (e is Grid) { kind = "grid"; group = "grid"; before = e.Name; return null; }
            var type = e as ElementType;
            if (type != null)
            {
                kind = "type";
                group = TypeGroup(type);
                before = e.Name;
                return null;
            }
            return "Renaming is supported for views, sheets, levels, grids, rooms and types; this is " + (e.Category != null ? e.Category.Name : "an element without category") + ".";
        }

        /// <summary>The name alone: Room.Name reads back as "name number", while setting it sets only the name.</summary>
        private static string RoomName(Room room)
        {
            Parameter p = room.get_Parameter(BuiltInParameter.ROOM_NAME);
            return p == null ? "" : p.AsString() ?? "";
        }

        private static string TypeGroup(ElementType t)
        {
            string family = "";
            try { family = t.FamilyName ?? ""; } catch (Exception) { }
            long cat = t.Category != null ? ElementResolver.ValueOf(t.Category.Id) : 0;
            return "type:" + t.GetType().Name + ":" + cat + ":" + family;
        }

        private static void CheckUnique(Document doc, Plan plan, List<KeyValuePair<PlanItem, Element>> changing, List<string> groups, HashSet<long> movedIds)
        {
            if (changing.Count == 0) { return; }
            var index = new NameIndex();
            var wanted = new HashSet<string>(groups);

            // Names that stay: every element of the same kinds that this call does not rename.
            Action<IEnumerable<Element>, Func<Element, KeyValuePair<string, string>?>> scan = (elements, key) =>
            {
                foreach (Element other in elements)
                {
                    if (movedIds.Contains(ElementResolver.ValueOf(other.Id))) { continue; }
                    KeyValuePair<string, string>? kv = key(other);
                    if (kv.HasValue && wanted.Contains(kv.Value.Key) && kv.Value.Value != null) { index.Add(kv.Value.Key, kv.Value.Value); }
                }
            };

            bool viewsNeeded = false, levels = false, grids = false, sheets = false, rooms = false;
            var typeCats = new HashSet<long>();
            foreach (string g in wanted)
            {
                if (g.StartsWith("view:") || g.StartsWith("template:")) { viewsNeeded = true; }
                else if (g == "level") { levels = true; }
                else if (g == "grid") { grids = true; }
                else if (g.StartsWith("sheet number")) { sheets = true; }
                else if (g == "room number") { rooms = true; }
            }
            if (viewsNeeded)
            {
                scan(new FilteredElementCollector(doc).OfClass(typeof(View)).ToElements(), o =>
                {
                    var v = o as View;
                    if (v == null || v is ViewSheet) { return null; }
                    return new KeyValuePair<string, string>((v.IsTemplate ? "template:" : "view:") + v.ViewType, v.Name);
                });
            }
            if (levels) { scan(new FilteredElementCollector(doc).OfClass(typeof(Level)).ToElements(), o => new KeyValuePair<string, string>("level", o.Name)); }
            if (grids) { scan(new FilteredElementCollector(doc).OfClass(typeof(Grid)).ToElements(), o => new KeyValuePair<string, string>("grid", o.Name)); }
            if (sheets)
            {
                scan(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).ToElements(), o =>
                {
                    var s = o as ViewSheet;
                    return s == null ? (KeyValuePair<string, string>?)null : new KeyValuePair<string, string>("sheet number", s.SheetNumber);
                });
            }
            if (rooms)
            {
                scan(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().ToElements(), o =>
                {
                    var r = o as Room;
                    return r == null ? (KeyValuePair<string, string>?)null : new KeyValuePair<string, string>("room number", r.Number);
                });
            }
            foreach (var kv in changing)
            {
                var t = kv.Value as ElementType;
                if (t != null && t.Category != null) { typeCats.Add(ElementResolver.ValueOf(t.Category.Id)); }
            }
            foreach (long cat in typeCats)
            {
                ElementId id = ElementResolver.MakeId(cat);
                if (id == null) { continue; }
                scan(new FilteredElementCollector(doc).OfCategoryId(id).WhereElementIsElementType().ToElements(), o =>
                {
                    var t = o as ElementType;
                    return t == null ? (KeyValuePair<string, string>?)null : new KeyValuePair<string, string>(TypeGroup(t), t.Name);
                });
            }

            // Sheet names, room names and view names/templates that this call sets are checked only where Revit insists on uniqueness
            // (sheet names and room names may repeat; room numbers repeating is a warning in Revit, but we still refuse it in one call).
            for (int i = 0; i < changing.Count; i++)
            {
                string g = groups[i];
                if (g == "sheet name" || g == "room name") { continue; }
                string name = ((Change)changing[i].Key.State).NewValue;
                index.Add(g, name);
            }
            for (int i = 0; i < changing.Count; i++)
            {
                string g = groups[i];
                if (g == "sheet name" || g == "room name") { continue; }
                PlanItem item = changing[i].Key;
                string name = ((Change)item.State).NewValue;
                if (index.Exact(g, name) > 1)
                {
                    item.Error = "The name '" + name + "' is already used (or used twice in this call); names must be unique for this kind of element. Choose another name.";
                }
                else if (index.Folded(g, name) > 1)
                {
                    plan.Warnings.Add("'" + name + "' differs from an existing name only in letter case; Revit may refuse it as a duplicate.");
                }
            }
        }

        public override Dictionary<string, object> Apply(UIApplication app, Plan plan)
        {
            int renamed = 0;
            foreach (PlanItem item in plan.Items)
            {
                if (item.Unchanged || item.Error != null) { continue; }
                var c = (Change)item.State;
                try
                {
                    var sheet = c.Element as ViewSheet;
                    var room = c.Element as Room;
                    if (c.Property == "number" && sheet != null) { sheet.SheetNumber = c.NewValue; }
                    else if (c.Property == "number" && room != null) { room.Number = c.NewValue; }
                    else { c.Element.Name = c.NewValue; }
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex)
                {
                    // Revit's own wording (for example "name already in use") is passed through; the runner rolls everything back.
                    throw new InvalidOperationException("Revit refused " + c.Property + " '" + c.NewValue + "' for element " + item.ElementId + ": " + ex.Message);
                }
                renamed++;
            }
            return new Dictionary<string, object> { { "renamed", renamed } };
        }
    }
}
