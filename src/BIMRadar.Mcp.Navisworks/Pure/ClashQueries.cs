using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>Argument reading and lookups shared by the clash tools.</summary>
    public static class ClashArgs
    {
        public const int MaxResultIds = 500;

        /// <summary>A required, non-empty list of result ids without duplicates.</summary>
        public static IList<string> ResultIds(Dictionary<string, object> args)
        {
            object v;
            var list = args != null && args.TryGetValue("result_ids", out v) ? v as List<object> : null;
            if (list == null || list.Count == 0) { throw Bad("'result_ids' is required and must be a non-empty array of clash result ids."); }
            if (list.Count > MaxResultIds) { throw Bad("'result_ids' takes at most " + MaxResultIds + " ids (got " + list.Count + ")."); }
            var ids = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in list)
            {
                var s = item as string;
                if (s == null || s.Trim().Length == 0) { throw Bad("'result_ids' must contain non-empty strings only."); }
                if (seen.Add(s.Trim())) { ids.Add(s.Trim()); }
            }
            return ids;
        }

        /// <summary>A test by id, or else by name (exact, ignoring case). An ambiguous name is refused.</summary>
        public static ClashTestEntry FindTest(IList<ClashTestEntry> tests, string nameOrId)
        {
            foreach (ClashTestEntry t in tests)
            {
                if (string.Equals(t.Id, nameOrId, StringComparison.OrdinalIgnoreCase)) { return t; }
            }
            var byName = new List<ClashTestEntry>();
            foreach (ClashTestEntry t in tests)
            {
                if (string.Equals(t.Name, nameOrId, StringComparison.OrdinalIgnoreCase)) { byName.Add(t); }
            }
            if (byName.Count == 1) { return byName[0]; }
            if (byName.Count > 1)
            {
                var ids = new List<string>();
                foreach (ClashTestEntry t in byName) { ids.Add(t.Id); }
                throw Bad("Several clash tests are named '" + nameOrId + "'; use the id: " + string.Join(", ", ids) + ".");
            }
            throw Bad("No clash test '" + TextLimit.Cap(nameOrId, 100) + "'. Use list_clash_tests for names and ids.");
        }

        /// <summary>
        /// The results with these ids, in the same order, with their tests. Searches one test or all of them and
        /// fails as a whole when any id is missing.
        /// </summary>
        public static IList<KeyValuePair<ClashTestEntry, ClashResultEntry>> FindResults<T>(IClashStore<T> store,
            IList<ClashTestEntry> tests, IList<string> ids) where T : class
        {
            var slots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ids.Count; i++) { slots[ids[i]] = i; }
            var found = new KeyValuePair<ClashTestEntry, ClashResultEntry>[ids.Count];
            int missing = ids.Count;
            foreach (ClashTestEntry test in tests)
            {
                if (missing == 0) { break; }
                foreach (ClashResultEntry r in store.Results(test))
                {
                    int i;
                    if (r.Id == null || !slots.TryGetValue(r.Id, out i) || found[i].Value != null) { continue; }
                    found[i] = new KeyValuePair<ClashTestEntry, ClashResultEntry>(test, r);
                    if (--missing == 0) { break; }
                }
            }
            for (int i = 0; i < ids.Count; i++)
            {
                if (found[i].Value == null)
                {
                    throw Bad("No clash result with id '" + TextLimit.Cap(ids[i], 80) + "'. Use get_clash_results for ids "
                        + "(they can change when a test is run again).");
                }
            }
            return found;
        }

        internal static RpcException Bad(string message) { return new RpcException(ErrorCodes.InvalidParams, message); }
    }

    /// <summary>The status and group filter of get_clash_results.</summary>
    public sealed class ClashFilter
    {
        private readonly HashSet<string> _statuses;
        private readonly string _group;

        private ClashFilter(HashSet<string> statuses, string group)
        {
            _statuses = statuses;
            _group = group;
        }

        /// <summary>'status' is one status or an array; 'group' a group name or id, "" meaning not in a group.</summary>
        public static ClashFilter Parse(Dictionary<string, object> args)
        {
            HashSet<string> statuses = null;
            string group = null;
            object v;
            if (args != null && args.TryGetValue("status", out v) && v != null)
            {
                var many = v as List<object>;
                statuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object one in many ?? new List<object> { v })
                {
                    var s = one as string;
                    if (s == null) { throw ClashArgs.Bad("'status' must be a string or an array of strings."); }
                    statuses.Add(ClashStatus.Parse(s));
                }
                if (statuses.Count == 0) { statuses = null; }
            }
            if (args != null && args.TryGetValue("group", out v) && v != null)
            {
                group = v as string;
                if (group == null) { throw ClashArgs.Bad("'group' must be a string."); }
            }
            return new ClashFilter(statuses, group);
        }

        public bool Matches(ClashResultEntry r)
        {
            if (_statuses != null && !_statuses.Contains(r.Status ?? "")) { return false; }
            if (_group == null) { return true; }
            if (_group.Length == 0) { return r.GroupName == null; }
            return string.Equals(r.GroupName, _group, StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.GroupId, _group, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>list_clash_tests and get_clash_results: arguments in, JSON-ready result out.</summary>
    public static class ClashQueries<T> where T : class
    {
        public const int DefaultResultLimit = 50;
        public const int MaxResultLimit = 500;
        public const int MaxComments = 20;
        private const int CommentCap = 500;

        public static Dictionary<string, object> ListTests(IClashStore<T> store, Dictionary<string, object> args)
        {
            IList<ClashTestEntry> tests = store.Tests();
            PageWindow page = PageWindow.Create(args, tests.Count, 100, 500);
            var list = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                ClashTestEntry t = tests[i];
                int total;
                Dictionary<string, object> counts = ClashStatus.Count(store.Results(t), out total);
                list.Add(new Dictionary<string, object>
                {
                    { "id", t.Id }, { "name", t.Name }, { "status", t.Status }, { "lastRun", Time(t.LastRun) },
                    { "resultCount", total }, { "resultsByStatus", counts }
                });
            }
            var result = new Dictionary<string, object> { { "tests", list } };
            page.AddTo(result);
            return result;
        }

        public static Dictionary<string, object> GetResults(IClashStore<T> store, INavisModel<T> model, PathCache cache,
            Dictionary<string, object> args, ScanBudget budget)
        {
            string wanted = ReadArgs.Text(args, "test", true);
            ClashFilter filter = ClashFilter.Parse(args);
            PageWindow.Create(args, 0, DefaultResultLimit, MaxResultLimit);
            ClashTestEntry test = ClashArgs.FindTest(store.Tests(), wanted);
            double mm = LengthUnits.RequireMillimetres(store.Units);

            // Optional: only these results (ids that are not in the test are simply not returned).
            HashSet<string> only = null;
            object raw;
            if (args.TryGetValue("result_ids", out raw) && raw != null)
            {
                only = new HashSet<string>(ClashArgs.ResultIds(args), StringComparer.OrdinalIgnoreCase);
            }

            var matching = new List<ClashResultEntry>();
            foreach (ClashResultEntry r in store.Results(test))
            {
                if (filter.Matches(r) && (only == null || (r.Id != null && only.Contains(r.Id)))) { matching.Add(r); }
            }

            PageWindow page = PageWindow.Create(args, matching.Count, DefaultResultLimit, MaxResultLimit);
            var locator = new ItemLocator<T>(model, cache);
            if (GroupByElement(args))
            {
                ElementPairs<T> pairs = ElementPairs<T>.Build(store, model, locator, matching, budget);
                PageWindow window = PageWindow.Create(args, pairs.Count, DefaultResultLimit, MaxResultLimit);
                var grouped = new Dictionary<string, object>
                {
                    { "testId", test.Id }, { "test", test.Name }, { "resultTotal", matching.Count }, { "pairTotal", pairs.Count },
                    { "pairs", pairs.Rows(window.Offset, window.Returned, mm) }
                };
                window.AddTo(grouped);
                if (!pairs.Complete)
                {
                    grouped["complete"] = false;
                    grouped["resultsExamined"] = pairs.Examined;
                    grouped["note"] = "Stopped early to stay within the request time: pairs cover only the first " + pairs.Examined
                        + " of " + matching.Count + " results. Filter by status or group.";
                }
                return grouped;
            }
            var list = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                // Reading both items' properties is the slow part; always return at least one result.
                if (!budget.Take() && list.Count > 0) { break; }
                list.Add(Describe(store, model, locator, matching[i], mm));
            }

            var result = new Dictionary<string, object> { { "testId", test.Id }, { "test", test.Name }, { "results", list } };
            page.AddTo(result);
            if (list.Count < page.Returned)
            {
                result["returned"] = list.Count;
                result["truncated"] = true;
                result["nextOffset"] = page.Offset + list.Count;
                result["note"] = "Stopped early to stay within the request time; continue with nextOffset.";
            }
            return result;
        }

        internal static bool GroupByElement(Dictionary<string, object> args)
        {
            object v;
            if (args == null || !args.TryGetValue("group_by_element", out v) || v == null) { return false; }
            if (!(v is bool)) { throw ClashArgs.Bad("'group_by_element' must be true or false."); }
            return (bool)v;
        }

        public static Dictionary<string, object> Describe(IClashStore<T> store, INavisModel<T> model, ItemLocator<T> locator,
            ClashResultEntry r, double mm)
        {
            ClashDetails<T> details = store.Details(r);
            var d = new Dictionary<string, object>();
            d["id"] = r.Id;
            d["name"] = r.Name;
            d["status"] = r.Status;
            if (r.GroupName != null)
            {
                d["group"] = r.GroupName;
                d["groupId"] = r.GroupId;
            }
            if (details.Distance.HasValue) { d["distanceMm"] = LengthUnits.Round(details.Distance.Value * mm); }
            if (details.Center != null)
            {
                d["centerMm"] = new Dictionary<string, object>
                {
                    { "x", LengthUnits.Round(details.Center[0] * mm) },
                    { "y", LengthUnits.Round(details.Center[1] * mm) },
                    { "z", LengthUnits.Round(details.Center[2] * mm) }
                };
            }
            if (details.Item1 != null) { d["item1"] = ReadTools<T>.DescribeWithRevit(model, locator, details.Item1); }
            if (details.Item2 != null) { d["item2"] = ReadTools<T>.DescribeWithRevit(model, locator, details.Item2); }
            d["assignedTo"] = details.AssignedTo ?? "";
            if (!string.IsNullOrEmpty(details.ApprovedBy)) { d["approvedBy"] = details.ApprovedBy; }
            if (details.Created.HasValue) { d["created"] = Time(details.Created); }
            try { AddComments(d, store.Comments(r)); }
            catch (CommentsUnavailableException ex) { d["commentsError"] = ex.Message; }
            return d;
        }

        /// <summary>The latest comments, oldest first.</summary>
        private static void AddComments(Dictionary<string, object> d, IList<ClashComment> comments)
        {
            var list = new List<object>();
            for (int i = Math.Max(0, comments.Count - MaxComments); i < comments.Count; i++)
            {
                ClashComment c = comments[i];
                list.Add(new Dictionary<string, object>
                {
                    { "author", c.Author ?? "" }, { "text", TextLimit.Cap(c.Body ?? "", CommentCap) }, { "created", Time(c.Created) }
                });
            }
            d["comments"] = list;
            if (comments.Count > MaxComments) { d["commentCount"] = comments.Count; }
        }

        public static string Time(DateTime? t)
        {
            return t.HasValue ? t.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "";
        }
    }
}
