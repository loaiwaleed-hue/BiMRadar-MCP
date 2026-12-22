using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Navisworks.Pure;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        /// <summary>Behaves like a Navisworks document: a commit pushes an undo entry only when something changed.</summary>
        private sealed class FakeTransactions : ITransactionHost
        {
            public readonly Stack<string> Undo = new Stack<string>();
            public bool Changed;

            private sealed class Tx : IHostTransaction
            {
                private readonly FakeTransactions _owner;
                private readonly string _name;
                public Tx(FakeTransactions owner, string name) { _owner = owner; _name = name; }
                public void Commit() { if (_owner.Changed) { _owner.Undo.Push(_name); _owner.Changed = false; } }
                public void Dispose() { }
            }

            public IHostTransaction Begin(string displayName) { return new Tx(this, displayName); }
            public string NextUndoName { get { return Undo.Count > 0 ? Undo.Peek() : null; } }
            public void RollbackLast() { Undo.Pop(); }
        }

        private sealed class FakeNavisOp : IWriteOp<FakeTransactions>
        {
            public bool Fail;
            public int Applied;
            public string Name { get { return "fake_write"; } }
            public PermissionLevel Level { get { return PermissionLevel.Write; } }
            public bool Irreversible { get { return false; } }
            public string ActionTitle { get { return "Fake write"; } }

            public Plan BuildPlan(FakeTransactions ctx, Dictionary<string, object> arguments)
            {
                var plan = new Plan();
                plan.Items.Add(new PlanItem());
                return plan;
            }

            public Dictionary<string, object> Apply(FakeTransactions ctx, Plan plan)
            {
                Applied++;
                ctx.Changed = true;
                if (Fail) { throw new InvalidOperationException("broke halfway"); }
                return new Dictionary<string, object>();
            }
        }

        private static Dictionary<string, object> RunNavisWrite(FakeTransactions doc, FakeNavisOp op, bool allowWrites, object dryRun)
        {
            var runner = new WriteRunner<FakeTransactions>(
                () => new McpSettings(allowWrites, false, false, false, null, "settings.json"),
                new ListAudit(), null, () => "u", "Navisworks");
            var args = new Dictionary<string, object>();
            if (dryRun != null) { args["dry_run"] = dryRun; }
            var steps = new List<WriteStep<FakeTransactions>> { new WriteStep<FakeTransactions> { Op = op, Arguments = new Dictionary<string, object>() } };
            return runner.Execute(doc, new TransactionUndoScope(doc), "m", op.Name, args, op.ActionTitle, steps);
        }

        private sealed class ListAudit : IAuditSink
        {
            public string Write(AuditEntry entry) { return null; }
        }

        private static void RegisterNavisworks()
        {
            Add("navisworks write: dry_run defaults to true and previews even with writes off", () =>
            {
                var doc = new FakeTransactions();
                var op = new FakeNavisOp();
                var r = RunNavisWrite(doc, op, false, null);
                Equal(true, r["dryRun"], "preview");
                Equal(false, r["applyEnabled"], "gate reported");
                Equal(0, op.Applied, "not applied");
                Equal(0, doc.Undo.Count, "no undo entry");
                Equal(ErrorCodes.Disabled, Throws<RpcException>(() => RunNavisWrite(doc, op, false, false)).Code, "apply refused");
            });

            Add("navisworks write: applying makes exactly one undo entry and the note names Navisworks", () =>
            {
                var doc = new FakeTransactions();
                var r = RunNavisWrite(doc, new FakeNavisOp(), true, false);
                Equal(1, doc.Undo.Count, "one entry");
                True(doc.Undo.Peek().StartsWith("BIMRadar: Fake write #", StringComparison.Ordinal), doc.Undo.Peek());
                True(((string)r["note"]).Contains("Ctrl+Z in Navisworks"), (string)r["note"]);
            });

            Add("navisworks write: a failure reverts our step only, never the user's earlier action", () =>
            {
                var doc = new FakeTransactions();
                doc.Undo.Push("User action");
                var ex = Throws<RpcException>(() => RunNavisWrite(doc, new FakeNavisOp { Fail = true }, true, false));
                True(ex.Message.Contains("Rolled back"), ex.Message);
                Equal("User action", string.Join(",", doc.Undo), "only ours reverted");
            });

            Add("navisworks write: rollback with nothing recorded leaves the undo stack alone and says so", () =>
            {
                var doc = new FakeTransactions();
                doc.Undo.Push("User action");
                var scope = new TransactionUndoScope(doc);
                scope.BeginGroup("BIMRadar: Nothing");
                Throws<InvalidOperationException>(() => scope.RollbackGroup());
                Equal("User action", string.Join(",", doc.Undo), "untouched");
            });

            Add("navisworks info: year, file names, models and the Manage flag", () =>
            {
                Equal(2022, DocumentSummary.YearFromMajorVersion(19), "2022");
                Equal(2027, DocumentSummary.YearFromMajorVersion(24), "2027");
                var d = DocumentSummary.Build(@"C:\jobs\coord.nwf", "coord.nwf", "Meters",
                    new List<string> { @"C:\jobs\arch.nwc", "https://host/x/mep.rvt", null }, 2025, "22.0.0.0", false);
                Equal("coord.nwf", d["fileName"], "file");
                Equal(3, d["modelCount"], "count");
                var models = ((List<object>)d["models"]).Cast<Dictionary<string, object>>().Select(m => (string)m["fileName"]);
                Equal("arch.nwc|mep.rvt|", string.Join("|", models), "names");
                Equal(false, d["isManage"], "simulate");
            });

            Add("queue: messages name the host application given", () =>
            {
                var q = new SerialQueue<object>(() => RaiseResult.Denied, null, "Navisworks");
                var ex = Throws<RpcException>(() => q.Submit("t", c => null, 10));
                True(ex.Message.StartsWith("Navisworks is busy", StringComparison.Ordinal), ex.Message);
            });
        }
    }
}
