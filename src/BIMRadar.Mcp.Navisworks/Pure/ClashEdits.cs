using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Counts the changes the clash write ops made (tools, panel, answers from Revit), so that the Clashes panel can
    /// read those tests again. Main thread only, like the ops.
    /// </summary>
    public static class ClashEdits
    {
        private static readonly Dictionary<string, Dictionary<string, int>> Tests = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);

        public static int Changes { get; private set; }

        /// <param name="clashes">Test id and clash id of each changed clash.</param>
        internal static void Raise(IEnumerable<KeyValuePair<string, string>> clashes)
        {
            Changes++;
            foreach (KeyValuePair<string, string> c in clashes)
            {
                Dictionary<string, int> ids;
                if (!Tests.TryGetValue(c.Key, out ids)) { Tests[c.Key] = ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); }
                ids[c.Value] = Changes;
            }
        }

        /// <summary>By test id, the clashes changed after <paramref name="seen"/>.</summary>
        public static IDictionary<string, ICollection<string>> Since(int seen)
        {
            var result = new Dictionary<string, ICollection<string>>(StringComparer.Ordinal);
            foreach (var test in Tests)
            {
                var ids = new HashSet<string>(test.Value.Where(c => c.Value > seen).Select(c => c.Key), StringComparer.OrdinalIgnoreCase);
                if (ids.Count > 0) { result[test.Key] = ids; }
            }
            return result;
        }
    }
}
