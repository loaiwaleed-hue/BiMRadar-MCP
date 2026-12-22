using System;
using System.Collections.Generic;
using System.Windows.Forms;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;
using Application = Autodesk.Navisworks.Api.Application; // WinForms has an Application too

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>
    /// The path every future Navisworks write tool takes: the Shared WriteRunner (dry_run true by default, preview
    /// allowed with gates off, audit log) on top of one Navisworks transaction. Call on the main thread only.
    /// No write tool uses it yet.
    /// </summary>
    internal static class NavisWrites
    {
        internal static Dictionary<string, object> Run(IWriteOp<Document> op, Dictionary<string, object> arguments)
        {
            Document doc = Application.ActiveDocument;
            if (doc == null || doc.IsClear)
            {
                throw new RpcException(ErrorCodes.NoDocument, "No model is open in Navisworks.");
            }
            var settings = new SettingsStore(SettingsStore.DefaultPath());
            var runner = new WriteRunner<Document>(settings.Load, new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()),
                new DialogConfirm(), () => Environment.UserName, "Navisworks");
            var steps = new List<WriteStep<Document>>
            {
                new WriteStep<Document> { Op = op, Arguments = WriteRunner<Document>.WithoutDryRun(arguments) }
            };
            return runner.Execute(doc, new TransactionUndoScope(new DocumentTransactionHost(doc)), doc.Title,
                op.Name, arguments, op.ActionTitle, steps);
        }

        private sealed class DialogConfirm : IConfirm
        {
            public bool Confirm(string title, string message)
            {
                return MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes;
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
