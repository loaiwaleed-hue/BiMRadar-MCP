using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>
    /// Suggests which matrix element a category, type or system of the model belongs to, by comparing words. Only a
    /// suggestion: when two elements fit equally well it says nothing.
    /// </summary>
    public sealed class MatrixMatcher
    {
        private static readonly string[] Filler = { "and", "with", "w", "the", "of", "for", "all", "other", "others", "etc", "related", "system", "systems", "network", "work", "works" };
        private static readonly string[] Extras = { "fitting", "accessory", "insulation", "lining", "placeholder" };
        // Words of a category name that a matrix leaves out: its "Columns" are Revit's "Structural Columns".
        private static readonly string[] Qualifiers = { "structural", "flex" };
        private static readonly Dictionary<string, string> Synonyms = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "speciality", "specialty" }, { "acce", "accessory" }, { "acc", "accessory" }, { "accs", "accessory" }, { "furnishing", "furniture" },
            { "beam", "framing" }, { "footing", "foundation" }, { "equipments", "equipment" }, { "caseworks", "casework" }, { "sanitary", "plumbing" }, { "stair", "stair" }, { "duct", "duct" }
        };

        private sealed class Words
        {
            internal int Index;
            internal string First;
            internal HashSet<string> All;
            /// <summary>The words of each part of a name such as "Casework-Fixed furniture".</summary>
            internal List<HashSet<string>> Parts;
        }

        private readonly List<Words> _elements = new List<Words>();

        /// <param name="disciplines">Only elements of these disciplines; null for all.</param>
        public MatrixMatcher(ClashMatrix matrix, ICollection<string> disciplines = null)
        {
            for (int i = 0; i < matrix.Elements.Count; i++)
            {
                MatrixElement e = matrix.Elements[i];
                if (disciplines != null && e.Discipline != null && !disciplines.Contains(e.Discipline, StringComparer.OrdinalIgnoreCase)) { continue; }
                List<string> words = Split(e.Name);
                if (words.Count > 0) { _elements.Add(new Words { Index = i, First = words[0], All = new HashSet<string>(words), Parts = (e.Name ?? "").Split('-', '/', '&', ',', '+').Select(p => new HashSet<string>(Split(p))).Where(p => p.Count > 0).ToList() }); }
            }
        }

        /// <summary>The element, or -1 when none or several fit.</summary>
        /// <param name="names">Other names of the thing: family, type, system. May be null or hold nulls.</param>
        public int Suggest(string category, params string[] names)
        {
            // A name that holds every word of a matrix element says more than the category.
            var all = new HashSet<string>(Split(category));
            foreach (string n in names ?? new string[0]) { all.UnionWith(Split(n)); }
            int best = Pick(_elements.Where(e => e.All.Count >= 2 && e.All.IsSubsetOf(all)), e => e.All.Count);
            if (best != -1) { return best; }

            List<string> words = Split(category).Where(w => !Qualifiers.Contains(w)).ToList();
            if (words.Count == 0) { return -1; }
            return Pick(_elements.Where(e => Fits(e, words)), e => (double)words.Count(e.All.Contains) / e.All.Count + (e.First == words[0] ? 1 : 0));
        }

        private static bool Fits(Words e, List<string> category)
        {
            if (e.Parts.Any(p => p.SetEquals(category))) { return true; }
            int shared = category.Count(e.All.Contains);
            if (shared == category.Count) { return shared * 2 >= e.All.Count(w => !Extras.Contains(w)) || e.All.Count <= 2; }
            // "Duct Accessories" for "Ducts & fittings".
            return shared > 0 && e.First == category[0] && category.All(w => e.All.Contains(w) || Extras.Contains(w));
        }

        private static int Pick(IEnumerable<Words> fits, Func<Words, double> score)
        {
            int best = -1;
            double top = 0;
            foreach (Words e in fits)
            {
                double s = score(e);
                if (s > top + 1e-9) { top = s; best = e.Index; }
                else if (Math.Abs(s - top) <= 1e-9) { best = -1; }
            }
            return best;
        }

        internal static List<string> Split(string text)
        {
            var list = new List<string>();
            var word = new System.Text.StringBuilder();
            foreach (char c in Spaced(text) + " ")
            {
                if (char.IsLetter(c)) { word.Append(char.ToLowerInvariant(c)); continue; }
                if (word.Length == 0) { continue; }
                string w = Single(word.ToString());
                word.Length = 0;
                if (w.Length > 1 && !Filler.Contains(w) && !list.Contains(w)) { list.Add(w); }
            }
            return list;
        }

        /// <summary>"MechanicalEquipment" as "Mechanical Equipment"; "HVACDucts" stays, its border is not clear.</summary>
        private static string Spaced(string text)
        {
            var s = new System.Text.StringBuilder();
            char before = ' ';
            foreach (char c in text ?? "")
            {
                if (char.IsUpper(c) && char.IsLower(before)) { s.Append(' '); }
                s.Append(c);
                before = c;
            }
            return s.ToString();
        }

        private static string Single(string w)
        {
            string s;
            if (Synonyms.TryGetValue(w, out s)) { return s; }
            if (w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal)) { w = w.Substring(0, w.Length - 3) + "y"; }
            else if (w.Length > 4 && (w.EndsWith("xes", StringComparison.Ordinal) || w.EndsWith("ches", StringComparison.Ordinal) || w.EndsWith("shes", StringComparison.Ordinal))) { w = w.Substring(0, w.Length - 2); }
            else if (w.Length > 3 && w.EndsWith("s", StringComparison.Ordinal) && !w.EndsWith("ss", StringComparison.Ordinal)) { w = w.Substring(0, w.Length - 1); }
            return Synonyms.TryGetValue(w, out s) ? s : w;
        }
    }
}
