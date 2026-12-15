using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Read
{
    /// <summary>Model categories with element counts.</summary>
    internal sealed class ListCategories : ReadTool
    {
        public override string Name { get { return "list_categories"; } }

        public override string Description
        {
            get
            {
                return "Lists the model categories of the active document (Walls, Doors, Rooms ...) with the number of element instances of each. "
                     + "Use the 'builtInCategory' value (for example OST_Walls) or the 'name' as the category argument of other tools. "
                     + "only_with_elements (default true) hides categories that have no elements. Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            var props = new Dictionary<string, object>
            {
                { "only_with_elements", Schema.Bool("true (default): leave out categories without elements.", true) }
            };
            Schema.AddPaging(props, 500, 1000);
            return props;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            bool onlyWith = Arg.Flag(args, "only_with_elements", true);
            var rows = new List<KeyValuePair<string, Dictionary<string, object>>>();
            foreach (Category c in doc.Settings.Categories)
            {
                if (c.CategoryType != CategoryType.Model) { continue; }
                BuiltInCategory bic;
                if (!CategoryResolver.TryBuiltIn(c, out bic)) { continue; }

                int count = 0;
                try { count = new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType().GetElementCount(); }
                catch (Exception) { count = 0; }
                if (onlyWith && count == 0) { continue; }

                var d = new Dictionary<string, object>();
                d["id"] = Ids.Of(c.Id);
                d["builtInCategory"] = bic.ToString();
                d["name"] = c.Name;
                d["count"] = count;
                rows.Add(new KeyValuePair<string, Dictionary<string, object>>(c.Name, d));
            }
            rows.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
            return Listing.Page("categories", rows.Select(r => (object)r.Value).ToList(), args, 500, 1000);
        }
    }

    /// <summary>Levels with their elevation in mm.</summary>
    internal sealed class ListLevels : ReadTool
    {
        public override string Name { get { return "list_levels"; } }

        public override string Description
        {
            get { return "Lists the levels of the active document: id, uniqueId, name and elevation in mm, lowest first. Read-only."; }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            var props = new Dictionary<string, object>();
            Schema.AddPaging(props, 500, 1000);
            return props;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ThenBy(l => Ids.Of(l.Id)).ToList();
            var all = new List<object>();
            foreach (Level l in levels)
            {
                all.Add(new Dictionary<string, object>
                {
                    { "id", Ids.Of(l.Id) }, { "uniqueId", l.UniqueId }, { "name", l.Name }, { "elevationMm", Metric.Mm(l.Elevation) }
                });
            }
            return Listing.Page("levels", all, args, 500, 1000);
        }
    }

    /// <summary>Views, optionally by type, with the sheet they are placed on.</summary>
    internal sealed class ListViews : ReadTool
    {
        public override string Name { get { return "list_views"; } }

        public override string Description
        {
            get
            {
                return "Lists the views of the active document: id, name, type (Revit ViewType, e.g. FloorPlan, CeilingPlan, ThreeD, Section, Elevation, Schedule, Legend), "
                     + "level (plan views), isTemplate and the sheet number when the view is placed on a sheet. "
                     + "view_type filters by ViewType name (case and spaces ignored, e.g. 'floor plan'); include_templates (default false) also lists view templates. "
                     + "Sheets themselves come from list_sheets. Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            var props = new Dictionary<string, object>
            {
                { "view_type", Schema.Str("Only views of this ViewType, e.g. FloorPlan, ThreeD, Section, Schedule.") },
                { "include_templates", Schema.Bool("true: also list view templates (default false).", false) }
            };
            Schema.AddPaging(props, 200, 2000);
            return props;
        }

        private static string Key(string s) { return (s ?? "").Replace(" ", "").Replace("_", "").ToLowerInvariant(); }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            string typeText = Arg.Text(args, "view_type", false);
            bool templates = Arg.Flag(args, "include_templates", false);

            ViewType? wanted = null;
            if (typeText != null)
            {
                foreach (ViewType vt in Enum.GetValues(typeof(ViewType)))
                {
                    if (Key(vt.ToString()) == Key(typeText)) { wanted = vt; break; }
                }
                if (wanted == null)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "Unknown view_type '" + typeText + "'. Known: "
                        + string.Join(", ", Enum.GetNames(typeof(ViewType))) + ".");
                }
            }

            Dictionary<long, string> sheetOfView = SheetNumbers(doc);
            var rows = new List<View>();
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
            {
                ViewType t = v.ViewType;
                if (t == ViewType.Internal || t == ViewType.ProjectBrowser || t == ViewType.SystemBrowser || t == ViewType.Undefined || t == ViewType.DrawingSheet) { continue; }
                if (v.IsTemplate && !templates) { continue; }
                if (wanted.HasValue && t != wanted.Value) { continue; }
                rows.Add(v);
            }
            rows = rows.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ThenBy(v => Ids.Of(v.Id)).ToList();

            var all = new List<object>();
            foreach (View v in rows)
            {
                string sheet;
                Level level = null;
                try { level = v.GenLevel; } catch (Exception) { }
                all.Add(new Dictionary<string, object>
                {
                    { "id", Ids.Of(v.Id) },
                    { "uniqueId", v.UniqueId },
                    { "name", v.Name },
                    { "type", v.ViewType.ToString() },
                    { "level", level != null ? level.Name : null },
                    { "isTemplate", v.IsTemplate },
                    { "sheetNumber", sheetOfView.TryGetValue(Ids.Of(v.Id), out sheet) ? sheet : null }
                });
            }
            return Listing.Page("views", all, args, 200, 2000);
        }

        /// <summary>View id to the number of the sheet it is placed on (first sheet when a view is on several).</summary>
        internal static Dictionary<long, string> SheetNumbers(Document doc)
        {
            var map = new Dictionary<long, string>();
            foreach (ViewSheet sheet in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase))
            {
                foreach (ElementId vid in sheet.GetAllPlacedViews())
                {
                    long key = Ids.Of(vid);
                    if (!map.ContainsKey(key)) { map[key] = sheet.SheetNumber; }
                }
            }
            return map;
        }
    }

    /// <summary>Sheets with the views placed on them.</summary>
    internal sealed class ListSheets : ReadTool
    {
        public override string Name { get { return "list_sheets"; } }

        public override string Description
        {
            get { return "Lists the sheets of the active document: id, uniqueId, number, name and the ids of the views placed on each sheet (placedViewIds). Read-only."; }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            var props = new Dictionary<string, object>();
            Schema.AddPaging(props, 200, 2000);
            return props;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase).ThenBy(s => Ids.Of(s.Id)).ToList();
            var all = new List<object>();
            foreach (ViewSheet s in sheets)
            {
                var placed = new List<object>();
                foreach (ElementId vid in s.GetAllPlacedViews()) { placed.Add(Ids.Of(vid)); }
                all.Add(new Dictionary<string, object>
                {
                    { "id", Ids.Of(s.Id) }, { "uniqueId", s.UniqueId }, { "number", s.SheetNumber }, { "name", s.Name }, { "placedViewIds", placed }
                });
            }
            return Listing.Page("sheets", all, args, 200, 2000);
        }
    }

    /// <summary>Rooms with area and whether they are placed / enclosed.</summary>
    internal sealed class ListRooms : ReadTool
    {
        public override string Name { get { return "list_rooms"; } }

        public override string Description
        {
            get
            {
                return "Lists the rooms of the active document: id, uniqueId, number, name, level, area in m2 and a status. "
                     + "status is 'placed' (placed and enclosed), 'not_enclosed' (placed but the boundaries do not close, area 0) or 'not_placed' (the room exists but is not in the model, area 0). "
                     + "placed and enclosed are also given as true/false. Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            var props = new Dictionary<string, object>();
            Schema.AddPaging(props, 200, 2000);
            return props;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            var rooms = new List<Autodesk.Revit.DB.Architecture.Room>();
            foreach (Element e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType())
            {
                var r = e as Autodesk.Revit.DB.Architecture.Room;
                if (r != null) { rooms.Add(r); }
            }
            rooms = rooms.OrderBy(r => r.Number, StringComparer.OrdinalIgnoreCase).ThenBy(r => Ids.Of(r.Id)).ToList();

            var all = new List<object>();
            foreach (var r in rooms)
            {
                bool placed = r.Location != null;
                bool enclosed = placed && r.Area > 1e-9;
                Parameter nameParam = r.get_Parameter(BuiltInParameter.ROOM_NAME);
                Level level = r.Level;
                all.Add(new Dictionary<string, object>
                {
                    { "id", Ids.Of(r.Id) },
                    { "uniqueId", r.UniqueId },
                    { "number", r.Number },
                    { "name", nameParam != null ? nameParam.AsString() : null },
                    { "level", level != null ? level.Name : null },
                    { "areaM2", Metric.M2(r.Area) },
                    { "placed", placed },
                    { "enclosed", enclosed },
                    { "status", !placed ? "not_placed" : (enclosed ? "placed" : "not_enclosed") }
                });
            }
            return Listing.Page("rooms", all, args, 200, 2000);
        }
    }

    /// <summary>Family types of one category.</summary>
    internal sealed class ListElementTypes : ReadTool
    {
        public override string Name { get { return "list_element_types"; } }

        public override string Description
        {
            get
            {
                return "Lists the element types (family types) of one category: id, uniqueId, family name and type name. "
                     + "category is a BuiltInCategory name (OST_Doors, Doors) or a display name. Use the ids with query_elements (type_id). Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = new List<object> { "category" };
            var props = new Dictionary<string, object>
            {
                { "category", Schema.Str("BuiltInCategory name (OST_Walls or Walls) or the category's display name.") }
            };
            Schema.AddPaging(props, 200, 2000);
            return props;
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            string display;
            BuiltInCategory bic = CategoryResolver.Resolve(doc, Arg.Text(args, "category", true), out display);

            var types = new List<ElementType>();
            foreach (Element e in new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsElementType())
            {
                var t = e as ElementType;
                if (t != null) { types.Add(t); }
            }
            types = types.OrderBy(t => t.FamilyName ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => Ids.Of(t.Id)).ToList();

            var all = new List<object>();
            foreach (ElementType t in types)
            {
                all.Add(new Dictionary<string, object>
                {
                    { "id", Ids.Of(t.Id) }, { "uniqueId", t.UniqueId }, { "family", t.FamilyName }, { "type", t.Name }
                });
            }
            var extra = new Dictionary<string, object> { { "category", display }, { "builtInCategory", bic.ToString() } };
            return Listing.Page("types", all, args, 200, 2000, extra);
        }
    }
}
