using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Read
{
    /// <summary>What the user has selected in Revit right now.</summary>
    internal sealed class GetSelection : ReadTool
    {
        public override string Name { get { return "get_selection"; } }

        public override string Description
        {
            get
            {
                return "Returns the elements currently selected in Revit's active view: id, uniqueId and a label (Category: name) for each. "
                     + "Paged like the list tools (total, truncated, nextOffset). Read-only.";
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
            var ids = new List<ElementId>(app.ActiveUIDocument.Selection.GetElementIds());
            ids.Sort((a, b) => Ids.Of(a).CompareTo(Ids.Of(b)));
            PageWindow page = PageWindow.Create(args, ids.Count, 200, 2000);
            var items = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                Element e = doc.GetElement(ids[i]);
                var d = new Dictionary<string, object> { { "id", Ids.Of(ids[i]) } };
                if (e != null) { d["uniqueId"] = e.UniqueId; d["label"] = ElementResolver.LabelOf(e); }
                items.Add(d);
            }
            var result = new Dictionary<string, object>();
            page.AddTo(result);
            result["selection"] = items;
            return result;
        }
    }

    /// <summary>The warnings Revit lists in Review Warnings, grouped by text.</summary>
    internal sealed class GetModelWarnings : ReadTool
    {
        internal const int DefaultGroups = 50;
        internal const int MaxGroups = 500;
        internal const int DefaultIdsPerGroup = 20;
        internal const int MaxIdsPerGroup = 200;

        public override string Name { get { return "get_model_warnings"; } }

        public override string Description
        {
            get
            {
                return "Returns the model warnings of the active document (the Review Warnings list), grouped by description text with a count and the element ids involved, most frequent first. "
                     + "limit (default " + DefaultGroups + ", max " + MaxGroups + ") is the number of groups per page, offset pages through them; "
                     + "element_ids_per_group (default " + DefaultIdsPerGroup + ", max " + MaxIdsPerGroup + ") bounds the ids listed per group (idsTruncated says if more exist). Read-only.";
            }
        }

        protected override Dictionary<string, object> Properties(out List<object> required)
        {
            required = null;
            var props = new Dictionary<string, object>
            {
                { "element_ids_per_group", Schema.Int("Element ids to list per group.", 0, MaxIdsPerGroup, DefaultIdsPerGroup) }
            };
            Schema.AddPaging(props, DefaultGroups, MaxGroups);
            return props;
        }

        private sealed class WarningGroup
        {
            internal string Text;
            internal string Severity;
            internal int Count;
            internal readonly List<long> ElementIds = new List<long>();
            internal readonly HashSet<long> Seen = new HashSet<long>();
        }

        protected override object Execute(UIApplication app, Document doc, Dictionary<string, object> args)
        {
            int perGroup = Arg.WholeNumber(args, "element_ids_per_group", DefaultIdsPerGroup, 0, MaxIdsPerGroup);
            PageWindow.Create(args, 0, DefaultGroups, MaxGroups);

            IList<FailureMessage> warnings = doc.GetWarnings();
            var groups = new Dictionary<string, WarningGroup>(StringComparer.Ordinal);
            foreach (FailureMessage w in warnings)
            {
                string text = w.GetDescriptionText() ?? "";
                string key = w.GetSeverity() + "|" + text;
                WarningGroup g;
                if (!groups.TryGetValue(key, out g))
                {
                    g = new WarningGroup { Text = text, Severity = w.GetSeverity().ToString() };
                    groups[key] = g;
                }
                g.Count++;
                foreach (ElementId id in w.GetFailingElements())
                {
                    long v = Ids.Of(id);
                    if (g.ElementIds.Count <= MaxIdsPerGroup && g.Seen.Add(v)) { g.ElementIds.Add(v); }
                }
            }

            List<WarningGroup> ordered = groups.Values.OrderByDescending(g => g.Count).ThenBy(g => g.Text, StringComparer.Ordinal).ToList();
            PageWindow page = PageWindow.Create(args, ordered.Count, DefaultGroups, MaxGroups);
            var items = new List<object>();
            for (int i = page.Offset; i < page.Offset + page.Returned; i++)
            {
                WarningGroup g = ordered[i];
                var ids = new List<object>();
                for (int k = 0; k < g.ElementIds.Count && k < perGroup; k++) { ids.Add(g.ElementIds[k]); }
                items.Add(new Dictionary<string, object>
                {
                    { "description", TextLimit.Cap(g.Text, 400) },
                    { "severity", g.Severity },
                    { "count", g.Count },
                    { "elementIds", ids },
                    { "idsTruncated", g.ElementIds.Count > perGroup }
                });
            }

            var result = new Dictionary<string, object>();
            result["warningCount"] = warnings.Count;
            result["groupCount"] = ordered.Count;
            page.AddTo(result);
            result["groups"] = items;
            return result;
        }
    }
}
