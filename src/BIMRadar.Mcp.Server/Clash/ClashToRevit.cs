using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>
    /// The clash_to_revit meta tool: reads clash items in Navisworks, finds their elements in the running Revit
    /// sessions and optionally selects, frames or colours them there. It only calls tools the two plugins already
    /// offer, so every Revit change keeps Revit's own gates, preview and single undo step.
    /// </summary>
    internal sealed partial class ClashToRevit
    {
        internal const int MaxResults = 50;
        // The colours Navisworks Clash Detective uses for the two sides.
        internal const string Item1Color = "#FF0000";
        internal const string Item2Color = "#00FF00";

        private const string Found = "found";
        private const string NotFound = "not_found";
        private const string DocumentNotOpen = "document_not_open";
        private const string LinkedNotOpen = "linked_model_not_open";
        private const string Failed = "error";

        private static readonly string[] SideKeys = { "item1", "item2" };

        private readonly HostClient _revit;
        private readonly HostClient _navisworks;
        private readonly string _userName;
        private readonly List<string> _notes = new List<string>();

        internal ClashToRevit(HostClient revit, HostClient navisworks, string userName)
        {
            _revit = revit;
            _navisworks = navisworks;
            _userName = userName;
        }

        private sealed class Request
        {
            internal string Test;
            internal List<string> Ids;
            internal string Action;
            internal bool? DryRun;
            internal object ViewId;
            internal string ViewName;
            internal Dictionary<string, string> DocumentMap;
        }

        /// <summary>One clashing item: what Navisworks says about it and what was found in Revit.</summary>
        private sealed class Side
        {
            internal string Clash;
            internal int Index;                 // 0 = item1, 1 = item2
            internal string ItemId;
            internal string ItemName;
            internal int? ModelIndex;
            internal long? ElementId;
            internal string UniqueId;
            internal List<string> Sources = new List<string>();

            internal string Status;
            internal string Reason;
            internal RevitDoc Doc;
            internal Dictionary<string, object> Element;
            internal string MatchedBy;
            internal bool DocumentMatched;
        }

        /// <summary>Returns the structured result; <paramref name="failed"/> is true when a Revit action failed.</summary>
        internal Dictionary<string, object> Run(Dictionary<string, object> args, out bool failed)
        {
            Request request = Parse(args);
            string testId, testName;
            List<Dictionary<string, object>> clashes = ReadClashes(request, out testId, out testName);
            var sides = new List<Side>();
            var rows = new List<object>();
            var perClash = new List<Side[]>();
            foreach (Dictionary<string, object> clash in clashes)
            {
                var pair = new Side[2];
                for (int i = 0; i < 2; i++)
                {
                    pair[i] = ReadSide(clash, i);
                    if (pair[i] != null) { sides.Add(pair[i]); }
                }
                perClash.Add(pair);
            }
            ReadSources(sides);

            var docs = new List<RevitDoc>();
            failed = false;
            List<object> actions;
            try
            {
                OpenSessions(docs);
                var cache = new Dictionary<string, Side>(StringComparer.OrdinalIgnoreCase);
                foreach (Side side in sides) { Resolve(side, docs, request, cache); }
                actions = Act(request, clashes, sides, out failed);
            }
            finally
            {
                foreach (RevitDoc doc in docs) { doc.Close(); }
            }

            for (int i = 0; i < clashes.Count; i++)
            {
                var row = new Dictionary<string, object>();
                Copy(clashes[i], row, "id", "name", "status", "distanceMm");
                for (int k = 0; k < 2; k++)
                {
                    row[SideKeys[k]] = perClash[i][k] != null
                        ? Describe(perClash[i][k])
                        : new Dictionary<string, object> { { "status", NotFound }, { "reason", "Navisworks reports no item on this side." } };
                }
                rows.Add(row);
            }

            var summary = new Dictionary<string, object>();
            foreach (string s in new[] { Found, NotFound, DocumentNotOpen, LinkedNotOpen, Failed })
            {
                summary[s] = sides.Count(x => x.Status == s);
            }

            var sessions = new List<object>();
            foreach (RevitDoc doc in docs)
            {
                var d = new Dictionary<string, object> { { "pid", doc.Info.Pid }, { "document", doc.Title }, { "attached", doc.Attached } };
                if (doc.Error != null) { d["error"] = doc.Error; }
                sessions.Add(d);
            }
            if (docs.Count == 0) { _notes.Add("No Revit session with BIMRadar MCP is running, so no element could be looked up."); }

            var result = new Dictionary<string, object>();
            result["testId"] = testId;
            result["test"] = testName;
            result["action"] = request.Action;
            result["clashes"] = rows;
            result["summary"] = summary;
            result["revitSessions"] = sessions;
            if (request.Action != "find") { result["actions"] = actions; }
            if (_notes.Count > 0) { result["notes"] = new List<object>(_notes.ToArray()); }
            return result;
        }

        // ------------------------------------------------------------------ arguments

        private static Request Parse(Dictionary<string, object> args)
        {
            string[] known = { "test", "result_ids", "action", "dry_run", "view_id", "view_name", "document_map" };
            foreach (string key in args.Keys)
            {
                if (!known.Contains(key)) { throw new ServerToolException("Unknown argument '" + key + "'. Expected: " + string.Join(", ", known) + "."); }
            }
            var r = new Request { Test = Text(args, "test"), Action = (Text(args, "action") ?? "find").ToLowerInvariant() };
            if (r.Test == null) { throw new ServerToolException("'test' is required: the clash test name or id (see list_clash_tests)."); }
            if (r.Action != "find" && r.Action != "select" && r.Action != "show_3d" && r.Action != "color")
            {
                throw new ServerToolException("'action' must be find, select, show_3d or color.");
            }

            object v;
            var list = args.TryGetValue("result_ids", out v) ? v as List<object> : null;
            if (list == null || list.Count == 0 || list.Any(x => string.IsNullOrWhiteSpace(x as string)))
            {
                throw new ServerToolException("'result_ids' is required: a non-empty array of clash result ids from get_clash_results.");
            }
            r.Ids = list.Select(x => ((string)x).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (r.Ids.Count > MaxResults) { throw new ServerToolException("'result_ids' takes at most " + MaxResults + " ids (got " + r.Ids.Count + ")."); }

            if (args.TryGetValue("dry_run", out v) && v != null)
            {
                if (!(v is bool)) { throw new ServerToolException("'dry_run' must be true or false."); }
                r.DryRun = (bool)v;
            }
            if (args.TryGetValue("view_id", out v) && v != null)
            {
                if (r.Action != "color") { throw new ServerToolException("'view_id' is only used with action color."); }
                r.ViewId = v;
            }
            r.ViewName = Text(args, "view_name");
            if (r.ViewName != null && r.Action != "show_3d") { throw new ServerToolException("'view_name' is only used with action show_3d."); }
            if (args.TryGetValue("document_map", out v) && v != null)
            {
                var map = v as Dictionary<string, object>;
                if (map == null || map.Values.Any(x => string.IsNullOrWhiteSpace(x as string)))
                {
                    throw new ServerToolException("'document_map' must be an object of source file name to Revit document title.");
                }
                r.DocumentMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in map) { r.DocumentMap[DocumentNames.Stem(kv.Key)] = (string)kv.Value; }
            }
            return r;
        }

        // ------------------------------------------------------------------ Navisworks

        private Dictionary<string, object> Navisworks(string tool, Dictionary<string, object> args)
        {
            return Dict(_navisworks.Call(tool, args)) ?? new Dictionary<string, object>();
        }

        /// <summary>The requested results, in the order asked for.</summary>
        private List<Dictionary<string, object>> ReadClashes(Request request, out string testId, out string testName)
        {
            _navisworks.EnsureConnected();
            if (!_navisworks.HasTool("get_clash_results"))
            {
                throw new ServerToolException("The attached Navisworks session has no clash tools."
                    + (string.IsNullOrEmpty(_navisworks.ToolsNote) ? " They need Navisworks Manage." : " " + _navisworks.ToolsNote));
            }

            testId = null;
            testName = null;
            var found = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            var wanted = new HashSet<string>(request.Ids, StringComparer.OrdinalIgnoreCase);
            long offset = 0;
            while (found.Count < wanted.Count)
            {
                // result_ids narrows the reply in current plugins; an older plugin ignores it and we page through the test.
                Dictionary<string, object> page = Navisworks("get_clash_results", new Dictionary<string, object>
                {
                    { "test", request.Test },
                    { "result_ids", new List<object>(request.Ids) },
                    { "limit", 500L },
                    { "offset", offset }
                });
                testId = Str(page, "testId");
                testName = Str(page, "test");
                foreach (Dictionary<string, object> r in Dicts(page, "results"))
                {
                    string id = Str(r, "id");
                    if (id != null && wanted.Contains(id)) { found[id] = r; }
                }
                long? next = Long(page, "nextOffset");
                if (!next.HasValue || next.Value <= offset) { break; }
                offset = next.Value;
            }

            List<string> missing = request.Ids.Where(id => !found.ContainsKey(id)).ToList();
            if (missing.Count > 0)
            {
                throw new ServerToolException("No clash result with id " + string.Join(", ", missing) + " in test '" + testName
                    + "'. Use get_clash_results for ids (they can change when a test is run again).");
            }
            return request.Ids.Select(id => found[id]).ToList();
        }

        private static Side ReadSide(Dictionary<string, object> clash, int index)
        {
            Dictionary<string, object> item = Dict(Value(clash, SideKeys[index]));
            if (item == null) { return null; }
            var side = new Side
            {
                Clash = Str(clash, "name") ?? Str(clash, "id"),
                Index = index,
                ItemId = Str(item, "id"),
                ItemName = Str(item, "name")
            };
            string path = Str(item, "pathId");
            int model;
            if (path != null && path.StartsWith("path:", StringComparison.Ordinal)
                && int.TryParse(path.Substring(5).Split('/')[0], NumberStyles.None, CultureInfo.InvariantCulture, out model))
            {
                side.ModelIndex = model;
            }
            Dictionary<string, object> revit = Dict(Value(item, "revit"));
            if (revit != null)
            {
                side.ElementId = Long(revit, "elementId");
                side.UniqueId = Str(revit, "uniqueId");
            }
            return side;
        }

        /// <summary>Each item's source files, from the model its tree path starts in.</summary>
        private void ReadSources(List<Side> sides)
        {
            var models = new Dictionary<int, Dictionary<string, object>>();
            long offset = 0;
            while (true)
            {
                Dictionary<string, object> page = Navisworks("list_models", new Dictionary<string, object> { { "limit", 500L }, { "offset", offset } });
                foreach (Dictionary<string, object> m in Dicts(page, "models"))
                {
                    long? index = Long(m, "index");
                    if (index.HasValue) { models[(int)index.Value] = m; }
                }
                long? next = Long(page, "nextOffset");
                if (!next.HasValue || next.Value <= offset) { break; }
                offset = next.Value;
            }
            foreach (Side side in sides)
            {
                Dictionary<string, object> m;
                if (!side.ModelIndex.HasValue || !models.TryGetValue(side.ModelIndex.Value, out m)) { continue; }
                // The design file first, then the file Navisworks loaded.
                AddSource(side, Str(m, "sourcePath") ?? Str(m, "sourceFileName"));
                AddSource(side, Str(m, "path") ?? Str(m, "fileName"));
            }
        }

        private static void AddSource(Side side, string source)
        {
            if (!string.IsNullOrWhiteSpace(source) && !side.Sources.Contains(source)) { side.Sources.Add(source); }
        }

        /// <summary>The item's own "Source File" property: a combined NWD hides the design files behind one model.</summary>
        private bool AddItemSource(Side side)
        {
            if (side.ItemId == null) { return false; }
            Dictionary<string, object> properties;
            try
            {
                properties = Navisworks("get_item_properties", new Dictionary<string, object> { { "item_id", side.ItemId }, { "limit", 1000L } });
            }
            catch (ServerToolException ex)
            {
                _notes.Add("Source file of '" + side.ItemName + "' could not be read: " + ex.Message);
                return false;
            }
            int before = side.Sources.Count;
            foreach (Dictionary<string, object> category in Dicts(properties, "categories"))
            {
                foreach (Dictionary<string, object> p in Dicts(category, "properties"))
                {
                    if (string.Equals(Str(p, "name"), "Source File", StringComparison.OrdinalIgnoreCase)) { AddSource(side, Str(p, "value")); }
                }
            }
            return side.Sources.Count > before;
        }

        // ------------------------------------------------------------------ helpers

        private static object Value(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        private static Dictionary<string, object> Dict(object v) { return v as Dictionary<string, object>; }

        private static IEnumerable<Dictionary<string, object>> Dicts(Dictionary<string, object> d, string key)
        {
            var list = Value(d, key) as List<object>;
            return list == null ? Enumerable.Empty<Dictionary<string, object>>() : list.OfType<Dictionary<string, object>>();
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            string s = Value(d, key) as string;
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        private static string Text(Dictionary<string, object> args, string key)
        {
            object v = Value(args, key);
            if (v == null) { return null; }
            var s = v as string;
            if (s == null) { throw new ServerToolException("'" + key + "' must be a string."); }
            return s.Trim().Length == 0 ? null : s.Trim();
        }

        private static long? Long(Dictionary<string, object> d, string key)
        {
            object v = Value(d, key);
            if (v is long) { return (long)v; }
            if (v is double) { return (long)(double)v; }
            return null;
        }

        private static void Copy(Dictionary<string, object> from, Dictionary<string, object> to, params string[] keys)
        {
            foreach (string key in keys)
            {
                object v;
                if (from.TryGetValue(key, out v)) { to[key] = v; }
            }
        }
    }
}
