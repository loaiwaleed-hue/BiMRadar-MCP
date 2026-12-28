using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;
using Application = Autodesk.Navisworks.Api.Application; // WinForms has an Application too

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// The path every Navisworks write tool takes: the Shared WriteRunner (dry_run true by default, preview
    /// allowed with gates off, audit log) on top of one Navisworks transaction. Call on the main thread only.
    /// </summary>
    internal static class NavisWrites
    {
        /// <summary>The write path's runner (also used by the Clashes panel).</summary>
        internal static WriteRunner<TCtx> Runner<TCtx>()
        {
            var settings = new SettingsStore(SettingsStore.DefaultPath());
            return new WriteRunner<TCtx>(settings.Load, new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()),
                new DialogConfirm(), () => Environment.UserName, "Navisworks");
        }

        /// <summary>One Navisworks transaction of this document as the runner's undo scope.</summary>
        internal static IUndoScope Scope(Document doc) { return new TransactionUndoScope(new DocumentTransactionHost(doc)); }

        /// <summary>Runs one write op; <paramref name="ctx"/> is what the op works on, <paramref name="doc"/> holds the transaction.</summary>
        internal static Dictionary<string, object> Run<TCtx>(Document doc, TCtx ctx, IWriteOp<TCtx> op, Dictionary<string, object> arguments)
        {
            var steps = new List<WriteStep<TCtx>>
            {
                new WriteStep<TCtx> { Op = op, Arguments = WriteRunner<TCtx>.WithoutDryRun(arguments) }
            };
            return Runner<TCtx>().Execute(ctx, Scope(doc), doc.Title,
                op.Name, arguments, op.ActionTitle, steps);
        }

        internal sealed class DialogConfirm : IConfirm
        {
            private static int _open;

            /// <summary>True while a question is on screen. Read by the pipe threads.</summary>
            internal static bool Open { get { return Volatile.Read(ref _open) > 0; } }

            public bool Confirm(string title, string message)
            {
                Interlocked.Increment(ref _open);
                try
                {
                    return MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                }
                finally { Interlocked.Decrement(ref _open); }
            }
        }

        private sealed class DocumentTransactionHost : ITransactionHost
        {
            private readonly Document _doc;
            internal DocumentTransactionHost(Document doc) { _doc = doc; }

            public IHostTransaction Begin(string displayName) { return new Scope(_doc.BeginTransaction(displayName)); }
            public string NextUndoName { get { return _doc.IsUndoDisabled ? null : _doc.NextUndo; } }
            public void RollbackLast() { _doc.Rollback(); }

            private sealed class Scope : IHostTransaction
            {
                private readonly Transaction _transaction;
                internal Scope(Transaction transaction) { _transaction = transaction; }
                public void Commit() { _transaction.Commit(); }
                public void Dispose() { _transaction.Dispose(); }
            }
        }
    }
}
