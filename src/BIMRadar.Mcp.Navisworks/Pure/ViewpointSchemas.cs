using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Descriptions and argument schemas of the viewpoint tools.</summary>
    public static class ViewpointSchemas
    {
        public const string ListDescription =
            "Lists the saved viewpoints and their folders: id, name, path and type. The id is the GUID, or path:0/2 "
            + "(positions; these change when viewpoints are added or removed). Paged.";

        public const string GoToDescription =
            "Shows one saved viewpoint (by id, Folder/Name or unique name), as clicking it in Navisworks does, including "
            + "anything stored with it. Changes the view only.";

        public const string SaveDescription =
            "Saves the current view as a viewpoint, optionally in a folder (created if missing). overwrite=true replaces the "
            + "viewpoint of the same name. dry_run defaults to true and only previews.";

        public const string ClashDescription =
            "Saves one viewpoint per clash result (result_ids) or element pair (pairs), at most 50, zoomed to the two items with "
            + "item 1 red, item 2 green and the rest faded. Results go into a folder named after their test. The colours are "
            + "temporary and it is not verified that the saved viewpoint keeps them (expect camera only). The user's view is "
            + "restored; all temporary colours on screen are removed. dry_run defaults to true and only previews.";

        public static Dictionary<string, object> List()
        {
            return Object(new Dictionary<string, object>
            {
                { "limit", Number("Rows per page, 1 to 500 (default 100).") },
                { "offset", Number("Rows to skip.") }
            });
        }

        public static Dictionary<string, object> GoTo()
        {
            return Object(new Dictionary<string, object> { { "viewpoint", Text("Id, Folder/Name or unique name.") } }, "viewpoint");
        }

        public static Dictionary<string, object> Save()
        {
            return Object(new Dictionary<string, object>
            {
                { "name", Text("Viewpoint name (no '/').") },
                { "folder", Text("Folder path such as Coordination/Level 1; default: top level.") },
                { "overwrite", Flag("Replace the viewpoint of the same name in that folder.", false) },
                { "dry_run", Flag("true (default): preview only.", true) }
            }, "name");
        }

        public static Dictionary<string, object> Clash()
        {
            var pair = Object(new Dictionary<string, object>
            {
                { "item1", Text("Item id (shown red).") }, { "item2", Text("Item id (shown green).") }
            }, "item1", "item2");
            return Object(new Dictionary<string, object>
            {
                { "result_ids", Array(Text("Clash result id."), "Clash results (or give 'pairs').") },
                { "pairs", Array(pair, "Element pairs (or give 'result_ids').") },
                { "test", Text("Clash test name or id: limits the search for result_ids; names the folder for pairs.") },
                { "folder", Text("Folder for pairs (default 'BIMRadar pairs').") },
                { "overwrite", Flag("Replace viewpoints of the same name.", false) },
                { "dry_run", Flag("true (default): preview only.", true) }
            });
        }

        private static Dictionary<string, object> Object(Dictionary<string, object> properties, params string[] required)
        {
            var d = new Dictionary<string, object> { { "type", "object" }, { "properties", properties }, { "additionalProperties", false } };
            if (required.Length > 0) { d["required"] = new List<object>(required); }
            return d;
        }

        private static Dictionary<string, object> Text(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        private static Dictionary<string, object> Number(string description)
        {
            return new Dictionary<string, object> { { "type", "integer" }, { "description", description } };
        }

        private static Dictionary<string, object> Flag(string description, bool fallback)
        {
            return new Dictionary<string, object> { { "type", "boolean" }, { "default", fallback }, { "description", description } };
        }

        private static Dictionary<string, object> Array(Dictionary<string, object> items, string description)
        {
            return new Dictionary<string, object>
            {
                { "type", "array" }, { "items", items }, { "minItems", 1 }, { "maxItems", 50 }, { "description", description }
            };
        }
    }
}
