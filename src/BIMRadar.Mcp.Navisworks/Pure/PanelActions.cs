using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Clashes;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The panel's Set status / Assign / Comment: the same write ops as the tools, so the settings switches, the undo
    /// transaction and the audit log apply. More than 500 results are several steps of one call: still one undo step.
    /// </summary>
    public static class PanelActions
    {
        /// <summary>Above this many results the user is asked first.</summary>
        public const int ConfirmAbove = ClashAnswer.ConfirmAbove;

        public static Dictionary<string, object> Run<T>(WriteRunner<IClashStore<T>> runner, IClashStore<T> store, IUndoScope scope,
            string modelTitle, Func<IWriteOp<IClashStore<T>>> op, string testId, IList<string> ids, string argument, string value)
            where T : class
        {
            var steps = new List<WriteStep<IClashStore<T>>>();
            IWriteOp<IClashStore<T>> first = null;
            for (int from = 0; from < ids.Count; from += ClashArgs.MaxResultIds)
            {
                var chunk = new List<object>();
                for (int i = from; i < ids.Count && i < from + ClashArgs.MaxResultIds; i++) { chunk.Add(ids[i]); }
                IWriteOp<IClashStore<T>> next = op();
                first = first ?? next;
                steps.Add(new WriteStep<IClashStore<T>>
                {
                    Op = next,
                    Arguments = new Dictionary<string, object> { { "result_ids", chunk }, { "test", testId }, { argument, value } }
                });
            }
            if (first == null) { throw new RpcException(ErrorCodes.InvalidParams, "There are no clashes to change."); }
            var audit = new Dictionary<string, object>
            {
                { "from", "Clashes panel" }, { "test", testId }, { argument, value }, { "results", ids.Count }, { "dry_run", false }
            };
            return runner.Execute(store, scope, modelTitle, first.Name, audit, first.ActionTitle, steps);
        }
    }
}
