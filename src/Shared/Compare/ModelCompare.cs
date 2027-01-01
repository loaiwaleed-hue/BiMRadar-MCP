using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Compare
{
    /// <summary>One element as it was at one time.</summary>
    internal sealed class ElementState
    {
        internal string Uid, Category = "", Name = "";
        internal long Id;
        /// <summary>Min x, y, z then max x, y, z, in millimetres.</summary>
        internal double[] Box = new double[6];
        internal string Type = "";
        internal readonly Dictionary<string, string> Parameters = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal sealed class ModelState
    {
        internal string Title = "";
        internal DateTime Time;
        internal readonly Dictionary<string, ElementState> Elements = new Dictionary<string, ElementState>(StringComparer.Ordinal);

        internal void Add(ElementState e) { Elements[e.Uid] = e; }

        internal string ToJson()
        {
            var list = new List<object>();
            foreach (ElementState e in Elements.Values)
            {
                var parameters = new Dictionary<string, object>();
                foreach (var p in e.Parameters) { parameters[p.Key] = p.Value; }
                list.Add(new List<object> { e.Uid, e.Id, e.Category, e.Name, e.Type, string.Join(" ", e.Box.Select(v => v.ToString("0.#", CultureInfo.InvariantCulture)).ToArray()), parameters });
            }
            return Json.Serialize(new Dictionary<string, object> { { "version", 1L }, { "title", Title }, { "time", Time.ToString("s", CultureInfo.InvariantCulture) }, { "elements", list } });
        }

        internal static ModelState FromJson(string text)
        {
            var root = (Dictionary<string, object>)Json.Parse(text);
            var state = new ModelState { Title = (string)root["title"], Time = DateTime.Parse((string)root["time"], CultureInfo.InvariantCulture) };
            foreach (List<object> v in (List<object>)root["elements"])
            {
                var e = new ElementState { Uid = (string)v[0], Id = Convert.ToInt64(v[1], CultureInfo.InvariantCulture), Category = (string)v[2], Name = (string)v[3], Type = (string)v[4] };
                e.Box = ((string)v[5]).Split(' ').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                foreach (var p in (Dictionary<string, object>)v[6]) { e.Parameters[p.Key] = (string)p.Value; }
                state.Add(e);
            }
            return state;
        }
    }

    internal enum ChangeKind { Added, Changed, Deleted }

    internal sealed class ElementChange
    {
        internal ChangeKind Kind;
        /// <summary>The element now; for a deleted one, as it was.</summary>
        internal ElementState Element;
        internal string What = "";
    }

    internal static class ModelDiff
    {
        internal const double ToleranceMm = 5;

        /// <summary>Added, changed and deleted, by category and id. Elements are the same one when their unique id is.</summary>
        internal static List<ElementChange> Compare(ModelState old, ModelState now, double toleranceMm = ToleranceMm)
        {
            if (old.Elements.Count > 0 && now.Elements.Count > 0 && !old.Elements.Keys.Any(now.Elements.ContainsKey))
            {
                throw new InvalidOperationException("The two share no element: they are not versions of the same model.");
            }
            var changes = new List<ElementChange>();
            foreach (ElementState e in now.Elements.Values)
            {
                ElementState before;
                if (!old.Elements.TryGetValue(e.Uid, out before)) { changes.Add(new ElementChange { Kind = ChangeKind.Added, Element = e }); continue; }
                string what = What(before, e, toleranceMm);
                if (what.Length > 0) { changes.Add(new ElementChange { Kind = ChangeKind.Changed, Element = e, What = what }); }
            }
            foreach (ElementState e in old.Elements.Values)
            {
                if (!now.Elements.ContainsKey(e.Uid)) { changes.Add(new ElementChange { Kind = ChangeKind.Deleted, Element = e }); }
            }
            return changes.OrderBy(c => c.Kind).ThenBy(c => c.Element.Category, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Element.Id).ToList();
        }

        private static string What(ElementState a, ElementState b, double tolerance)
        {
            var parts = new List<string>();
            if (!string.Equals(a.Type, b.Type, StringComparison.Ordinal)) { parts.Add("type: " + a.Type + " to " + b.Type); }
            bool moved = false, sized = false;
            for (int k = 0; k < 3; k++)
            {
                double from = b.Box[k] - a.Box[k], to = b.Box[k + 3] - a.Box[k + 3];
                if (Math.Abs(from - to) > tolerance) { sized = true; }
                else if (Math.Abs(from) > tolerance) { moved = true; }
            }
            if (sized) { parts.Add("shape or size"); } else if (moved) { parts.Add("moved"); }
            var names = a.Parameters.Keys.Union(b.Parameters.Keys).Where(n =>
            {
                string x, y;
                a.Parameters.TryGetValue(n, out x);
                b.Parameters.TryGetValue(n, out y);
                return !string.Equals(x ?? "", y ?? "", StringComparison.Ordinal);
            }).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0) { parts.Add("parameters: " + string.Join(", ", names.Take(5).ToArray()) + (names.Count > 5 ? " +" + (names.Count - 5) + " more" : "")); }
            return string.Join("; ", parts.ToArray());
        }

        /// <summary>The list for Excel.</summary>
        internal static string Csv(IEnumerable<ElementChange> changes)
        {
            Func<string, string> cell = s => "\"" + ((s ?? "").Length > 0 && "=+-@".IndexOf(s[0]) >= 0 ? "'" : "") + (s ?? "").Replace("\"", "\"\"") + "\"";
            var lines = new List<string> { "Change,Category,Name,Id,What changed" };
            foreach (ElementChange c in changes)
            {
                lines.Add(string.Join(",", new[] { c.Kind.ToString(), cell(c.Element.Category), cell(c.Element.Name), c.Element.Id.ToString(CultureInfo.InvariantCulture), cell(c.What) }));
            }
            return string.Join("\r\n", lines.ToArray()) + "\r\n";
        }
    }
}
