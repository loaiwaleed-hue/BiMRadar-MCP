using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;

namespace BIMRadar.Mcp.Navisworks.Clash
{
    /// <summary>
    /// The only code that touches the Clash API (assumptions: docs/verification/N1c.md). Edits go through
    /// DocumentClashTests and items are looked up again after every edit. Main thread only.
    /// </summary>
    internal sealed class NavisClashStore : IClashTestStore<ModelItem>, IClashSides<ModelItem>, IClashTestStates, IClashTestRemover, IClashSelect
    {
        private const string TestPrefix = "test:";
        private const string ResultPrefix = "result:";

        private readonly Document _doc;

        internal NavisClashStore(Document doc) { _doc = doc; }

        private DocumentClashTests Data { get { return _doc.GetClash().TestsData; } }

        public string Units
        {
            get { object units = _doc.Units; return units.ToString(); }
        }

        public IList<ClashTestEntry> Tests()
        {
            var list = new List<ClashTestEntry>();
            int index = 0;
            foreach (object o in (IEnumerable)Data.Tests)
            {
                int i = index++;
                var test = o as ClashTest;
                if (test == null) { continue; }
                object status = test.Status;
                list.Add(new ClashTestEntry
                {
                    Id = Id(test, TestPrefix + i.ToString(CultureInfo.InvariantCulture)),
                    Name = test.DisplayName,
                    Status = status.ToString(),
                    LastRun = Optional(() => ReadLastRun(test))
                });
            }
            return list;
        }

        public IEnumerable<ClashResultEntry> Results(ClashTestEntry test)
        {
            int testIndex;
            ClashTest found = FindTest(test.Id, out testIndex);
            return Walk(found, ResultPrefix + testIndex.ToString(CultureInfo.InvariantCulture), new[] { testIndex }, null, null);
        }

        private static IEnumerable<ClashResultEntry> Walk(GroupItem parent, string position, int[] path, string groupId, string groupName)
        {
            int index = 0;
            foreach (object o in (IEnumerable)parent.Children)
            {
                var where = new int[path.Length + 1];
                path.CopyTo(where, 0);
                where[path.Length] = index;
                string here = position + "/" + (index++).ToString(CultureInfo.InvariantCulture);
                var group = o as ClashResultGroup;
                if (group != null)
                {
                    foreach (ClashResultEntry e in Walk(group, here, where, Id(group, here), group.DisplayName)) { yield return e; }
                    continue;
                }
                var result = o as ClashResult;
                if (result == null) { continue; }
                object status = result.Status;
                yield return new ClashResultEntry
                {
                    Id = Id(result, here),
                    Name = result.DisplayName,
                    Status = status.ToString(),
                    GroupId = groupId,
                    GroupName = groupName,
                    Created = CreatedOf(result),
                    Handle = new Position { Result = result, Path = where, Fallback = here }
                };
            }
        }

        /// <summary>For the report's weeks. A date that cannot be read must not stop the list.</summary>
        private static DateTime? CreatedOf(ClashResult result)
        {
            try { return Optional(() => ReadCreated(result)); }
            catch (Exception ex)
            {
                LogOnce("Result.CreatedTime", "Clash date not available: " + ex.Message);
                return null;
            }
        }

        public ClashDetails<ModelItem> Details(ClashResultEntry entry)
        {
            var r = Read(entry);
            Point3D center = r.Center;
            return new ClashDetails<ModelItem>
            {
                Distance = r.Distance,
                Center = center == null ? null : new[] { center.X, center.Y, center.Z },
                Item1 = r.Item1,
                Item2 = r.Item2,
                AssignedTo = Optional(() => ReadAssignedTo(r)),
                ApprovedBy = Optional(() => ReadApprovedBy(r)),
                Created = Optional(() => ReadCreated(r))
            };
        }

        public ClashDetails<ModelItem> Sides(ClashResultEntry entry)
        {
            var r = Read(entry);
            return new ClashDetails<ModelItem> { Distance = r.Distance, Item1 = r.Item1, Item2 = r.Item2 };
        }

