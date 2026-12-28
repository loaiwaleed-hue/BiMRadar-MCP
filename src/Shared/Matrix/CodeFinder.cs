using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>Finds the parameter that holds the codes of a matrix by its values, whatever its name.</summary>
    public sealed class CodeFinder
    {
        private readonly HashSet<string> _codes;
        /// <summary>Parameter name to the matrix codes seen in it.</summary>
        private readonly Dictionary<string, HashSet<string>> _holds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        public CodeFinder(IEnumerable<string> codes)
        {
            _codes = new HashSet<string>((codes ?? new string[0]).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()), StringComparer.OrdinalIgnoreCase);
        }

        public bool HasCodes { get { return _codes.Count > 0; } }

        public void See(string parameter, string value)
        {
            if (string.IsNullOrEmpty(parameter) || value == null || !_codes.Contains(value.Trim())) { return; }
            HashSet<string> held;
            if (!_holds.TryGetValue(parameter, out held)) { _holds[parameter] = held = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
            held.Add(value.Trim());
        }

        /// <summary>The one with the most different codes; null when none has two: one alone can be a coincidence.</summary>
        public string Best
        {
            get { return _holds.Where(h => h.Value.Count >= 2).OrderByDescending(h => h.Value.Count).ThenBy(h => h.Key, StringComparer.OrdinalIgnoreCase).Select(h => h.Key).FirstOrDefault(); }
        }
    }
}
