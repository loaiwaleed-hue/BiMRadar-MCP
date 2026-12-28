using System;
using System.Collections.Generic;
using System.Globalization;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    public sealed class ClashTestEntry
    {
        public string Id;
        public string Name;
        /// <summary>The test status as the host names it (New, Old, Partial, Complete).</summary>
        public string Status;
        public DateTime? LastRun;
    }

    /// <summary>One clash result: only what is cheap to read for every result of a test.</summary>
    public sealed class ClashResultEntry
    {
        public string Id;
        public string Name;
        public string Status;
        /// <summary>Null when the result is not in a group.</summary>
        public string GroupId;
        public string GroupName;
        /// <summary>When it was first found; null when the host does not say.</summary>
        public DateTime? Created;
        /// <summary>The host's own object, for the adapter.</summary>
        public object Handle;
    }

    /// <summary>What is read only for the results that are actually returned. Lengths are in document units.</summary>
    public sealed class ClashDetails<T> where T : class
    {
        public double? Distance;
        /// <summary>x, y, z; null when unknown.</summary>
        public double[] Center;
        public T Item1;
        public T Item2;
        public string AssignedTo;
        public string ApprovedBy;
        public DateTime? Created;
    }

    public sealed class ClashComment
    {
        public string Author;
        public string Body;
        public DateTime? Created;
    }

    /// <summary>Clash Detective as the tools see it. The clash plugin implements it on the Clash API; tests fake it.</summary>
    public interface IClashStore<T> where T : class
    {
        /// <summary>Name of the document length unit, e.g. Meters or Feet.</summary>
        string Units { get; }
        IList<ClashTestEntry> Tests();
        IEnumerable<ClashResultEntry> Results(ClashTestEntry test);
        ClashDetails<T> Details(ClashResultEntry result);
        /// <summary>Throws <see cref="CommentsUnavailableException"/> when they cannot be read: never an empty list instead.</summary>
        IList<ClashComment> Comments(ClashResultEntry result);
        /// <summary>Name of the grid intersection nearest to the clash point, or null.</summary>
        string GridName(ClashResultEntry result);

        void RunTest(ClashTestEntry test);
        void SetStatus(ClashResultEntry result, string status);
        void Assign(ClashResultEntry result, string assignedTo);
        void AddComment(ClashResultEntry result, string body);
        /// <summary>Moves the results into the test's group of this name, creating the group when it does not exist.</summary>
        void MoveIntoGroup(ClashTestEntry test, string groupName, IList<ClashResultEntry> results);
    }

    public static class ClashStatus
    {
        public static readonly string[] All = { "New", "Active", "Reviewed", "Approved", "Resolved" };

        /// <summary>The canonical spelling of a status given in any case.</summary>
        public static string Parse(string text)
        {
            string s = (text ?? "").Trim();
            foreach (string status in All)
            {
                if (string.Equals(status, s, StringComparison.OrdinalIgnoreCase)) { return status; }
            }
            throw new RpcException(ErrorCodes.InvalidParams, "Unknown clash status '" + TextLimit.Cap(s, 40)
                + "'. Use one of: " + string.Join(", ", All) + ".");
        }

        /// <summary>Count per status; the five statuses are always present.</summary>
        public static Dictionary<string, object> Count(IEnumerable<ClashResultEntry> results, out int total)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string s in All) { counts[s] = 0; }
            total = 0;
            foreach (ClashResultEntry r in results)
            {
                string key = r.Status ?? "Unknown";
                int n;
                counts.TryGetValue(key, out n);
                counts[key] = n + 1;
                total++;
            }
            var d = new Dictionary<string, object>();
            foreach (var kv in counts) { d[kv.Key] = kv.Value; }
            return d;
        }
    }

    public static class LengthUnits
    {
        /// <summary>Millimetres per document unit, by the unit's name; null when the name is not known.</summary>
        public static double? ToMillimetres(string units)
        {
            switch ((units ?? "").Trim().ToLowerInvariant())
            {
                case "millimeters": return 1.0;
                case "centimeters": return 10.0;
                case "meters": return 1000.0;
                case "kilometers": return 1000000.0;
                case "micrometers": return 0.001;
                case "inches": return 25.4;
                case "feet": return 304.8;
                case "yards": return 914.4;
                case "miles": return 1609344.0;
                case "mils": return 0.0254;
                case "microinches": return 0.0000254;
                default: return null;
            }
        }

        public static double RequireMillimetres(string units)
        {
            double? factor = ToMillimetres(units);
            if (!factor.HasValue)
            {
                throw new RpcException(ErrorCodes.ToolFailed, "Unknown document unit '" + units + "'; distances cannot be converted to mm.");
            }
            return factor.Value;
        }

        public static double Round(double value) { return Math.Round(value, 2, MidpointRounding.AwayFromZero); }

        public static string Text(double value) { return Round(value).ToString("0.##", CultureInfo.InvariantCulture); }
    }
}
