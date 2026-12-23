using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One property of one item, already turned into a display string.</summary>
    public sealed class PropertyRow
    {
        public string Category { get; private set; }
        public string Name { get; private set; }
        public string Value { get; private set; }
        /// <summary>True when the stored value is a number (equals then compares numerically).</summary>
        public bool Numeric { get; private set; }

        public PropertyRow(string category, string name, string value, bool numeric = false)
        {
            Category = category ?? "";
            Name = name ?? "";
            Value = value ?? "";
            Numeric = numeric;
        }
    }

    /// <summary>The Revit identity of an item, when the file it came from carried it.</summary>
    public sealed class RevitIdentity
    {
        public long? ElementId;
        public string ElementIdSource;
        public string UniqueId;
        public string UniqueIdSource;
    }

    /// <summary>
    /// Finds the Revit ids among an item's properties. Category and property names are compared ignoring case and
    /// surrounding spaces; the first rule that yields a well-formed value wins.
    /// ElementId (a positive whole number): "Element ID"/"Value", "Element ID"/"Id", "Element"/"Id", "Revit"/"Id".
    /// UniqueId (GUID-8hex): property "UniqueId" in "Element Properties" (seen on a real NWC), then "Element", "Revit",
    /// "Element ID". Only these: a "UniqueId" in another category (e.g. "WallType") belongs to the element's TYPE.
    /// </summary>
    public static class RevitIds
    {
        private static readonly string[][] ElementIdRules =
        {
            new[] { "Element ID", "Value" }, new[] { "Element ID", "Id" }, new[] { "Element", "Id" }, new[] { "Revit", "Id" }
        };

        private static readonly string[][] UniqueIdRules =
        {
            new[] { "Element Properties", "UniqueId" }, new[] { "Element", "UniqueId" }, new[] { "Revit", "UniqueId" }, new[] { "Element ID", "UniqueId" }
        };

        private static readonly Regex UniqueIdShape =
            new Regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}-[0-9a-fA-F]{8}$");

        /// <summary>Fills whatever is still missing in <paramref name="into"/> from these properties.</summary>
        public static void Find(IList<PropertyRow> rows, RevitIdentity into)
        {
            foreach (string[] rule in ElementIdRules)
            {
                if (into.ElementId.HasValue) { break; }
                foreach (PropertyRow row in rows)
                {
                    long id;
                    if (Matches(row, rule) && long.TryParse(row.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0)
                    {
                        into.ElementId = id;
                        into.ElementIdSource = row.Category + "/" + row.Name;
                        break;
                    }
                }
            }
            foreach (string[] rule in UniqueIdRules)
            {
                if (into.UniqueId != null) { break; }
                foreach (PropertyRow row in rows)
                {
                    if (Matches(row, rule) && UniqueIdShape.IsMatch(row.Value.Trim()))
                    {
                        into.UniqueId = row.Value.Trim();
                        into.UniqueIdSource = row.Category + "/" + row.Name;
                        break;
                    }
                }
            }
        }

        private static bool Matches(PropertyRow row, string[] rule)
        {
            return string.Equals(row.Category.Trim(), rule[0], StringComparison.OrdinalIgnoreCase)
                && string.Equals(row.Name.Trim(), rule[1], StringComparison.OrdinalIgnoreCase);
        }
    }

    public enum SearchOp { EqualTo, Contains, Exists }

    /// <summary>
    /// The condition of search_items. Category and property are display names and must match exactly (as the
    /// Properties window shows them); values are compared as display strings, ignoring case.
    /// </summary>
    public sealed class PropertyCondition
    {
        public string Category { get; private set; }
        public string Property { get; private set; }
        public SearchOp Op { get; private set; }
        public string Value { get; private set; }

        public PropertyCondition(string category, string property, SearchOp op, string value)
        {
            Category = category;
            Property = property;
            Op = op;
            Value = value;
        }

        public static SearchOp ParseOp(string op)
        {
            switch ((op ?? "").Trim().ToLowerInvariant())
            {
                case "equals": return SearchOp.EqualTo;
                case "contains": return SearchOp.Contains;
                case "exists": return SearchOp.Exists;
            }
            throw new RpcException(ErrorCodes.InvalidParams, "Unknown op '" + op + "'. Use one of: equals, contains, exists.");
        }

        public bool Matches(IList<PropertyRow> rows)
        {
            foreach (PropertyRow row in rows)
            {
                if (row.Category != Category || row.Name != Property) { continue; }
                if (Op == SearchOp.Exists) { return true; }
                if (Op == SearchOp.Contains)
                {
                    if (row.Value.IndexOf(Value, StringComparison.OrdinalIgnoreCase) >= 0) { return true; }
                    continue;
                }
                if (string.Equals(row.Value, Value, StringComparison.OrdinalIgnoreCase)) { return true; }
                double a, b;
                if (row.Numeric
                    && double.TryParse(row.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out a)
                    && double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out b)
                    && Math.Abs(a - b) <= 1e-9 * Math.Max(1.0, Math.Abs(a)))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