        public IList<ClashComment> Comments(ClashResultEntry entry)
        {
            try { return ReadComments(Read(entry)); }
            catch (CommentsUnavailableException ex) { throw Unavailable(ex.Message); }
            catch (Exception ex) when (ex is MissingMemberException || ex is InvalidCastException || ex is TypeLoadException)
            {
                throw Unavailable(ex.Message);
            }
        }

        public string GridName(ClashResultEntry entry)
        {
            try { return NearestGrid(Read(entry)); }
            catch (MissingMemberException ex)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "Grouping by grid is not supported in this Navisworks version: " + ex.Message);
            }
        }

        public void RunTest(ClashTestEntry test)
        {
            int index;
            Data.TestsRunTest(FindTest(test.Id, out index));
        }

        public string SelectInHost(string testId, string clashId)
        {
            foreach (ClashTestEntry t in Tests())
            {
                if (!string.Equals(t.Id, testId, StringComparison.OrdinalIgnoreCase)) { continue; }
                foreach (ClashResultEntry r in Results(t))
                {
                    if (!string.Equals(r.Id, clashId, StringComparison.OrdinalIgnoreCase)) { continue; }
                    int index;
                    return ClashDetectiveLink.Select(FindTest(t.Id, out index), Read(r));
                }
            }
            return null;
        }

        public bool HostInFront() { return ClashDetectiveLink.InFront(); }

        public string SelectedInHost()
        {
            var item = ClashDetectiveLink.Selected() as SavedItem;
            return item == null ? null : Id(item, null);
        }

        public void SetStatus(ClashResultEntry entry, string status)
        {
            var value = (ClashResultStatus)Enum.Parse(typeof(ClashResultStatus), status);
            Data.TestsEditResultStatus(Fresh(entry), value);
        }

        public void Assign(ClashResultEntry entry, string assignedTo)
        {
            Data.TestsEditResultAssignedTo(Fresh(entry), assignedTo);
        }

        public void AddComment(ClashResultEntry entry, string body)
        {
            ClashResult r = Fresh(entry);
            var comments = new CommentCollection();
            if (r.Comments != null)
            {
                foreach (object c in (IEnumerable)r.Comments) { comments.Add((Comment)c); }
            }
            comments.Add(new Comment(body, (CommentStatus)Enum.Parse(typeof(CommentStatus), "New")));
            Data.TestsEditResultComments(r, comments);
        }

        public void MoveIntoGroup(ClashTestEntry test, string groupName, IList<ClashResultEntry> results)
        {
            int testIndex;
            ClashTest found = FindTest(test.Id, out testIndex);
            int groupIndex = IndexOfGroup(found, groupName);
            if (groupIndex < 0)
            {
                var group = new ClashResultGroup();
                group.DisplayName = groupName;
                Data.TestsAddCopy(found, group);
                found = FindTest(test.Id, out testIndex);
                groupIndex = IndexOfGroup(found, groupName);
                if (groupIndex < 0) { throw new InvalidOperationException("The new group '" + groupName + "' was not found."); }
            }

            // Where each result is now. Moving the highest index of a parent first keeps its other indexes valid.
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ClashResultEntry r in results) { wanted.Add(r.Id); }
            var moves = new List<KeyValuePair<string, int>>(); // parent group GUID (null = the test), child index
            var children = ChildList(found);
            for (int i = 0; i < children.Count; i++)
            {
                var group = children[i] as ClashResultGroup;
                if (group == null)
                {
                    var r = children[i] as ClashResult;
                    if (r != null && wanted.Contains(Guid(r))) { moves.Add(new KeyValuePair<string, int>(null, i)); }
                    continue;
                }
                if (i == groupIndex) { continue; }
                var inside = ChildList(group);
                for (int j = 0; j < inside.Count; j++)
                {
                    var r = inside[j] as ClashResult;
                    if (r != null && wanted.Contains(Guid(r))) { moves.Add(new KeyValuePair<string, int>(Guid(group), j)); }
                }
            }
            if (moves.Count != wanted.Count)
            {
                // Results without a GUID cannot be followed while items move.
                throw new InvalidOperationException("Only " + moves.Count + " of " + wanted.Count + " results could be located in '" + test.Name + "'.");
            }

            moves.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (KeyValuePair<string, int> move in moves)
            {
                found = FindTest(test.Id, out testIndex);
                GroupItem from = move.Key == null ? (GroupItem)found : GroupByGuid(found, move.Key);
                // By name: a group just added may have no GUID, and names are unique here because we reuse them.
                var to = (ClashResultGroup)ChildList(found)[IndexOfGroup(found, groupName)];
                Data.TestsMove(from, move.Value, to, ChildList(to).Count);
            }
        }

        // ------------------------------------------------------------------ creating and changing tests (docs/verification/N2.md)

        public ClashTestSettings Settings(ClashTestEntry test)
        {
            int index;
            ClashTest found = FindTest(test.Id, out index);
            return Optional(() => ReadSettings(found));
        }

        public IList<ClashTestState> States()
        {
            var paths = new Dictionary<Guid, string>();
            var sets = new NavisSetStore(_doc);
            foreach (SetNode node in SetPaths.Flatten(sets.Tree()))
            {
                if (node.Kind == SetKind.Folder) { continue; }
                Guid guid = sets.Item(node).Guid;
                if (guid != System.Guid.Empty) { paths[guid] = node.Path; }
            }
            var list = new List<ClashTestState>();
            var tests = Tests();
            int next = 0;
            foreach (object o in (IEnumerable)Data.Tests)
            {
                var test = o as ClashTest;
                if (test == null) { continue; }
                var state = new ClashTestState { Test = tests[next++], Settings = Optional(() => ReadSettings(test)) };
                state.SidesKnown = Links(test, "SelectionA", paths, state.A) && Links(test, "SelectionB", paths, state.B);
                list.Add(state);
            }
            return list;
        }

        /// <summary>
        /// The sets one side is linked to (docs/verification/M4.md). Read by name: none of it has run live, and
        /// anything unexpected must only mean "not known".
        /// </summary>
        private bool Links(ClashTest test, string side, Dictionary<Guid, string> paths, List<string> into)
        {
            object clash, selection, sources;
            string problem = null;
            try
            {
                if (LooseMember.TryRead(test, side, out clash, out problem) && LooseMember.TryRead(clash, "Selection", out selection, out problem)
                    && LooseMember.TryRead(selection, "SelectionSources", out sources, out problem))
                {
                    object owner = _doc.SelectionSets;
                    System.Reflection.MethodInfo resolve = null;
                    foreach (System.Reflection.MethodInfo m in owner.GetType().GetMethods())
                    {
                        System.Reflection.ParameterInfo[] p = m.GetParameters();
                        if (m.Name == "ResolveSelectionSource" && p.Length == 1) { resolve = m; break; }
                    }
                    if (resolve != null && sources is IEnumerable)
                    {
                        foreach (object source in (IEnumerable)sources)
                        {
                            var item = resolve.Invoke(owner, new[] { source }) as SavedItem;
                            string path;
                            if (item == null || !paths.TryGetValue(item.Guid, out path)) { problem = "a source of a side cannot be followed"; break; }
                            into.Add(path);
                        }
                        if (problem == null) { return true; }
                    }
                    else { problem = "ResolveSelectionSource is not there"; }
                }
            }
            catch (Exception ex) { problem = ex.GetType().Name + ": " + ex.Message; }
            LogOnce("links " + problem, "The sets of a clash test cannot be read: " + problem);
            return false;
        }

        public void SaveTest(ClashTestSpec<ModelItem> spec)
        {
            if (spec.ExistingId == null)
            {
                var created = new ClashTest();
                created.DisplayName = spec.Name;
                Fill(created, spec);
                Data.TestsAddCopy(created);
                return;
            }
            int index;
            ClashTest existing = FindTest(spec.ExistingId, out index);
            var copy = (ClashTest)existing.CreateCopy();
            if (spec.Name != null) { copy.DisplayName = spec.Name; }
            Fill(copy, spec);
            Data.TestsEditTestFromCopy(existing, copy);
        }

        /// <summary>
        /// By name: the exact signature and return type of TestsRemove are not verified (docs/verification/M5.md), and a
        /// compiled call with a wrong one would fail only when clicked.
        /// </summary>
        public void DeleteTest(string id)
        {
            int index;
            ClashTest test = FindTest(id, out index);
            object parent;
            string problem;
            if (LooseMember.TryRead(test, "Parent", out parent, out problem) && parent != null)
            {
                try
                {
                    LooseCall.Invoke(Data, "TestsRemove", parent, test);
                    return;
                }
                catch (MissingMethodException) { } // no such form: the one without the parent
            }
            LooseCall.Invoke(Data, "TestsRemove", test);
        }

        private void Fill(ClashTest test, ClashTestSpec<ModelItem> spec)
        {
            // Parsed by name so that no numeric enum value is compiled in from our stubs.
            if (spec.Type != null) { test.TestType = (ClashTestType)Enum.Parse(typeof(ClashTestType), spec.Type); }
            if (spec.Tolerance.HasValue) { test.Tolerance = spec.Tolerance.Value; }
            Fill(test.SelectionA, spec.A);
            Fill(test.SelectionB, spec.B);
        }

        private void Fill(ClashSelection side, SideSpec<ModelItem> spec)
        {
            if (spec.Set != null)
            {
                // A selection source keeps the test linked to the set, so a search set is re-evaluated on every run.
                var sources = new SelectionSourceCollection();
                sources.Add(_doc.SelectionSets.CreateSelectionSource(new NavisSetStore(_doc).Item(spec.Set)));
                side.Selection.CopyFrom(sources);
            }
            else if (spec.Items != null)
            {
                var items = new ModelItemCollection();
                foreach (ModelItem item in spec.Items) { items.Add(item); }
                side.Selection.CopyFrom(items);
            }
            if (spec.SelfIntersect.HasValue) { side.SelfIntersect = spec.SelfIntersect.Value; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ClashTestSettings ReadSettings(ClashTest t)
        {
            object type = t.TestType;
            return new ClashTestSettings { Type = type.ToString(), Tolerance = t.Tolerance };
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Where a result was found: test index, child index, and the index inside a group.</summary>
        private sealed class Position
        {
            internal ClashResult Result;
            internal int[] Path;
            /// <summary>The position id, used when the result has no GUID.</summary>
            internal string Fallback;
        }

        /// <summary>For reading while nothing has been edited since the result was listed.</summary>
        private static ClashResult Read(ClashResultEntry entry) { return ((Position)entry.Handle).Result; }

        /// <summary>
        /// For editing: an edit can leave earlier objects stale, so the result is fetched again from its position
        /// (status, assignment and comment edits do not move results) and checked against its id.
        /// </summary>
        private ClashResult Fresh(ClashResultEntry entry)
        {
            var position = (Position)entry.Handle;
            SavedItem item = Data.Tests[position.Path[0]];
            for (int i = 1; i < position.Path.Length; i++) { item = ((GroupItem)item).Children[position.Path[i]]; }
            var result = item as ClashResult;
            if (result == null || !string.Equals(Id(result, position.Fallback), entry.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The clash results changed while they were being edited ('" + entry.Name + "' moved).");
            }
            return result;
        }

        private ClashTest FindTest(string id, out int index)
        {
            index = 0;
            foreach (object o in (IEnumerable)Data.Tests)
            {
                var test = o as ClashTest;
                if (test != null && string.Equals(Id(test, TestPrefix + index.ToString(CultureInfo.InvariantCulture)), id, StringComparison.OrdinalIgnoreCase))
                {
                    return test;
                }
                index++;
            }
            throw new RpcException(ErrorCodes.ToolFailed, "The clash test '" + id + "' is no longer there.");
        }

        private static List<object> ChildList(GroupItem parent)
        {
            var list = new List<object>();
            foreach (object o in (IEnumerable)parent.Children) { list.Add(o); }
            return list;
        }

        private static int IndexOfGroup(ClashTest test, string name)
        {
            var children = ChildList(test);
            for (int i = 0; i < children.Count; i++)
            {
                var group = children[i] as ClashResultGroup;
                if (group != null && string.Equals(group.DisplayName, name, StringComparison.OrdinalIgnoreCase)) { return i; }
            }
            return -1;
        }

        private static ClashResultGroup GroupByGuid(ClashTest test, string guid)
        {
            foreach (object o in (IEnumerable)test.Children)
            {
                var group = o as ClashResultGroup;
                if (group != null && Guid(group) == guid) { return group; }
            }
            throw new InvalidOperationException("A clash group disappeared while results were being moved.");
        }

        private static string Guid(SavedItem item) { return item.Guid.ToString("D"); }

        private static string Id(SavedItem item, string fallback)
        {
            Guid g = item.Guid;
            return g == System.Guid.Empty ? fallback : g.ToString("D");
        }

        private static CommentsUnavailableException Unavailable(string problem)
        {
            LogOnce("comments", "Clash comments cannot be read: " + problem);
            return new CommentsUnavailableException("Comments could not be read in this Navisworks version: " + problem);
        }

        private static readonly OnceOnly Reported = new OnceOnly();

        /// <summary>One log line per problem, however many clash results hit it.</summary>
        private static void LogOnce(string key, string message)
        {
            if (Reported.First(key)) { Logger.Error("nw", message); }
        }

        /// <summary>A member that may not exist in this Navisworks version must not take the whole tool down.</summary>
        private static TValue Optional<TValue>(Func<TValue> read)
        {
            try { return read(); }
            catch (MissingMemberException ex)
            {
                LogOnce(ex.Message, "Clash member not available: " + ex.Message);
                return default(TValue);
            }
        }

        // Each in its own method, not inlined, so that a missing member fails inside Optional's try.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static DateTime? ReadLastRun(ClashTest t) { return t.LastRun; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadAssignedTo(ClashResult r) { return r.AssignedTo; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadApprovedBy(ClashResult r) { return r.ApprovedBy; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static DateTime? ReadCreated(ClashResult r) { return r.CreatedTime; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IList<ClashComment> ReadComments(ClashResult r)
        {
            var list = new List<ClashComment>();
            if (r.Comments == null) { return list; }
            foreach (object o in (IEnumerable)r.Comments)
            {
                // By name: the installed property types are not certain (CreationDate is not DateTime? in 2024).
                object body, author, created;
                string problem;
                if (!LooseMember.TryRead(o, "Body", out body, out problem)) { throw new CommentsUnavailableException(problem); }
                if (!LooseMember.TryRead(o, "Author", out author, out problem)) { LogOnce("Comment.Author", "Clash comment author not available: " + problem); }
                if (!LooseMember.TryRead(o, "CreationDate", out created, out problem)) { LogOnce("Comment.CreationDate", "Clash comment date not available: " + problem); }
                list.Add(new ClashComment { Author = author as string, Body = body as string, Created = LooseMember.AsDate(created) });
            }
            return list;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private string NearestGrid(ClashResult r)
        {
            var system = _doc.Grids.ActiveSystem;
            if (system == null) { return null; }
            GridIntersection hit = system.ClosestIntersection(r.Center);
            if (hit == null) { return null; }
            return hit.Level == null ? hit.DisplayName : hit.DisplayName + " (" + hit.Level.DisplayName + ")";
        }
    }
}
