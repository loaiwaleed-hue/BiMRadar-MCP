using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Descriptions and argument schemas of the N1b read tools.</summary>
    public static class ReadSchemas
    {
        private const string IdHelp = "Item id as returned by the other tools (a GUID, or path:0/2/5).";

        public const string ListModelsDescription =
            "Lists the loaded and appended models: index, file name, source file name (the design file, e.g. the .rvt) and the id of each root item. Paged.";

        public const string SelectionTreeDescription =
            "Lists the selection tree below item_id (omit it to start at the top, where level 1 is the model roots), down to 'depth' levels (default 1), "
            + "as a flat pre-order list: id, pathId, name, class, depth, hasChildren. Paged with limit and offset; complete=false means the walk was cut short.";

        public const string ItemPropertiesDescription =
            "Property categories and values of one item, as display strings (paged over the properties). 'revit' holds the Revit ElementId and UniqueId "
            + "when the file carries them, taken from the item or else its nearest ancestor that has them. categories (display names, any case) "
            + "returns only those; total and paging then count the filtered properties. 'revit' is found either way.";

        public const string SearchDescription =
            "Finds items by one property: category and property are the display names exactly as in the Properties window; op equals | contains | exists; "
            + "value compares the display string ignoring case (booleans are Yes/No). Returns a page of items and the total. "
            + "Example: {\"category\":\"Element\",\"property\":\"Category\",\"op\":\"equals\",\"value\":\"Walls\"}.";

        public const string CurrentSelectionDescription = "The items currently selected in the Navisworks window. Paged.";

        public const string SelectItemsDescription =
            "Replaces the selection in the Navisworks window with these items (an empty list clears it). Changes only what is selected on screen, never the model. "
            + "If any id is not found, the selection is left unchanged.";

        public static Dictionary<string, object> ListModels() { return Paged(new Dictionary<string, object>(), 100, 500); }

        public static Dictionary<string, object> SelectionTree()
        {
            var props = new Dictionary<string, object>
            {
                { "item_id", Str(IdHelp + " Omit to start at the top of the tree.") },
                { "depth", new Dictionary<string, object> { { "type", "integer" }, { "minimum", 1 }, { "maximum", 10 }, { "description", "Levels below the start (default 1)." } } }
            };
            return Paged(props, 200, 1000);
        }

        public static Dictionary<string, object> ItemProperties()
        {
            var props = new Dictionary<string, object>
            {
                { "item_id", Str(IdHelp) },
                { "categories", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } },
                        { "description", "Only these property categories, by display name, e.g. [\"Element\", \"Element Properties\"]." }
                    }
                }
            };
            return Paged(props, 200, 1000, "item_id");
        }

        public static Dictionary<string, object> Search()
        {
            var props = new Dictionary<string, object>
            {
                { "category", Str("Property category display name, e.g. Element.") },
                { "property", Str("Property display name, e.g. Category.") },
                { "op", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "equals", "contains", "exists" } } } },
                { "value", new Dictionary<string, object>
                    {
                        { "type", new List<object> { "string", "number", "boolean" } },
                        { "description", "Value to compare with; omit for op exists." }
                    }
                }
            };
            return Paged(props, 100, 500, "category", "property", "op");
        }

        public static Dictionary<string, object> CurrentSelection() { return Paged(new Dictionary<string, object>(), 100, 500); }

        public static Dictionary<string, object> SelectItems()
        {
            var props = new Dictionary<string, object>
            {
                { "item_ids", new Dictionary<string, object>
                    {
                        { "type", "array" }, { "maxItems", 500 },
                        { "items", new Dictionary<string, object> { { "type", "string" } } },
                        { "description", IdHelp }
                    }
                }
            };
            return Obj(props, "item_ids");
        }

        private static Dictionary<string, object> Str(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        private static Dictionary<string, object> Paged(Dictionary<string, object> props, int defaultLimit, int maxLimit, params string[] required)
        {
            props["limit"] = new Dictionary<string, object>
            {
                { "type", "integer" }, { "minimum", 1 }, { "maximum", maxLimit }, { "description", "Page size (default " + defaultLimit + ")." }
            };
            props["offset"] = new Dictionary<string, object> { { "type", "integer" }, { "minimum", 0 }, { "description", "Items to skip." } };
            return Obj(props, required);
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> props, params string[] required)
        {
            var d = new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "additionalProperties", false } };
            if (required.Length > 0) { d["required"] = new List<object>(required); }
            return d;
        }
    }
}
