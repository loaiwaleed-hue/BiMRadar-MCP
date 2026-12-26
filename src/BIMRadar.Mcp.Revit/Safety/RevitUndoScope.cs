using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Safety
{
    /// <summary>
    /// One TransactionGroup named "BIMRadar: ..." holding one Transaction per step. Assimilate() merges everything
    /// into a single entry in Revit's Undo list, so one Ctrl+Z reverts the whole call. Any status other than the
    /// expected one is treated as a failure (the runner then rolls the group back).
    /// </summary>
    internal sealed class RevitUndoScope : IUndoScope
    {
        private readonly Document _doc;
        private TransactionGroup _group;
        private Transaction _step;
        private readonly FailureCollector _failures = new FailureCollector();

        internal RevitUndoScope(Document doc) { _doc = doc; }

        public IList<FailureNote> Warnings { get { return _failures.Warnings; } }
        public IList<FailureNote> Errors { get { return _failures.Errors; } }

        public void BeginGroup(string name)
        {
            _group = new TransactionGroup(_doc, name);
            TransactionStatus st = _group.Start();
            if (st != TransactionStatus.Started)
            {
                throw new InvalidOperationException("Revit would not start the undo group (status " + st + ").");
            }
        }

        public void BeginStep(string name)
        {
            _step = new Transaction(_doc, name);

            // No failure dialog may ever open: warnings are dismissed and recorded, errors roll the transaction back.
            FailureHandlingOptions options = _step.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(new WriteFailuresPreprocessor(_failures));
            options.SetClearAfterRollback(true);
            options.SetForcedModalHandling(false);
            _step.SetFailureHandlingOptions(options);

            TransactionStatus st = _step.Start();
            if (st != TransactionStatus.Started)
            {
                throw new InvalidOperationException("Revit would not start a transaction (status " + st + ").");
            }
        }

        public void CommitStep()
        {
            Transaction t = _step;
            _step = null;
            TransactionStatus st;
            // Disposing also after a Commit that threw, so a still open transaction cannot block the group rollback.
            try { st = t.Commit(); }
            finally { t.Dispose(); }
            if (st != TransactionStatus.Committed)
            {
                throw new InvalidOperationException("Revit did not commit the transaction (status " + st
                    + "); Revit may have rejected the change because of errors or warnings.");
            }
        }

        public void RollbackStep()
        {
            Transaction t = _step;
            _step = null;
            if (t == null) { return; }
            try { if (t.HasStarted()) { t.RollBack(); } }
            finally { t.Dispose(); }
        }

        public void Assimilate()
        {
            TransactionStatus st = _group.Assimilate();
            if (st != TransactionStatus.Committed)
            {
                throw new InvalidOperationException("Revit did not merge the undo group (status " + st + ").");
            }
            _group.Dispose();
            _group = null;
        }

        public void RollbackGroup()
        {
            TransactionGroup g = _group;
            _group = null;
            if (g == null) { return; }
            try { if (g.HasStarted()) { g.RollBack(); } }
            finally { g.Dispose(); }
        }
    }
}
