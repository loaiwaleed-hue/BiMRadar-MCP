using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>One element a write would touch, with before and after values for the preview.</summary>
    public sealed class PlanItem
    {
        public string UniqueId;
        public long ElementId;
        public string Label;          // short, e.g. "Walls: Basic Wall"
        public object Before;
        public object After;
        public bool Unchanged;        // true when Before already equals After (skipped on apply)
        public string Error;          // non-null: this item blocks the whole plan
        public object State;          // tool-private data used by Apply (never serialized)

        public Dictionary<string, object> ToPreview()
        {
            var d = new Dictionary<string, object>();
            d["uniqueId"] = UniqueId;
            d["elementId"] = ElementId;
            if (Label != null) { d["label"] = Label; }
            d["before"] = Before;
            d["after"] = After;
            if (Unchanged) { d["unchanged"] = true; }
            if (Error != null) { d["error"] = Error; }
            return d;
        }
    }

    /// <summary>
    /// What a write tool is going to do. The SAME plan object is shown as the dry-run preview and then executed by
    /// Apply, so preview and apply cannot drift apart.
    /// </summary>
    public sealed class Plan
    {
        public readonly List<PlanItem> Items = new List<PlanItem>();
        public readonly List<string> Warnings = new List<string>();
        public object State;          // tool-private (never serialized)

        public int ChangeCount
        {
            get { int n = 0; foreach (PlanItem i in Items) { if (!i.Unchanged && i.Error == null) { n++; } } return n; }
        }

        public int ErrorCount
        {
            get { int n = 0; foreach (PlanItem i in Items) { if (i.Error != null) { n++; } } return n; }
        }

        public Dictionary<string, object> ToPreview()
        {
            var items = new List<object>();
            foreach (PlanItem i in Items) { items.Add(i.ToPreview()); }
            var d = new Dictionary<string, object>();
            d["count"] = Items.Count;
            d["willChange"] = ChangeCount;
            d["errors"] = ErrorCount;
            d["items"] = items;
            if (Warnings.Count > 0) { d["warnings"] = new List<object>(Warnings.ToArray()); }
            return d;
        }
    }

    /// <summary>An element reference as the AI gave it. IDs only: names are never accepted.</summary>
    public struct IdRef
    {
        public string UniqueId;   // set when it was a UniqueId string
        public long ElementId;    // set when it was an integer id
        public bool IsUnique { get { return UniqueId != null; } }

        public override string ToString() { return IsUnique ? UniqueId : ElementId.ToString(); }

        // 8-4-4-4-12 hex, then -8 hex (Revit's UniqueId = episode GUID + element id)
        private static readonly Regex UniqueIdPattern = new Regex(
            "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}(-[0-9a-fA-F]{8})?$", RegexOptions.CultureInvariant);

        public static IdRef Parse(object value)
        {
            if (value is long)
            {
                if ((long)value <= 0) { throw new RpcException(ErrorCodes.InvalidParams, "An element ID must be a positive integer, got " + value + "."); }
                return new IdRef { ElementId = (long)value };
            }
            string s = value as string;
            if (s != null)
            {
                s = s.Trim();
                if (UniqueIdPattern.IsMatch(s)) { return new IdRef { UniqueId = s }; }
                long n;
                if (long.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0)
                {
                    return new IdRef { ElementId = n };
                }
            }
            throw new RpcException(ErrorCodes.InvalidParams,
                "Elements are referenced by ID only: an integer ElementId or a UniqueId string. Names are not accepted (got '"
                + (value == null ? "null" : value.ToString()) + "'). Use a read tool to get the IDs.");
        }

        /// <summary>Parses the "elements" array: 1..max ids, no duplicates.</summary>
        public static List<IdRef> ParseList(object value, int max)
        {
            var list = value as List<object>;
            if (list == null || list.Count == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'elements' must be a non-empty array of element IDs (ElementId integers or UniqueId strings).");
            }
            if (list.Count > max)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "Too many elements (" + list.Count + "). At most " + max + " per call; split the work into several calls.");
            }
            var result = new List<IdRef>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in list)
            {
                IdRef r = IdRef.Parse(o);
                if (seen.Add((r.IsUnique ? "u:" : "e:") + r)) { result.Add(r); }
            }
            return result;
        }
    }
}
