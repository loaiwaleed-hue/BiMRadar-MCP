using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>One open Navisworks transaction. It can only be committed; there is no abort.</summary>
    public interface IHostTransaction : IDisposable
    {
        void Commit();
    }

    /// <summary>The parts of a Navisworks document the undo scope needs.</summary>
    public interface ITransactionHost
    {
        IHostTransaction Begin(string displayName);
        /// <summary>Name of the transaction that Undo would revert next, or null.</summary>
        string NextUndoName { get; }
        void RollbackLast();
    }

    /// <summary>
    /// One write call = one Navisworks transaction = one undo step. A rollback commits and then reverts that step.
    /// The step is only reverted when the top of the undo stack carries our unique name, so an earlier action of
    /// the user (or an earlier call of ours) can never be undone by mistake.
    /// </summary>
    public sealed class TransactionUndoScope : IUndoScope
    {
        private static int _sequence;
        private readonly ITransactionHost _host;
        private IHostTransaction _transaction;
        private string _name;
        private readonly List<FailureNote> _none = new List<FailureNote>();

        public TransactionUndoScope(ITransactionHost host) { _host = host; }

        /// <summary>Name shown in the Undo list.</summary>
        public string UndoEntryName { get { return _name; } }

        public void BeginGroup(string name)
        {
            _name = name + " #" + System.Threading.Interlocked.Increment(ref _sequence);
            _transaction = _host.Begin(_name);
        }

        // Navisworks has no nested steps we rely on: everything belongs to the one transaction.
        public void BeginStep(string name) { }
        public void CommitStep() { }
        public void RollbackStep() { }

        public void Assimilate() { CommitAndClose(); }

        public void RollbackGroup()
        {
            if (_transaction == null) { return; }
            CommitAndClose();
            if (!string.Equals(_host.NextUndoName, _name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("no undo entry '" + _name + "' was found: either nothing had been changed yet, "
                    + "or the change could not be reverted automatically");
            }
            _host.RollbackLast();
        }

        public IList<FailureNote> Warnings { get { return _none; } }
        public IList<FailureNote> Errors { get { return _none; } }

        private void CommitAndClose()
        {
            IHostTransaction t = _transaction;
            if (t == null) { return; }
            _transaction = null;
            using (t) { t.Commit(); }
        }
    }
}
