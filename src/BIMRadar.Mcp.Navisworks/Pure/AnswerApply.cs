using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    public sealed class AnswerResult
    {
        public int Applied;
        public int Dropped;
        public readonly List<string> Failures = new List<string>();
        /// <summary>Assignees that were written, to be remembered.</summary>
        public readonly List<string> Names = new List<string>();
    }

    /// <summary>Applies the answers that waited, through the same path as the panel: switches, one undo step each, audit log.</summary>
    public static class AnswerApply
    {
        /// <summary>The clashes of a test with these ids as they are now; none when the test is gone.</summary>
        public static IDictionary<string, ClashNow> Read<T>(IClashStore<T> store, string testId, ICollection<string> ids) where T : class
        {
            var now = new Dictionary<string, ClashNow>(StringComparer.OrdinalIgnoreCase);
            ClashTestEntry test = store.Tests().FirstOrDefault(t => string.Equals(t.Id, testId, StringComparison.OrdinalIgnoreCase));
            if (test == null) { return now; }
            foreach (ClashResultEntry r in store.Results(test))
            {
                if (r.Id != null && ids.Contains(r.Id)) { now[r.Id] = new ClashNow { Status = r.Status, Assigned = store.Details(r).AssignedTo ?? "" }; }
            }
            return now;
        }

        /// <param name="lines">As <see cref="AnswerCheck.Lines"/> made them (oldest first), with the user's choices.</param>
        public static AnswerResult Run<T>(IList<AnswerLine> lines, AnswerStore files, WriteRunner<IClashStore<T>> runner, IClashStore<T> store,
            IUndoScope scope, string modelTitle, string navisworksUser) where T : class
        {
            var result = new AnswerResult();
            foreach (var answerLines in lines.GroupBy(l => l.Answer))
            {
                ClashAnswer answer = answerLines.Key;
                var apply = answerLines.Where(l => l.Choice == AnswerChoice.Apply && l.Problem != AnswerProblem.Gone).SelectMany(l => l.Clashes).ToList();
                var drop = answerLines.Where(l => l.Choice == AnswerChoice.Drop).SelectMany(l => l.Clashes).ToList();
                if (apply.Count == 0 && drop.Count == 0) { continue; }
                var done = new HashSet<AnswerClash>(drop);
                IDisposable claim = files.Claim(answer);
                if (claim == null) { continue; } // removed in Revit meanwhile
                using (claim)
                {
                    if (apply.Count > 0)
                    {
                        try
                        {
                            Write(answer, apply, runner, store, scope, modelTitle, navisworksUser);
                            result.Applied += apply.Count;
                            done.UnionWith(apply);
                            if (answer.Kind == ClashAnswer.AssignKind && answer.Value.Length > 0 && !result.Names.Contains(answer.Value)) { result.Names.Add(answer.Value); }
                        }
                        catch (Exception ex) { result.Failures.Add(answer.Change + " (" + answer.Test + "): " + ex.Message); }
                    }
                }
                result.Dropped += drop.Count;
                if (done.Count == 0) { continue; }
                List<AnswerClash> left = answer.Clashes.Where(c => !done.Contains(c)).ToList();
                try
                {
                    if (left.Count > 0) { files.Save(answer.With(left)); }
                    else if (!files.Remove(answer)) { result.Failures.Add(answer.Change + " (" + answer.Test + "): done, but its waiting file is in use and stays."); }
                }
                catch (Exception ex) { result.Failures.Add(answer.Change + " (" + answer.Test + "): done, but its waiting file could not be updated: " + ex.Message); }
            }
            return result;
        }

        private static void Write<T>(ClashAnswer answer, IList<AnswerClash> clashes, WriteRunner<IClashStore<T>> runner, IClashStore<T> store,
            IUndoScope scope, string modelTitle, string navisworksUser) where T : class
        {
            List<string> ids = clashes.Select(c => c.Id).ToList();
            if (answer.Kind == ClashAnswer.StatusKind)
            {
                PanelActions.Run(runner, store, scope, modelTitle, () => new SetClashStatusOp<T>(), answer.TestId, ids, "status", answer.Value);
            }
            else if (answer.Kind == ClashAnswer.AssignKind)
            {
                PanelActions.Run(runner, store, scope, modelTitle, () => new AssignClashOp<T>(), answer.TestId, ids, "assigned_to", answer.Value);
            }
            else
            {
                PanelActions.Run(runner, store, scope, modelTitle, () => new CommentClashOp<T>(), answer.TestId, ids, "comment", answer.CommentFor(navisworksUser));
            }
        }
    }
}
