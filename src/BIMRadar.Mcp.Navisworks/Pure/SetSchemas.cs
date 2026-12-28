using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Descriptions and argument schemas of the set tools.</summary>
    public static class SetSchemas
    {
        private const string ConditionHelp = "{category, property, op: equals|contains|exists|not_equals, value}. category and property are "
            + "display names exactly as in the Properties window.";

        public const string CreateSearchDescription =
            "Creates a search set (saved search, re-evaluated by Navisworks as the model changes) from property conditions. 'conditions' are ANDed; "
            + "or use 'or_groups' (a list of condition lists, ORed). Each condition: " + ConditionHelp + " The preview counts the items found now. "
            + "An existing set is replaced in place only with overwrite=true. dry_run defaults to true.";

        public const string CreateSelectionDescription =
            "Creates a selection set (a fixed list of items) from item_ids or from the current selection (from_selection=true). "
            + "An existing set is replaced only with overwrite=true. dry_run defaults to true.";

        public const string ListDescription =
            "Lists the folders, search sets and selection sets: name, path, type, and item count of selection sets (of search sets only with "
            + "count_search=true, which runs them). Paged.";

        public const string DeleteDescription =
            "Deletes one set or folder, by path or unique name. A folder with contents needs include_contents=true. dry_run defaults to true. "
            + "Asks the user in Navisworks before deleting.";

        public static Dictionary<string, object> CreateSearch()
        {
            var props = Target();
            props["conditions"] = new Dictionary<string, object>
            {
                { "type", "array" }, { "items", Condition() }, { "description", "Conditions that must all hold: " + ConditionHelp }
            };
            props["or_groups"] = new Dictionary<string, object>
            {
                { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "array" }, { "items", Condition() } } },
                { "description", "Alternative to 'conditions': items matching all conditions of any one group." }
            };
            return Obj(props, "name");
        }

        public static Dictionary<string, object> CreateSelection()
        {
            var props = Target();
            props["item_ids"] = new Dictionary<string, object>
            {
                { "type", "array" }, { "maxItems", 5000 }, { "items", new Dictionary<string, object> { { "type", "string" } } },
                { "description", "Item ids as returned by the read tools." }
            };
            props["from_selection"] = Bool("Use the items selected in the Navisworks window.");
            return Obj(props, "name");
        }

        public static Dictionary<string, object> List()
        {
            var props = new Dictionary<string, object>
            {
                { "count_search", Bool("Also run search sets to count their items.") },
                { "limit", new Dictionary<string, object> { { "type", "integer" }, { "minimum", 1 }, { "maximum", 500 }, { "description", "Page size (default 100)." } } },
                { "offset", new Dictionary<string, object> { { "type", "integer" }, { "minimum", 0 } } }
            };
            return Obj(props);
        }

        public static Dictionary<string, object> Delete()
        {
            var props = new Dictionary<string, object>
            {
                { "set", Str("Set or folder: full path (Folder/Set) or unique name.") },
                { "include_contents", Bool("Delete a folder together with what is in it.") }
            };
            DryRun(props);
            return Obj(props, "set");
        }

        internal static Dictionary<string, object> Condition()
        {
            return new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", new Dictionary<string, object>
                    {
                        { "category", Str("Property category, e.g. Element.") },
                        { "property", Str("Property, e.g. Category.") },
                        { "op", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "equals", "contains", "exists", "not_equals" } } } },
                        { "value", new Dictionary<string, object> { { "type", new List<object> { "string", "number", "boolean" } } } }
                    }
                },
                { "required", new List<object> { "category", "property", "op" } }
            };
        }

        private static Dictionary<string, object> Target()
        {
            var props = new Dictionary<string, object>
            {
                { "name", Str("Set name (no '/').") },
                { "folder", Str("Folder path such as Coordination/Ducts; missing folders are created. Omit for the top level.") },
                { "overwrite", Bool("Replace the set of this name in this folder.") }
            };
            DryRun(props);
            return props;
        }

        private static void DryRun(Dictionary<string, object> props)
        {
            props["dry_run"] = new Dictionary<string, object> { { "type", "boolean" }, { "default", true } };
        }

        private static Dictionary<string, object> Str(string description)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description } };
        }

        private static Dictionary<string, object> Bool(string description)
        {
            return new Dictionary<string, object> { { "type", "boolean" }, { "description", description } };
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> props, params string[] required)
        {
            var d = new Dictionary<string, object> { { "type", "object" }, { "properties", props }, { "additionalProperties", false } };
            if (required.Length > 0) { d["required"] = new List<object>(required); }
            return d;
        }
    }
}
