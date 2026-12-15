using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>Revit's failure severities, reduced to what the decision needs (mirrors FailureSeverity without Revit types).</summary>
    public enum FailureKind { None, Warning, Error, DocumentCorruption }

    public enum FailureDecision
    {
        /// <summary>Leave it alone.</summary>
        Continue,
        /// <summary>Remove the warning so no dialog opens, but record its text.</summary>
        DeleteWarning,
        /// <summary>Roll the whole transaction (and therefore the group) back.</summary>
        RollBack
    }

    /// <summary>One Revit warning or error: its text and the elements it names.</summary>
    public sealed class FailureNote
    {
        public string Text;
        public List<long> ElementIds = new List<long>();

        public Dictionary<string, object> ToDictionary()
        {
            var ids = new List<object>();
            foreach (long id in ElementIds) { ids.Add(id); }
            return new Dictionary<string, object> { { "text", Text }, { "elementIds", ids } };
        }
    }

    /// <summary>
    /// Decides what to do with Revit failures raised inside our transactions and collects them for the tool result,
    /// the error text and the audit log. Revit-free; the Revit side only feeds it what the FailuresAccessor reports.
    /// </summary>
    public sealed class FailureCollector
    {
        private readonly List<FailureNote> _warnings = new List<FailureNote>();
        private readonly List<FailureNote> _errors = new List<FailureNote>();

        public IList<FailureNote> Warnings { get { return _warnings; } }
        public IList<FailureNote> Errors { get { return _errors; } }

        public static FailureDecision Decide(FailureKind kind)
        {
            switch (kind)
            {
                case FailureKind.Warning: return FailureDecision.DeleteWarning;
                case FailureKind.Error: return FailureDecision.RollBack;
                case FailureKind.DocumentCorruption: return FailureDecision.RollBack;
                default: return FailureDecision.Continue;
            }
        }

        /// <summary>Records the failure and returns the decision. The same text and elements are recorded only once.</summary>
        public FailureDecision Record(FailureKind kind, string text, IEnumerable<long> elementIds)
        {
            FailureDecision d = Decide(kind);
            if (d == FailureDecision.Continue) { return d; }

            var note = new FailureNote { Text = string.IsNullOrEmpty(text) ? "(no description)" : text };
            if (elementIds != null) { note.ElementIds.AddRange(elementIds); }
            var target = d == FailureDecision.DeleteWarning ? _warnings : _errors;
            foreach (FailureNote existing in target)
            {
                if (existing.Text == note.Text && string.Join(",", existing.ElementIds) == string.Join(",", note.ElementIds)) { return d; }
            }
            target.Add(note);
            return d;
        }

        public static List<object> ToObjects(IEnumerable<FailureNote> notes)
        {
            var list = new List<object>();
            foreach (FailureNote n in notes) { list.Add(n.ToDictionary()); }
            return list;
        }

        public static string JoinTexts(IEnumerable<FailureNote> notes)
        {
            var parts = new List<string>();
            foreach (FailureNote n in notes)
            {
                parts.Add(n.Text + (n.ElementIds.Count > 0 ? " (elements " + string.Join(", ", n.ElementIds) + ")" : ""));
            }
            return string.Join("; ", parts.ToArray());
        }
    }
}
