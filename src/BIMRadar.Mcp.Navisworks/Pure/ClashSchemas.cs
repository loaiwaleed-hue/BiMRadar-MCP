using System.Collections.Generic;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Descriptions and argument schemas of the clash tools.</summary>
    public static class ClashSchemas
    {
        private const string WriteNote = " dry_run defaults to true and only previews; dry_run=false applies it as one Navisworks undo step "
            + "(not yet verified that Undo reverts Clash Detective changes).";

        public const string ListTestsDescription =
            "Lists the Clash Detective tests: id, name, status, last run and result counts by status (New, Active, Reviewed, Approved, Resolved). Paged.";

        public const string GetResultsDescription =
            "Results of one clash test, paged, optionally filtered by status, group and result ids: id, name, status, group, distanceMm, centerMm, "
            + "item1 and item2 (item id, name, class, Revit elementId / uniqueId when the file carries them), assignedTo and comments "
            + "(commentsError when they cannot be read). group_by_element=true collapses results to unique element pairs (clashes often sit on "
            + "pieces of an element, such as wall layers): pairs with both elements, result count and ids, deepest distance, statuses and level, "
            + "plus resultTotal and pairTotal; limit / offset then count pairs.";

        private const string PriorityNote = " priority and responsible (optional) are kept for this test in the project's clash rules file "
            + "and win over the clash matrix; \"\" clears one. Give them only as the user or the project's BEP states them, never a typical value.";

        public const string RunTestDescription =
            "Runs one clash test (test = name or id) or all of them (all = true). Replaces their results; this may not be undoable. "
            + "No question is asked in Navisworks (status, comments and assignments were kept on a new run when tried live). dry_run (default true) lists what would run. A long run can outlast the request: "
            + "it then still finishes in Navisworks." + PriorityNote + " (Only with 'test'.)";

        public const string SetStatusDescription = "Sets the status of up to 500 clash results." + WriteNote;
        public const string AssignDescription = "Sets 'assigned to' of up to 500 clash results (\"\" clears it)." + WriteNote;
        public const string CommentDescription = "Adds the same comment to up to 500 clash results." + WriteNote;

        public const string GroupDescription =
            "Groups results inside one test. by=list: the given result_ids into group_name (also moves them out of other groups). "
            + "by=level | grid | item1_property: only results not yet in a group, one group per value - level of item 1 "
            + "(Level/Name, Element/Level, Element/Reference Level, Element/Base Constraint, else Item/Layer), nearest grid intersection "
            + "of the clash point, or a property (category, property) of item 1 or its nearest ancestor. A group with the same name is reused. "
            + "At most 500 results per call." + WriteNote;

        public const string ExportDescription =
            "Writes a clash report (html or xml) into the BIMRadar exports folder (Documents\\BIMRadar\\Exports), for one test or all, "
            + "optionally filtered by status and group. dry_run (default true) only shows the path and count. An existing file is replaced "
            + "only with overwrite=true and allowExportOverwrite on. At most 5000 clashes. The html report has a dashboard and "
            + "what changed since the last report of all tests. pictures=true (html) adds a picture of up to 60 clashes, the "
            + "most important first; the 3D view moves while they are taken and is put back.";

        public const string CreateTestDescription =
            "Creates a clash test. selection_a / selection_b: a set name or path (the test stays linked to the set), or a list of item ids. "
            + "type hard | hard_conservative | clearance | duplicates (default hard), tolerance_mm (when omitted: that of the first matching rule "
            + "of the clash rules that has one, said in the preview; else 0). An existing test of this name is "
            + "changed only with overwrite=true. run=true also runs it and returns counts; running may not be undoable. "
            + "No question is asked in Navisworks." + PriorityNote + WriteNote;

        public const string UpdateTestDescription =
            "Changes an existing clash test: sets or items, type, tolerance_mm, self-intersect flags. Results stay until the test is run again. "
            + "When the test is changed and tolerance_mm is omitted, a matching rule's tolerance is used and said in the preview." + PriorityNote + WriteNote;

        public const string BetweenDescription =
            "Clashes A against B in one call. a and b: each an existing set name/path, or a list of conditions {category, property, op: "
            + "equals|contains|exists|not_equals, value} (ANDed; a list of lists is OR of groups). Creates or replaces the search sets "
            + "(default names 'BIMRadar \u2013 <name> \u2013 A' and '... B'), creates or updates the test <name>, runs it, and returns counts by status, "
            + "resultIds and the first results. Replaces previous results and may not be undoable. No question is asked in Navisworks. "
            + "dry_run (default true) counts the items of both sides without changing anything. group_by_element=true returns unique element "
            + "pairs ('pairs', at most 'results') instead of raw results. When tolerance_mm is omitted, a matching rule's tolerance is used "
            + "and said in the preview, else 0." + PriorityNote;

        public static Dictionary<string, object> CreateTest()
        {
            var props = new Dictionary<string, object>
            {
                { "name", Str("Test name.") },
                { "run", Bool("Also run the test.") },
                { "overwrite", Bool("Change the test of this name if there is one.") }
            };
            TestSettings(props);
            PriorityArguments(props);
            DryRun(props);
            return Obj(props, "name", "selection_a", "selection_b");
        }

        public static Dictionary<string, object> UpdateTest()
        {
            var props = new Dictionary<string, object> { { "test", Str("Test name or id.") } };
            TestSettings(props);
            PriorityArguments(props);
            DryRun(props);
            return Obj(props, "test");
        }

        public static Dictionary<string, object> Between()
        {
            var props = new Dictionary<string, object>
            {
                { "name", Str("Test name; also used in the default set names (no '/').") },
                { "a", SideOrConditions() },
                { "b", SideOrConditions() },
                { "a_name", Str("Name of the search set made from a's conditions.") },
                { "b_name", Str("Name of the search set made from b's conditions.") },
                { "folder", Str("Folder path for the search sets.") },
                { "group_by_element", Bool("Return unique element pairs instead of raw results.") },
                { "results", new Dictionary<string, object>
                    {
                        { "type", "integer" }, { "minimum", 1 }, { "maximum", 50 }, { "description", "How many results to return (default 20)." }
                    }
                }
            };
            TypeAndTolerance(props);
            PriorityArguments(props);
            DryRun(props);
            return Obj(props, "name", "a", "b");
        }

        private static void PriorityArguments(Dictionary<string, object> props)
        {
            props["priority"] = Str("Priority label of this test, as the project names it.");
            props["responsible"] = Str("Party that solves this test's clashes.");
        }

        private static Dictionary<string, object> SideOrConditions()
        {
            return new Dictionary<string, object>
            {
                { "type", new List<object> { "string", "array" } }, { "items", SetSchemas.Condition() },
                { "description", "An existing set name or path, or a list of conditions (a list of lists for OR groups)." }
            };
        }

        private static void TestSettings(Dictionary<string, object> props)
        {
            foreach (string side in new[] { "selection_a", "selection_b" })
            {
                props[side] = new Dictionary<string, object>
                {
                    { "type", new List<object> { "string", "array" } }, { "description", "A set name or path, or a list of item ids." }
                };
            }
            TypeAndTolerance(props);
        }

        private static void TypeAndTolerance(Dictionary<string, object> props)
        {
            props["type"] = new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object>(ClashTestTypes.Names) } };
            props["tolerance_mm"] = new Dictionary<string, object> { { "type", "number" }, { "minimum", 0 } };
            props["self_intersect_a"] = Bool("Also clash side A against itself.");
            props["self_intersect_b"] = Bool("Also clash side B against itself.");
        }

        public static Dictionary<string, object> ListTests()
        {
            var props = new Dictionary<string, object>();
            Paging(props, 100);
            return Obj(props);
        }

        public static Dictionary<string, object> GetResults()
        {
            var props = new Dictionary<string, object> { { "test", Str("Test name or id.") } };
            Filter(props);
            props["result_ids"] = Ids();
            props["group_by_element"] = Bool("Collapse results to unique element pairs (default false).");
            Paging(props, 50);
            return Obj(props, "test");
        }

        public static Dictionary<string, object> RunTest()
        {
            var props = new Dictionary<string, object> { { "test", Str("Test name or id.") }, { "all", Bool("Run every test.") } };
            PriorityArguments(props);
            DryRun(props);
            return Obj(props);
        }

        public static Dictionary<string, object> SetStatus()
        {
            var props = Edit();
            props["status"] = StatusEnum();
            DryRun(props);
            return Obj(props, "result_ids", "status");
        }

        public static Dictionary<string, object> Assign()
        {
            var props = Edit();
            props["assigned_to"] = Str("Person or team; \"\" clears it.");
            DryRun(props);
            return Obj(props, "result_ids", "assigned_to");
        }

        public static Dictionary<string, object> Comment()
        {
            var props = Edit();
            props["comment"] = Str("Comment text, at most 2000 characters.");
            DryRun(props);
            return Obj(props, "result_ids", "comment");
        }

        public static Dictionary<string, object> Group()
        {
            var props = new Dictionary<string, object>
            {
                { "test", Str("Test name or id.") },
                { "by", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "list", "level", "grid", "item1_property" } } } },
                { "result_ids", Ids() },
                { "group_name", Str("Group name, for by=list.") },
                { "category", Str("Property category, for by=item1_property.") },
                { "property", Str("Property name, for by=item1_property.") }
            };
            DryRun(props);
            return Obj(props, "test", "by");
        }

        public static Dictionary<string, object> Export()
        {
            var props = new Dictionary<string, object>
            {
                { "format", new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object> { "html", "xml" } } } },
                { "test", Str("Test name or id; omit for all tests.") },
                { "file_name", Str("File name without folder. Default: clash-report-<time>.") },
                { "overwrite", Bool("Replace an existing file (also needs allowExportOverwrite).") },
                { "pictures", Bool("Add pictures of the clashes (html only). Default false.") },
                { "model_3d", Bool("Add a 3D model of the clashing elements and what is around them (html only). Default false.") }
            };
            Filter(props);
            DryRun(props);
            return Obj(props);
        }

        private static Dictionary<string, object> Edit()
        {
            return new Dictionary<string, object> { { "result_ids", Ids() }, { "test", Str("Only look in this test (name or id); faster.") } };
        }

        private static Dictionary<string, object> Ids()
        {
            return new Dictionary<string, object>
            {
                { "type", "array" }, { "maxItems", ClashArgs.MaxResultIds },
                { "items", new Dictionary<string, object> { { "type", "string" } } },
                { "description", "Clash result ids from get_clash_results." }
            };
        }

        private static Dictionary<string, object> StatusEnum()
        {
            return new Dictionary<string, object> { { "type", "string" }, { "enum", new List<object>(ClashStatus.All) } };
        }

        private static void Filter(Dictionary<string, object> props)
        {
            props["status"] = new Dictionary<string, object>
            {
                { "type", new List<object> { "string", "array" } }, { "items", StatusEnum() },
                { "description", "One status or several: " + string.Join(", ", ClashStatus.All) + "." }
            };
            props["group"] = Str("Group name or id; \"\" for results not in a group.");
        }

        private static void Paging(Dictionary<string, object> props, int fallback)
        {
            props["limit"] = new Dictionary<string, object> { { "type", "integer" }, { "minimum", 1 }, { "maximum", 500 }, { "description", "Page size (default " + fallback + ")." } };
            props["offset"] = new Dictionary<string, object> { { "type", "integer" }, { "minimum", 0 } };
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
