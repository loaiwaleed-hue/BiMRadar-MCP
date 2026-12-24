using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>
    /// Decides whether a Revit document is the file a Navisworks item came from. Pure text logic, unit-tested.
    /// Rules: docs/decisions/N1d-clash-to-revit.md.
    /// </summary>
    internal static class DocumentNames
    {
        internal const int NoMatch = -1;
        /// <summary>The same full path.</summary>
        internal const int SamePath = 0;
        /// <summary>The same file name without its extension.</summary>
        internal const int SameName = 1;
        /// <summary>The same after removing a detached mark, an exported view name or the local-copy user name.</summary>
        internal const int SameAfterCleanup = 2;

        private static readonly string[] Extensions = { ".rvt", ".nwc", ".nwd", ".nwf" };
        private static readonly Regex Detached = new Regex(@"(_detached| *\(detached\))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // What the Revit exporter (or a user following it) appends to the model name of an NWC.
        private static readonly Regex ViewSuffix = new Regex(@"\s*-\s*(3D View\b|\{3D\b|Navisworks\b).*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Last segment of a Windows path or URL (independent of the OS running the tests).</summary>
        internal static string FileName(string path)
        {
            if (string.IsNullOrEmpty(path)) { return ""; }
            return path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1).Trim();
        }

        /// <summary>The file name without folder and without .rvt / .nwc / .nwd / .nwf.</summary>
        internal static string Stem(string path)
        {
            string s = FileName(path);
            bool cut = true;
            while (cut)
            {
                cut = false;
                foreach (string ext in Extensions)
                {
                    if (s.Length > ext.Length && s.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    {
                        s = s.Substring(0, s.Length - ext.Length).TrimEnd();
                        cut = true;
                    }
                }
            }
            return s;
        }

        /// <summary>The stem without the detached mark, the local-copy suffix "_userName" and (NWC/NWD/NWF only) the view name.</summary>
        internal static string Clean(string path, string userName)
        {
            string name = FileName(path);
            bool exported = name.EndsWith(".nwc", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".nwd", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".nwf", StringComparison.OrdinalIgnoreCase);
            string s = Stem(name);
            if (exported) { s = Cut(s, ViewSuffix); }
            s = Cut(s, Detached);
            if (!string.IsNullOrEmpty(userName))
            {
                string suffix = "_" + userName;
                if (s.Length > suffix.Length && s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - suffix.Length); }
            }
            return Stem(s); // "Model.rvt_detached" leaves an extension behind
        }

        private static string Cut(string s, Regex suffix)
        {
            string cut = suffix.Replace(s, "").TrimEnd();
            return cut.Length == 0 ? s : cut;
        }

        /// <summary>
        /// How well one source file of an item fits a document; the lower the better, <see cref="NoMatch"/> when it does not.
        /// </summary>
        internal static int Match(string source, string documentTitle, string documentPath, string userName)
        {
            if (string.IsNullOrWhiteSpace(source)) { return NoMatch; }
            if (HasFolder(source) && HasFolder(documentPath)
                && string.Equals(source.Replace('/', '\\'), documentPath.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
            {
                return SamePath;
            }
            int best = NoMatch;
            foreach (string name in new[] { documentTitle, documentPath })
            {
                if (string.IsNullOrWhiteSpace(name)) { continue; }
                if (string.Equals(Stem(source), Stem(name), StringComparison.OrdinalIgnoreCase)) { return SameName; }
                if (string.Equals(Clean(source, userName), Clean(name, userName), StringComparison.OrdinalIgnoreCase)) { best = SameAfterCleanup; }
            }
            return best;
        }

        /// <summary>The best <see cref="Match"/> of any of an item's source files.</summary>
        internal static int Best(IList<string> sources, string documentTitle, string documentPath, string userName)
        {
            int best = NoMatch;
            foreach (string source in sources)
            {
                int rank = Match(source, documentTitle, documentPath, userName);
                if (rank != NoMatch && (best == NoMatch || rank < best)) { best = rank; }
            }
            return best;
        }

        /// <summary>True when one name is the other plus "_something" or " - something": worth telling the user, never enough to match.</summary>
        internal static bool LooksSimilar(string source, string documentTitle)
        {
            string a = Stem(source), b = Stem(documentTitle);
            if (a.Length > b.Length) { string t = a; a = b; b = t; }
            if (a.Length == 0 || b.Length == a.Length || !b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) { return false; }
            string rest = b.Substring(a.Length);
            return rest.StartsWith("_", StringComparison.Ordinal) || rest.StartsWith(" - ", StringComparison.Ordinal);
        }

        /// <summary>
        /// The linked file's name from a link instance label ("RVT Links: Arch.rvt : 1 : location &lt;Not Shared&gt;"),
        /// or null when the label has another shape.
        /// </summary>
        internal static string LinkFileName(string label)
        {
            if (string.IsNullOrEmpty(label)) { return null; }
            int category = label.IndexOf(": ", StringComparison.Ordinal);
            // "Category: name" - but a name that already starts with the file must not lose it.
            if (category >= 0 && !(category > 0 && label[category - 1] == ' ')) { label = label.Substring(category + 2); }
            int end = label.IndexOf(" : ", StringComparison.Ordinal);
            string name = (end < 0 ? label : label.Substring(0, end)).Trim();
            return name.Length == 0 ? null : name;
        }

        private static bool HasFolder(string path)
        {
            return !string.IsNullOrEmpty(path) && path.IndexOfAny(new[] { '\\', '/' }) >= 0;
        }

        /// <summary>A view name Revit accepts, at most 80 characters.</summary>
        internal static string ViewName(IList<string> clashNames)
        {
            string list = clashNames.Count <= 3 ? string.Join(", ", clashNames) : clashNames[0] + " +" + (clashNames.Count - 1);
            string name = Regex.Replace("BIMRadar Clash - " + list, @"[\\:{}\[\]|;<>?`~\r\n\t]", "_");
            return name.Length <= 80 ? name : name.Substring(0, 80).TrimEnd();
        }
    }
}
