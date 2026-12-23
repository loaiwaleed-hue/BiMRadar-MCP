using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Server
{
    /// <summary>The Revit half: which session holds which document, finding the elements, and the actions.</summary>
    internal sealed partial class ClashToRevit
    {
        private const string NotFoundMarker = "was not found in the active document";

        /// <summary>One running Revit session and its active document.</summary>
        private sealed class RevitDoc
        {
            internal SessionInfo Info;
            internal HostClient Client;
            internal bool Attached;
            internal bool Owned;        // a temporary connection that this call closes again
            internal string Title;
            internal string Path;
            internal string Error;
            internal List<string> Links;

            internal void Close() { if (Owned && Client != null) { Client.Close(); } }

            internal Dictionary<string, object> Call(string tool, Dictionary<string, object> args)
            {
                Client.EnsureConnected();
                if (!Client.HasTool(tool))
                {
                    throw new ServerToolException("Revit session pid " + Info.Pid + " has no tool '" + tool + "'; update BIMRadar MCP there.");
                }
                return Dict(Client.Call(tool, args)) ?? new Dictionary<string, object>();
            }
        }

        /// <summary>
        /// Every running Revit session, the attached one first. Other sessions are reached over temporary connections,
        /// so the user's attachment does not change.
        /// </summary>
        private void OpenSessions(List<RevitDoc> docs)
        {
            int? attached = _revit.Attached != null ? _revit.Attached.Pid : (int?)null;
            foreach (SessionInfo s in SessionSelector.Of(_revit.LiveSessions(), _revit.App)
                .OrderBy(x => x.Pid == attached ? 0 : 1).ThenBy(x => x.Pid))
            {
                var doc = new RevitDoc { Info = s, Attached = s.Pid == attached, Title = s.ActiveDocTitle };
                docs.Add(doc);
                try
                {
                    if (doc.Attached) { doc.Client = _revit; }
                    else
                    {
                        doc.Client = _revit.Sibling();
                        doc.Owned = true;
                        doc.Client.Attach(s.Pid);
                    }
                    // Ask the session itself: the title in its session file can be out of date.
                    Dictionary<string, object> info = doc.Call("get_project_info", new Dictionary<string, object>());
                    doc.Title = Str(info, "title") ?? doc.Title;
                    doc.Path = Str(info, "path");
                }
                catch (ServerToolException ex)
                {
                    doc.Error = ex.Message;
                }
            }
        }

        private int Rank(Side side, RevitDoc doc, Request request)
        {
            int best = DocumentNames.NoMatch;
            foreach (string source in side.Sources)
            {
                string mapped;
                if (request.DocumentMap != null && request.DocumentMap.TryGetValue(DocumentNames.Stem(source), out mapped))
                {
                    if (string.Equals(DocumentNames.Stem(mapped), DocumentNames.Stem(doc.Title), StringComparison.OrdinalIgnoreCase))
                    {
                        return DocumentNames.SamePath;
                    }
                    continue; // the user said which document this source is
                }
                int rank = DocumentNames.Match(source, doc.Title, doc.Path, _userName);
                if (rank != DocumentNames.NoMatch && (best == DocumentNames.NoMatch || rank < best)) { best = rank; }
            }
            return best;
        }

        private List<RevitDoc> Matching(Side side, List<RevitDoc> docs, Request request)
        {
            // OrderBy is stable, so among equal matches the attached session stays first.
            return docs.Select(d => new KeyValuePair<RevitDoc, int>(d, Rank(side, d, request)))
                .Where(x => x.Value != DocumentNames.NoMatch).OrderBy(x => x.Value).Select(x => x.Key).ToList();
        }

        private void Resolve(Side side, List<RevitDoc> docs, Request request, Dictionary<string, Side> cache)
        {
            if (side.UniqueId == null && !side.ElementId.HasValue)
            {
                Set(side, NotFound, "The Navisworks item carries no Revit Element ID or UniqueId (not from Revit, or exported without element ids).");
                return;
            }

            List<RevitDoc> matched = Matching(side, docs, request);
            if (matched.Count == 0 && docs.Count > 0 && AddItemSource(side)) { matched = Matching(side, docs, request); }

            // The same element often clashes many times; look it up once.
            string key = side.UniqueId + "|" + side.ElementId + "|" + string.Join("|", side.Sources);
            Side seen;
            if (cache.TryGetValue(key, out seen))
            {
                side.Status = seen.Status;
                side.Reason = seen.Reason;
                side.Doc = seen.Doc;
                side.Element = seen.Element;
                side.MatchedBy = seen.MatchedBy;
                side.DocumentMatched = seen.DocumentMatched;
                return;
            }
            cache[key] = side;

            // 1. UniqueId: in the documents whose name fits; when none does, in every open one.
            string problem = null;
            if (side.UniqueId != null)
            {
                foreach (RevitDoc doc in matched)
                {
                    if (TryFind(side, doc, side.UniqueId, "uniqueId", ref problem)) { side.DocumentMatched = true; return; }
                }
                if (matched.Count == 0)
                {
                    var holders = new List<KeyValuePair<RevitDoc, Dictionary<string, object>>>();
                    foreach (RevitDoc doc in docs)
                    {
                        string ignored = null;
                        Dictionary<string, object> element = Get(doc, side.UniqueId, ref ignored);
                        if (element != null) { holders.Add(new KeyValuePair<RevitDoc, Dictionary<string, object>>(doc, element)); }
                    }
                    if (holders.Count == 1)
                    {
                        Accept(side, holders[0].Key, holders[0].Value, "uniqueId");
                        side.Reason = "Found by UniqueId in a document whose name does not match the source file; check that it is the right model "
                            + "(copies of a file and of a template share UniqueIds).";
                        return;
                    }
                    if (holders.Count > 1)
                    {
                        Set(side, DocumentNotOpen, "No open document matches the source file, and several open documents ("
                            + string.Join(", ", holders.Select(x => "'" + x.Key.Title + "'")) + ") have this UniqueId. Use document_map to name the right one.");
                        return;
                    }
                }
            }

            // 2. Element ID: only meaningful in the document the item came from.
            if (side.ElementId.HasValue)
            {
                foreach (RevitDoc doc in matched)
                {
                    if (TryFind(side, doc, side.ElementId.Value, "elementId", ref problem))
                    {
                        side.DocumentMatched = true;
                        if (side.UniqueId != null) { side.Reason = "The UniqueId was not found; matched by Element ID."; }
                        return;
                    }
                }
            }

            if (matched.Count > 0)
            {
                if (problem != null) { side.Doc = matched[0]; Set(side, Failed, problem); return; }
                side.Doc = matched[0];
                string links = string.Join(", ", Links(matched[0]));
                Set(side, NotFound, "The document is open but has no element with this id (deleted or changed since the export)."
                    + (links.Length > 0 ? " If it belongs to a linked model exported inside this file, open that model: " + links + "." : ""));
                return;
            }

            // 3. Nothing matched: is the source a link of an open document?
            foreach (RevitDoc host in docs.Where(d => d.Error == null))
            {
                string link = Links(host).FirstOrDefault(l => side.Sources.Any(s => DocumentNames.Match(s, l, null, _userName) != DocumentNames.NoMatch));
                if (link == null) { continue; }
                side.Doc = host;
                Set(side, LinkedNotOpen, "The source file is linked into '" + host.Title + "' as '" + link
                    + "' but is not the active document of any running Revit session. Open the linked model itself and try again.");
                return;
            }

            if (side.Sources.Count == 0)
            {
                Set(side, NotFound, "The item's source file is unknown and its ids were not found in any open document.");
                return;
            }
            string similar = string.Join(", ", docs.Where(d => side.Sources.Any(s => DocumentNames.LooksSimilar(s, d.Title))).Select(d => "'" + d.Title + "'"));
            string unreachable = string.Join(" ", docs.Where(d => d.Error != null).Select(d => "Session pid " + d.Info.Pid + " could not be asked: " + d.Error));
            Set(side, DocumentNotOpen, "'" + DocumentNames.FileName(side.Sources[0]) + "' is not the active document of any running Revit session with BIMRadar MCP."
                + (similar.Length > 0 ? " Similar names are open (" + similar + "); if one is this model, pass document_map." : "")
                + (unreachable.Length > 0 ? " " + unreachable : ""));
        }

        private static void Set(Side side, string status, string reason)
        {
            side.Status = status;
            side.Reason = reason;
        }

        private static void Accept(Side side, RevitDoc doc, Dictionary<string, object> element, string matchedBy)
        {
            side.Status = Found;
            side.Doc = doc;
            side.Element = element;
            side.MatchedBy = matchedBy;
        }

        private static bool TryFind(Side side, RevitDoc doc, object id, string matchedBy, ref string problem)
        {
            Dictionary<string, object> element = Get(doc, id, ref problem);
            if (element == null) { return false; }
            Accept(side, doc, element, matchedBy);
            return true;
        }

        /// <summary>get_element, or null when the document does not have it (or could not be asked: see problem).</summary>
        private static Dictionary<string, object> Get(RevitDoc doc, object id, ref string problem)
        {
            if (doc.Error != null) { problem = doc.Error; return null; }
            try
            {
                Dictionary<string, object> element = doc.Call("get_element", new Dictionary<string, object> { { "element", id } });
                // A type under an instance's id means this is not the document the item came from.
                return Value(element, "isType") is bool && (bool)Value(element, "isType") ? null : element;
            }
            catch (ServerToolException ex)
            {
                if (ex.Message.IndexOf(NotFoundMarker, StringComparison.Ordinal) >= 0) { return null; }
                doc.Error = ex.Message; // busy or gone: do not keep asking
                problem = ex.Message;
                return null;
            }
        }

        /// <summary>File names of the Revit links placed in a session's active document.</summary>
        private List<string> Links(RevitDoc doc)
        {
            if (doc.Links != null) { return doc.Links; }
            doc.Links = new List<string>();
            if (doc.Error != null) { return doc.Links; }
            try
            {
                Dictionary<string, object> found = doc.Call("query_elements",
                    new Dictionary<string, object> { { "category", "OST_RvtLinks" }, { "limit", 500L } });
                foreach (Dictionary<string, object> e in Dicts(found, "elements"))
                {
                    string name = DocumentNames.LinkFileName(Str(e, "label"));
                    if (name != null && !doc.Links.Contains(name)) { doc.Links.Add(name); }
                }
            }
            catch (ServerToolException ex)
            {
                _notes.Add("Links of '" + doc.Title + "' could not be listed: " + ex.Message);
            }
            return doc.Links;
        }

        private static Dictionary<string, object> Describe(Side side)
        {
            var d = new Dictionary<string, object>();
            d["status"] = side.Status;
            d["navisworksItem"] = side.ItemName;
            d["sourceFile"] = side.Sources.Count > 0 ? DocumentNames.FileName(side.Sources[0]) : null;
            if (side.ElementId.HasValue) { d["elementId"] = side.ElementId.Value; }
            if (side.UniqueId != null) { d["uniqueId"] = side.UniqueId; }
            if (side.Doc != null)
            {
                d["revitDocument"] = side.Doc.Title;
                d["revitPid"] = side.Doc.Info.Pid;
            }
            if (side.Status == Found)
            {
                d["elementId"] = Value(side.Element, "id");
                d["uniqueId"] = Value(side.Element, "uniqueId");
                d["category"] = Value(side.Element, "category");
                d["label"] = Value(side.Element, "category") + ": " + Value(side.Element, "name");
                d["matchedBy"] = side.MatchedBy;
                d["documentMatched"] = side.DocumentMatched;
            }
            if (side.Reason != null) { d["reason"] = side.Reason; }
            return d;
        }

        // ------------------------------------------------------------------ actions

        private List<object> Act(Request request, List<Dictionary<string, object>> clashes, List<Side> sides, out bool failed)
        {
            failed = false;
            var actions = new List<object>();
            if (request.Action == "find") { return actions; }

            // Selecting changes nothing in the model and select_elements has no preview, so only an explicit dry_run holds it back.
            bool dryRun = request.DryRun ?? request.Action != "select";
            var byDocument = sides.Where(s => s.Status == Found).GroupBy(s => s.Doc).ToList();
            if (byDocument.Count == 0)
            {
                _notes.Add("No element was found, so there is nothing to " + request.Action + ".");
                return actions;
            }
            if (request.ViewId != null && byDocument.Count > 1)
            {
                throw new ServerToolException("'view_id' belongs to one document, but the elements are in " + byDocument.Count + ". Omit it to use each active view.");
            }
            if (sides.Any(s => s.Status != Found)) { _notes.Add("Only the elements with status found are included."); }
            if (byDocument.Count > 1) { _notes.Add("The elements are in " + byDocument.Count + " documents: each gets its own call and its own undo step."); }

            foreach (var group in byDocument)
            {
                RevitDoc doc = group.Key;
                var entry = new Dictionary<string, object> { { "revitPid", doc.Info.Pid }, { "revitDocument", doc.Title } };
                actions.Add(entry);
                try
                {
                    // UniqueIds, so that a document switched in between cannot make the action hit other elements.
                    List<object> all = group.Select(s => Value(s.Element, "uniqueId")).Distinct().ToList();
                    switch (request.Action)
                    {
                        case "select": Select(doc, all, dryRun, entry); break;
                        case "show_3d": Show3d(request, doc, all, clashes, group.ToList(), dryRun, entry); break;
                        default: Color(request, doc, group.ToList(), dryRun, entry); break;
                    }
                }
                catch (ServerToolException ex)
                {
                    entry["error"] = ex.Message;
                    failed = true;
                }
            }
            return actions;
        }

        private static void Select(RevitDoc doc, List<object> ids, bool dryRun, Dictionary<string, object> entry)
        {
            entry["tool"] = "select_elements";
            entry["dryRun"] = dryRun;
            entry["elements"] = ids;
            if (!dryRun) { entry["result"] = doc.Call("select_elements", new Dictionary<string, object> { { "elements", ids }, { "mode", "replace" } }); }
        }

        private void Show3d(Request request, RevitDoc doc, List<object> ids, List<Dictionary<string, object>> clashes,
            List<Side> sides, bool dryRun, Dictionary<string, object> entry)
        {
            entry["tool"] = "create_3d_view";
            var names = sides.Select(s => s.Clash).Distinct().ToList();
            string baseName = request.ViewName ?? DocumentNames.ViewName(names);
            var args = new Dictionary<string, object> { { "section_box_elements", ids }, { "name", baseName }, { "dry_run", true } };
            Dictionary<string, object> preview = doc.Call("create_3d_view", args);
            // A second look at the same clashes must not fail on the default name.
            for (int n = 2; request.ViewName == null && n <= 9 && NameTaken(preview); n++)
            {
                args["name"] = baseName + " (" + n + ")";
                preview = doc.Call("create_3d_view", args);
            }
            entry["dryRun"] = dryRun;
            entry["viewName"] = args["name"];
            if (dryRun) { entry["result"] = preview; return; }
            args["dry_run"] = false;
            entry["result"] = doc.Call("create_3d_view", args);
            _notes.Add("The new 3D view is not opened automatically; open '" + args["name"] + "' in Revit.");
        }

        private static bool NameTaken(Dictionary<string, object> preview)
        {
            return Dicts(preview, "items").Any(i => (Str(i, "error") ?? "").IndexOf("already exists", StringComparison.Ordinal) >= 0);
        }

        /// <summary>Red for item 1, green for item 2 (as in Navisworks), in one batch so that it is one undo step.</summary>
        private void Color(Request request, RevitDoc doc, List<Side> sides, bool dryRun, Dictionary<string, object> entry)
        {
            List<object> red = sides.Where(s => s.Index == 0).Select(s => Value(s.Element, "uniqueId")).Distinct().ToList();
            List<object> green = sides.Where(s => s.Index == 1).Select(s => Value(s.Element, "uniqueId")).Distinct().ToList();
            int both = green.RemoveAll(red.Contains);
            if (both > 0) { _notes.Add(both + " element(s) are item 1 in one clash and item 2 in another (or both); they are coloured red."); }

            var calls = new List<object>();
            foreach (var set in new[] { new KeyValuePair<string, List<object>>(Item1Color, red), new KeyValuePair<string, List<object>>(Item2Color, green) })
            {
                if (set.Value.Count == 0) { continue; }
                var a = new Dictionary<string, object> { { "elements", set.Value }, { "color", set.Key } };
                if (request.ViewId != null) { a["view_id"] = request.ViewId; }
                calls.Add(new Dictionary<string, object> { { "tool", "override_color" }, { "arguments", a } });
            }
            entry["tool"] = "batch";
            entry["dryRun"] = dryRun;
            entry["colors"] = new Dictionary<string, object> { { "item1", Item1Color }, { "item2", Item2Color } };
            entry["result"] = doc.Call("batch", new Dictionary<string, object> { { "calls", calls }, { "dry_run", dryRun } });
        }
    }
}
