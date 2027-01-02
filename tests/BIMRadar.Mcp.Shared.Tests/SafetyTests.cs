using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BIMRadar.Mcp.Shared.Tests
{
    internal static partial class Program
    {
        private sealed class FakeScope : IUndoScope
        {
            public readonly List<string> Calls = new List<string>();
            public bool FailAssimilate, FailRollbackGroup;
            public readonly List<FailureNote> WarningList = new List<FailureNote>();
            public readonly List<FailureNote> ErrorList = new List<FailureNote>();
            public IList<FailureNote> Warnings { get { return WarningList; } }
            public IList<FailureNote> Errors { get { return ErrorList; } }
            public void BeginGroup(string name) { Calls.Add("group:" + name); }
            public void BeginStep(string name) { Calls.Add("begin"); }
            public bool FailCommit;
            public void CommitStep() { Calls.Add("commit"); if (FailCommit) { throw new InvalidOperationException("Revit did not commit the transaction (status RolledBack)"); } }
            public void RollbackStep() { Calls.Add("rollbackStep"); }
            public void Assimilate() { Calls.Add("assimilate"); if (FailAssimilate) { throw new InvalidOperationException("assimilate failed"); } }
            public void RollbackGroup() { Calls.Add("rollbackGroup"); if (FailRollbackGroup) { throw new InvalidOperationException("rollback failed"); } }
        }

        private sealed class FakeConfirm : IConfirm
        {
            public bool Answer = true; public int Asked;
            public bool Confirm(string title, string message) { Asked++; return Answer; }
        }

        private sealed class MemoryAudit : IAuditSink
        {
            public readonly List<AuditEntry> Entries = new List<AuditEntry>();
            public string Write(AuditEntry e) { Entries.Add(e); return null; }
        }

        private sealed class FakeOp : IWriteOp<string>
        {
            public string Name { get; set; }
            public PermissionLevel Level { get; set; }
            public bool Irreversible { get; set; }
            public string ActionTitle { get { return "Fake"; } }
            public int Applied, Planned;
            public bool ThrowOnApply;
            public int Items = 2;
            public bool BadItem, AllUnchanged;
            public FakeOp(string name) { Name = name; Level = PermissionLevel.Write; }
            public Plan BuildPlan(string ctx, Dictionary<string, object> args)
            {
                Planned++;
                if (args.ContainsKey("bad")) { throw new RpcException(ErrorCodes.InvalidParams, "bad argument"); }
                var p = new Plan();
                for (int i = 0; i < Items; i++)
                {
                    p.Items.Add(new PlanItem { UniqueId = "u" + i, ElementId = 100 + i, Before = "a", After = "b",
                        Unchanged = AllUnchanged, Error = BadItem && i == 1 ? "cannot set" : null });
                }
                return p;
            }
            public Dictionary<string, object> Apply(string ctx, Plan plan)
            {
                Applied++;
                if (ThrowOnApply) { throw new InvalidOperationException("boom"); }
                return new Dictionary<string, object> { { "set", plan.ChangeCount } };
            }
        }

        private sealed class Rig
        {
            public McpSettings Settings = new McpSettings(true, false, false, false, null, "C:\\s.json");
            public FakeScope Scope = new FakeScope();
            public FakeConfirm Confirm = new FakeConfirm();
            public MemoryAudit Audit = new MemoryAudit();
            public WriteRunner<string> Runner;
            public Rig() { Runner = new WriteRunner<string>(() => Settings, Audit, Confirm, () => "tester"); }
            public Dictionary<string, object> Run(Dictionary<string, object> args, params FakeOp[] ops)
            {
                var steps = ops.Select(o => new WriteStep<string> { Op = o, Arguments = WriteRunner<string>.WithoutDryRun(args) }).ToList();
                return Runner.Execute("ctx", Scope, "Model.rvt", ops.Length == 1 ? ops[0].Name : "batch", args, "Fake action", steps);
            }
        }

        private static Dictionary<string, object> DR(bool? dry)
        {
            var d = new Dictionary<string, object>();
            if (dry.HasValue) { d["dry_run"] = dry.Value; }
            return d;
        }

        private static void RegisterSafety()
        {
            // ---------------------------------------------------------------- settings
            Add("settings: a missing file is created with every gate on", () =>
            {
                string dir = TempDir(); string path = Path.Combine(dir, "sub", "settings.json");
                var s = new SettingsStore(path).Load();
                True(File.Exists(path), "file created");
                True(s.AllowWrites && s.AllowDelete && s.AllowRunCode && s.AllowExportOverwrite, "all on");
                True(s.Problem == null, "no problem");
                var again = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path));
                Equal(true, again["allowWrites"], "file says true"); Equal(true, again["allowExportOverwrite"], "all four true");
            });

            Add("settings: values are read at every call (flip without restart)", () =>
            {
                string path = Path.Combine(TempDir(), "settings.json");
                var store = new SettingsStore(path);
                store.Load();
                True(store.Load().AllowWrites, "on by default");
                File.WriteAllText(path, "{\"allowWrites\": false, \"allowDelete\": true}");
                var s = store.Load();
                True(!s.AllowWrites && s.AllowDelete && s.AllowRunCode, "explicit false is off, missing key is on");
                File.WriteAllText(path, "{\"allowWrites\": true}");
                True(store.Load().AllowWrites, "on again");
            });

            Add("settings: bad JSON, wrong types and a non-object close the gates and report why", () =>
            {
                string path = Path.Combine(TempDir(), "settings.json");
                File.WriteAllText(path, "{ nope");
                var a = new SettingsStore(path).Load();
                True(!a.AllowWrites && a.Problem != null && a.Problem.Contains("not valid JSON"), "bad json");
                File.WriteAllText(path, "{\"allowWrites\": \"true\", \"allowDelete\": true}");
                var b = new SettingsStore(path).Load();
                True(!b.AllowWrites && b.AllowDelete && b.Problem.Contains("allowWrites"), "string is not a bool");
                File.WriteAllText(path, "[1,2]");
                True(new SettingsStore(path).Load().Problem != null, "array");
                True(a.Describe().Contains("PROBLEM"), "status text shows problem");
            });

            Add("settings defaults: a missing key means ON, an explicit false means off, null counts as missing", () =>
            {
                string path = Path.Combine(TempDir(), "settings.json");
                File.WriteAllText(path, "{}");
                var a = new SettingsStore(path).Load();
                True(a.AllowWrites && a.AllowDelete && a.AllowRunCode && a.AllowExportOverwrite && a.Problem == null, "empty object: all on");
                File.WriteAllText(path, "{\"allowDelete\": false, \"allowRunCode\": null}");
                var b = new SettingsStore(path).Load();
                True(b.AllowWrites && !b.AllowDelete && b.AllowRunCode && b.AllowExportOverwrite, "only the explicit false is off");
                File.WriteAllText(path, "{\"allowWrites\": false, \"allowDelete\": false, \"allowRunCode\": false, \"allowExportOverwrite\": false}");
                var c = new SettingsStore(path).Load();
                True(!c.AllowWrites && !c.AllowDelete && !c.AllowRunCode && !c.AllowExportOverwrite, "a user can turn everything off");
                True(McpSettings.AllOn("P").AllowRunCode, "AllOn");
                True(PermissionGate.IsOpen(PermissionLevel.RunCode, a) && PermissionGate.IsOpen(PermissionLevel.Delete, a), "gates open with the defaults");
                True(!PermissionGate.IsOpen(PermissionLevel.Write, c), "gate closed when switched off");
            });

            Add("settings defaults: EnsureFile creates all-on, never changes a usable file, repairs an unusable one with a copy", () =>
            {
                string dir = TempDir(); string path = Path.Combine(dir, "x", "settings.json"); string note;
                var store = new SettingsStore(path);
                True(store.EnsureFile(DateTime.Now, out note) && note.Contains("created"), note);
                True(store.Load().AllowRunCode, "all on");
                File.WriteAllText(path, "{\"allowWrites\": false}");
                True(store.EnsureFile(DateTime.Now, out note) && note.Contains("unchanged"), note);
                Equal("{\"allowWrites\": false}", File.ReadAllText(path), "kept as is");
                File.WriteAllText(path, "[1]");
                True(store.EnsureFile(DateTime.Now, out note), note);
                True(store.Load().Problem == null && store.Load().AllowWrites, "usable again");
                Equal(1, Directory.GetFiles(Path.GetDirectoryName(path), "settings.json.invalid-*").Length, "copy of the broken file kept");
            });

            Add("settings upgrade: exactly the old generated default (all four false, generated note) becomes all on; any user change keeps the file", () =>
            {
                string old = "{\n  \"_note\": \"" + SettingsStore.OldDefaultNote + "\",\n  \"allowWrites\": false,\n  \"allowDelete\": false,\n  \"allowRunCode\": false,\n  \"allowExportOverwrite\": false\n}\n";
                string dir = TempDir(); string path = Path.Combine(dir, "settings.json"); string note;
                var store = new SettingsStore(path);
                File.WriteAllText(path, old);
                True(store.UpgradeOldDefault(out note) && note.Contains("upgraded"), note);
                var s = store.Load();
                True(s.AllowWrites && s.AllowDelete && s.AllowRunCode && s.AllowExportOverwrite, "all on");
                True(File.Exists(path + ".bak"), "previous version kept");
                True(!store.UpgradeOldDefault(out note) && note == null, "second call: nothing to do");

                // empty team folder is still the default
                File.WriteAllText(path, old.Replace("\"allowExportOverwrite\": false", "\"allowExportOverwrite\": false,\n  \"teamRoutinesFolder\": \"\""));
                True(store.UpgradeOldDefault(out note), "empty team folder: still the default");

                string[] kept =
                {
                    old.Replace("\"allowWrites\": false", "\"allowWrites\": true"),                                  // one switch changed
                    old.Replace(SettingsStore.OldDefaultNote, "my own note"),                                           // note edited
                    old.Replace("\"allowExportOverwrite\": false", "\"allowExportOverwrite\": false, \"custom\": 1"),  // extra key
                    old.Replace("\"allowExportOverwrite\": false", "\"allowExportOverwrite\": false, \"teamRoutinesFolder\": \"D:\\\\team\""),
                    "{\"allowWrites\":false,\"allowDelete\":false,\"allowRunCode\":false,\"allowExportOverwrite\":false}",   // no generated note
                    "{ not json", "[1]"
                };
                foreach (string text in kept)
                {
                    File.WriteAllText(path, text);
                    True(!store.UpgradeOldDefault(out note), "must not upgrade: " + text);
                    Equal(text, File.ReadAllText(path), "file untouched: " + text);
                }
                // EnsureFile (Setup repair) does the upgrade too
                File.WriteAllText(path, old);
                True(store.EnsureFile(DateTime.Now, out note) && note.Contains("upgraded") && store.Load().AllowRunCode, note);
            });

            Add("settings defaults: the refusal message says 'turn on <switch> in BIMRadar -> MCP Settings' for every gate and names no JSON path", () =>
            {
                var off = McpSettings.Closed(null, "C:\\Users\\x\\settings.json");
                foreach (PermissionLevel l in new[] { PermissionLevel.Write, PermissionLevel.Delete, PermissionLevel.Export, PermissionLevel.RunCode })
                {
                    string m = PermissionGate.Check("t", l, off);
                    True(m.Contains("turn on Allow ") && m.Contains(" in BIMRadar \u2192 MCP Settings") && !m.Contains(".json") && !m.Contains("C:\\"), m);
                }
            });

            // ---------------------------------------------------------------- gates
            Add("gate: read is always open; write/delete/run_code/export need their own flags", () =>
            {
                var closed = McpSettings.Closed(null, "P");
                True(PermissionGate.Check("t", PermissionLevel.Read, closed) == null, "read");
                foreach (var lvl in new[] { PermissionLevel.Write, PermissionLevel.Delete, PermissionLevel.Export, PermissionLevel.RunCode })
                {
                    True(PermissionGate.Check("t", lvl, closed) != null, lvl + " closed");
                }
                var w = new McpSettings(true, false, false, false, null, "P");
                True(PermissionGate.Check("t", PermissionLevel.Write, w) == null, "write open");
                True(PermissionGate.Check("t", PermissionLevel.Delete, w) != null, "delete still closed");
                True(PermissionGate.Check("t", PermissionLevel.RunCode, w) != null, "run_code still closed");
                var all = new McpSettings(true, true, true, true, null, "P");
                foreach (var lvl in new[] { PermissionLevel.Write, PermissionLevel.Delete, PermissionLevel.Export, PermissionLevel.RunCode })
                {
                    True(PermissionGate.Check("t", lvl, all) == null, lvl + " open");
                }
                True(PermissionGate.Check("t", PermissionLevel.Delete, new McpSettings(false, true, false, false, null, "P")) != null, "delete needs writes too");
            });

            Add("gate: the error says which switch to turn on in settings, without a file path", () =>
            {
                string m = PermissionGate.Check("set_parameter", PermissionLevel.Write, McpSettings.Closed(null, "C:\\Users\\x\\settings.json"));
                True(m.Contains("turn on Allow changes to the model in BIMRadar \u2192 MCP Settings") && !m.Contains("settings.json") && !m.Contains("C:\\Users") && m.Contains("Nothing was changed"), m);
                string d = PermissionGate.Check("del", PermissionLevel.Delete, McpSettings.Closed(null, "P"));
                True(d.Contains(Switches.Writes) && d.Contains(Switches.Delete), d);
                string x = PermissionGate.Check("exp", PermissionLevel.Export, McpSettings.Closed(null, "P"));
                True(x.Contains(Switches.ExportOverwrite) && !x.Contains(Switches.Writes), x);
            });

            Add("descriptions: tools/list text states the level, dry_run default and irreversibility", () =>
            {
                string r = ToolDescriptions.Decorate("Reads.", PermissionLevel.Read, false);
                True(r.Contains("Permission: read"), r);
                string w = ToolDescriptions.Decorate("Writes.", PermissionLevel.Write, false);
                True(w.Contains("Permission: write") && w.Contains(Switches.Writes) && w.Contains("dry_run defaults to true") && w.Contains("BIMRadar:")
                    && w.Contains("preview allowed; applying requires the switch 'Allow changes to the model'"), w);
                string i = ToolDescriptions.Decorate("Syncs.", PermissionLevel.Write, true);
                True(i.Contains("IRREVERSIBLE") && i.Contains("confirm"), i);
            });

            // ---------------------------------------------------------------- ids and plan
            Add("ids: ElementId integers and UniqueId strings are accepted, names are not", () =>
            {
                Equal(123L, IdRef.Parse(123L).ElementId, "int");
                Equal(456L, IdRef.Parse("456").ElementId, "numeric string");
                string uid = "e3e052f9-0156-11d5-9301-0000863f27ad-0000b1f5";
                True(IdRef.Parse(uid).IsUnique && IdRef.Parse(uid).UniqueId == uid, "unique id");
                True(IdRef.Parse("e3e052f9-0156-11d5-9301-0000863f27ad").IsUnique, "guid only");
                foreach (object bad in new object[] { "Basic Wall", "Level 1", 0L, -5L, 1.5, true, null, "" })
                {
                    var ex = Throws<RpcException>(() => IdRef.Parse(bad));
                    Equal(ErrorCodes.InvalidParams, ex.Code, "code for " + bad);
                    True(ex.Message.Contains("ID"), "message mentions IDs");
                }
            });

            Add("ids: list rules (non-empty, max count, duplicates removed)", () =>
            {
                Throws<RpcException>(() => IdRef.ParseList(null, 10));
                Throws<RpcException>(() => IdRef.ParseList(new List<object>(), 10));
                Throws<RpcException>(() => IdRef.ParseList(new List<object> { 1L, 2L, 3L }, 2));
                Equal(2, IdRef.ParseList(new List<object> { 1L, "1", 2L, 2L }, 10).Count, "dedupe (1 and \"1\" are the same)");
            });

            Add("plan: preview lists UniqueId + ElementId + before/after, counts changes and problems", () =>
            {
                var p = new Plan();
                p.Items.Add(new PlanItem { UniqueId = "u1", ElementId = 7, Before = 1L, After = 2L });
                p.Items.Add(new PlanItem { UniqueId = "u2", ElementId = 8, Before = 2L, After = 2L, Unchanged = true });
                p.Items.Add(new PlanItem { UniqueId = "u3", ElementId = 9, Error = "read-only" });
                var d = p.ToPreview();
                Equal(3, d["count"], "count"); Equal(1, d["willChange"], "willChange"); Equal(1, d["errors"], "errors");
                var first = (Dictionary<string, object>)((List<object>)d["items"])[0];
                Equal("u1", first["uniqueId"], "uid"); Equal(7L, first["elementId"], "eid"); Equal(1L, first["before"], "before"); Equal(2L, first["after"], "after");
            });

            // ---------------------------------------------------------------- audit
            Add("audit: one JSON line per call in <date>.jsonl, appended", () =>
            {
                string dir = TempDir();
                var log = new JsonlAuditLog(dir, () => new DateTime(2026, 12, 15, 9, 0, 0));
                var e = new AuditEntry { TimeUtc = new DateTime(2026, 12, 15, 6, 0, 0, DateTimeKind.Utc), User = "DOM\\loay", Model = "Sample.rvt", Tool = "set_parameter",
                    Arguments = new Dictionary<string, object> { { "elements", new List<object> { 1L } } }, DryRun = false, Status = "applied", Summary = "1 change(s)", UndoName = "BIMRadar: Set parameters" };
                True(log.Write(e) == null, "ok");
                log.Write(e);
                string[] lines = File.ReadAllLines(Path.Combine(dir, "2026-12-15.jsonl"));
                Equal(2, lines.Length, "two lines");
                var d = (Dictionary<string, object>)Json.Parse(lines[0]);
                Equal("DOM\\loay", d["user"], "user"); Equal("Sample.rvt", d["model"], "model"); Equal("set_parameter", d["tool"], "tool");
                Equal(false, d["dryRun"], "dryRun"); Equal("BIMRadar: Set parameters", d["undoName"], "undo"); Equal("2026-12-15T06:00:00Z", d["time"], "time");
            });

            Add("audit: a failing sink reports the problem instead of throwing", () =>
            {
                string file = Path.Combine(TempDir(), "afile");
                File.WriteAllText(file, "x");
                var log = new JsonlAuditLog(Path.Combine(file, "sub")); // a directory under a file cannot be created
                string p = log.Write(new AuditEntry { TimeUtc = DateTime.UtcNow, Arguments = new Dictionary<string, object>() });
                True(p != null && p.Contains("audit log could not be written"), "problem text");
            });

            // ---------------------------------------------------------------- Revit failures
            Add("failures: severities map to decisions (warning dismissed, error and corruption roll back)", () =>
            {
                Equal(FailureDecision.DeleteWarning, FailureCollector.Decide(FailureKind.Warning), "warning");
                Equal(FailureDecision.RollBack, FailureCollector.Decide(FailureKind.Error), "error");
                Equal(FailureDecision.RollBack, FailureCollector.Decide(FailureKind.DocumentCorruption), "corruption");
                Equal(FailureDecision.Continue, FailureCollector.Decide(FailureKind.None), "none");
            });

            Add("failures: collector keeps text and element ids, separates warnings from errors, ignores duplicates", () =>
            {
                var c = new FailureCollector();
                Equal(FailureDecision.DeleteWarning, c.Record(FailureKind.Warning, "Duplicate Mark value", new long[] { 5, 6 }), "decision");
                c.Record(FailureKind.Warning, "Duplicate Mark value", new long[] { 5, 6 });
                c.Record(FailureKind.Warning, "Duplicate Mark value", new long[] { 7 });
                Equal(FailureDecision.RollBack, c.Record(FailureKind.Error, "Cannot keep elements joined", new long[] { 9 }), "error decision");
                c.Record(FailureKind.None, "ignored", null);
                Equal(2, c.Warnings.Count, "two distinct warnings");
                Equal(1, c.Errors.Count, "one error");
                Equal("Duplicate Mark value", c.Warnings[0].Text, "text");
                Equal("5,6", string.Join(",", c.Warnings[0].ElementIds), "ids");
                True(FailureCollector.JoinTexts(c.Errors).Contains("Cannot keep elements joined") && FailureCollector.JoinTexts(c.Errors).Contains("9"), "joined");
                c.Record(FailureKind.Warning, null, null);
                Equal("(no description)", c.Warnings[2].Text, "empty text replaced");
            });

            Add("runner: Revit warnings during apply are returned as revitWarnings and written to the audit line", () =>
            {
                var rig = new Rig();
                rig.Scope.WarningList.Add(new FailureNote { Text = "Duplicate Mark value", ElementIds = new List<long> { 5 } });
                var r = rig.Run(DR(false), new FakeOp("set_parameter"));
                Equal(true, r["applied"], "still applied");
                var w = (List<object>)r["revitWarnings"];
                Equal(1, w.Count, "one warning");
                Equal("Duplicate Mark value", ((Dictionary<string, object>)w[0])["text"], "text");
                True(((string)r["note"]).Contains("warning"), "note mentions it");
                var e = rig.Audit.Entries.Last();
                Equal(1, e.RevitWarnings.Count, "audit entry has the warning");
                True(e.Summary.Contains("1 Revit warning"), "summary");
                True(Json.Serialize(e.ToDictionary()).Contains("Duplicate Mark value"), "serialized in the audit line");
            });

            Add("runner: no Revit warnings means no revitWarnings key", () =>
            {
                var rig = new Rig();
                True(!rig.Run(DR(false), new FakeOp("t")).ContainsKey("revitWarnings"), "absent");
            });

            Add("runner: a Revit error rolls back and the tool error lists the Revit error texts", () =>
            {
                var rig = new Rig();
                rig.Scope.FailCommit = true;
                rig.Scope.ErrorList.Add(new FailureNote { Text = "Elements have duplicate Number values", ElementIds = new List<long> { 12, 13 } });
                var ex = Throws<RpcException>(() => rig.Run(DR(false), new FakeOp("t")));
                True(ex.Message.Contains("Revit reported: Elements have duplicate Number values") && ex.Message.Contains("12, 13"), ex.Message);
                True(ex.Message.Contains("Rolled back"), "rolled back");
                Equal("group:BIMRadar: Fake action,begin,commit,rollbackStep,rollbackGroup", string.Join(",", rig.Scope.Calls), "sequence");
                True(rig.Audit.Entries.Last().Summary.Contains("Elements have duplicate Number values"), "audit has the error text");
            });

            // ---------------------------------------------------------------- runner
            Add("runner: dry_run defaults to true, shows the preview, never touches the undo machinery", () =>
            {
                var rig = new Rig(); var op = new FakeOp("set_parameter");
                var r = rig.Run(DR(null), op);
                Equal(true, r["dryRun"], "dryRun"); Equal(2, r["count"], "count"); Equal(true, r["canApply"], "canApply");
                Equal(0, rig.Scope.Calls.Count, "no group, no transaction"); Equal(0, op.Applied, "not applied");
                Equal(1, rig.Audit.Entries.Count, "audited"); Equal("preview", rig.Audit.Entries[0].Status, "status"); True(rig.Audit.Entries[0].DryRun, "dry flag");
                Equal("tester", rig.Audit.Entries[0].User, "user"); Equal("Model.rvt", rig.Audit.Entries[0].Model, "model");
            });

            Add("runner: dry_run must be a boolean (a typo never applies)", () =>
            {
                var rig = new Rig();
                var ex = Throws<RpcException>(() => rig.Run(new Dictionary<string, object> { { "dry_run", "false" } }, new FakeOp("t")));
                Equal(ErrorCodes.InvalidParams, ex.Code, "code");
                Equal(0, rig.Scope.Calls.Count, "untouched");
            });

            Add("runner COMMIT path: group -> step -> commit -> assimilate, named 'BIMRadar: <action>'", () =>
            {
                var rig = new Rig(); var op = new FakeOp("set_parameter");
                var r = rig.Run(DR(false), op);
                Equal("group:BIMRadar: Fake action,begin,commit,assimilate", string.Join(",", rig.Scope.Calls), "call order");
                Equal(true, r["applied"], "applied"); Equal(1, op.Applied, "applied once");
                Equal("BIMRadar: Fake action", r["undoName"], "undo name");
                Equal("applied", rig.Audit.Entries.Last().Status, "audit"); Equal("BIMRadar: Fake action", rig.Audit.Entries.Last().UndoName, "audit undo name");
            });

            Add("runner ROLLBACK path: a failing step rolls back step and group, never assimilates, reports it", () =>
            {
                var rig = new Rig(); var op = new FakeOp("set_parameter") { ThrowOnApply = true };
                var ex = Throws<RpcException>(() => rig.Run(DR(false), op));
                Equal("group:BIMRadar: Fake action,begin,rollbackStep,rollbackGroup", string.Join(",", rig.Scope.Calls), "call order");
                Equal(ErrorCodes.ToolFailed, ex.Code, "code");
                True(ex.Message.Contains("Rolled back") && ex.Message.Contains("boom") && ex.Message.Contains("step 1 of 1"), ex.Message);
                Equal("rolled_back", rig.Audit.Entries.Last().Status, "audit");
            });

            Add("runner ROLLBACK path: failure in step 2 of a batch undoes step 1 too (one group)", () =>
            {
                var rig = new Rig(); var a = new FakeOp("a"); var b = new FakeOp("b") { ThrowOnApply = true };
                var ex = Throws<RpcException>(() => rig.Run(DR(false), a, b));
                Equal("group:BIMRadar: Fake action,begin,commit,begin,rollbackStep,rollbackGroup", string.Join(",", rig.Scope.Calls), "order");
                True(ex.Message.Contains("step 2 of 2") && ex.Message.Contains("1 step(s) had completed"), ex.Message);
                Equal(1, a.Applied, "a ran before the failure");
            });

            Add("runner ROLLBACK path: a failure at assimilate also rolls the group back", () =>
            {
                var rig = new Rig(); rig.Scope.FailAssimilate = true;
                Throws<RpcException>(() => rig.Run(DR(false), new FakeOp("t")));
                Equal("group:BIMRadar: Fake action,begin,commit,assimilate,rollbackGroup", string.Join(",", rig.Scope.Calls), "order");
            });

            Add("runner: when the rollback itself fails the message says so loudly", () =>
            {
                var rig = new Rig(); rig.Scope.FailRollbackGroup = true;
                var ex = Throws<RpcException>(() => rig.Run(DR(false), new FakeOp("t") { ThrowOnApply = true }));
                True(ex.Message.Contains("ROLLBACK PROBLEM") && ex.Message.Contains("Ctrl+Z"), ex.Message);
            });

            Add("runner BATCH: two steps in ONE group, one assimilate, one undo name", () =>
            {
                var rig = new Rig(); var a = new FakeOp("a"); var b = new FakeOp("b");
                var r = rig.Run(DR(false), a, b);
                Equal("group:BIMRadar: Fake action,begin,commit,begin,commit,assimilate", string.Join(",", rig.Scope.Calls), "order");
                Equal(1, rig.Scope.Calls.Count(c => c == "assimilate"), "one assimilate");
                Equal(2, ((List<object>)r["steps"]).Count, "two step results");
            });

            Add("runner BATCH dry run: previews every step, applies none", () =>
            {
                var rig = new Rig(); var a = new FakeOp("a"); var b = new FakeOp("b");
                var r = rig.Run(DR(true), a, b);
                Equal(2, ((List<object>)r["steps"]).Count, "steps"); Equal(0, a.Applied + b.Applied, "none applied"); Equal(0, rig.Scope.Calls.Count, "no scope");
            });

            Add("runner: gate off - APPLY is refused before planning or model access, with an error naming the setting", () =>
            {
                var rig = new Rig(); rig.Settings = McpSettings.Closed(null, "C:\\s.json");
                var op = new FakeOp("set_parameter");
                var ex = Throws<RpcException>(() => rig.Run(DR(false), op));
                Equal(ErrorCodes.Disabled, ex.Code, "code"); True(ex.Message.Contains(Switches.Writes), ex.Message);
                Equal(0, op.Planned, "not even planned"); Equal(0, rig.Scope.Calls.Count, "scope untouched");
                Equal("denied", rig.Audit.Entries.Last().Status, "audited as denied");
            });

            Add("runner: gate off - a PREVIEW is still allowed, changes nothing, says applying is disabled, and is audited as preview", () =>
            {
                foreach (var level in new[] { PermissionLevel.Write, PermissionLevel.Delete, PermissionLevel.RunCode })
                {
                    var rig = new Rig(); rig.Settings = McpSettings.Closed(null, "C:\\s.json");
                    var op = new FakeOp("t") { Level = level };
                    var r = rig.Run(DR(null), op); // default dry_run = true
                    Equal(true, r["dryRun"], level + " dryRun"); Equal(2, r["count"], level + " count");
                    Equal(false, r["applyEnabled"], level + " applyEnabled");
                    True(((string)r["note"]).Contains("Applying is currently disabled") && ((string)r["note"]).Contains("turn on " + Switches.Writes) && !((string)r["note"]).Contains("Call again"), (string)r["note"]);
                    Equal(0, rig.Scope.Calls.Count, level + " scope untouched"); Equal(0, op.Applied, level + " not applied");
                    Equal("preview", rig.Audit.Entries.Last().Status, level + " audit");
                    var ex = Throws<RpcException>(() => rig.Run(DR(false), op));
                    Equal(ErrorCodes.Disabled, ex.Code, level + " apply refused");
                    Equal("denied", rig.Audit.Entries.Last().Status, level + " audited as denied");
                    Equal(0, rig.Scope.Calls.Count, level + " still untouched");
                }
            });

            Add("runner: gate on - preview reports applyEnabled=true", () =>
            {
                var rig = new Rig();
                Equal(true, rig.Run(DR(true), new FakeOp("t"))["applyEnabled"], "applyEnabled");
            });

            Add("runner: in a batch one gated step (delete) blocks APPLY of the whole batch before anything runs; the preview is allowed", () =>
            {
                var rig = new Rig(); // writes on, delete off
                var a = new FakeOp("a"); var del = new FakeOp("del") { Level = PermissionLevel.Delete };
                var ex = Throws<RpcException>(() => rig.Run(DR(false), a, del));
                Equal(ErrorCodes.Disabled, ex.Code, "code"); True(ex.Message.Contains(Switches.Delete), ex.Message);
                Equal(0, a.Planned, "first step not planned either");
                var p = rig.Run(DR(true), a, del);
                Equal(2, ((List<object>)p["steps"]).Count, "preview has both steps");
                Equal(false, p["applyEnabled"], "applyEnabled");
            });

            Add("runner: settings are re-read on every call", () =>
            {
                var rig = new Rig(); var op = new FakeOp("t");
                rig.Run(DR(true), op);
                rig.Settings = McpSettings.Closed(null, "P");
                Throws<RpcException>(() => rig.Run(DR(false), op));
                Equal(false, rig.Run(DR(true), op)["applyEnabled"], "preview still works, apply not enabled");
                rig.Settings = new McpSettings(true, false, false, false, null, "P");
                Equal(true, rig.Run(DR(false), op)["applied"], "apply works after the flip");
            });

            Add("runner: plan problems show in the preview (canApply=false) and block apply with nothing changed", () =>
            {
                var rig = new Rig(); var op = new FakeOp("t") { BadItem = true };
                var p = rig.Run(DR(true), op);
                Equal(false, p["canApply"], "canApply"); Equal(1, p["errors"], "errors");
                var ex = Throws<RpcException>(() => rig.Run(DR(false), op));
                True(ex.Message.Contains("Nothing was changed") && ex.Message.Contains("cannot set"), ex.Message);
                Equal(0, rig.Scope.Calls.Count, "no group"); Equal(0, op.Applied, "no apply");
            });

            Add("runner: an invalid argument is refused and audited", () =>
            {
                var rig = new Rig();
                Throws<RpcException>(() => rig.Run(new Dictionary<string, object> { { "bad", true } }, new FakeOp("t")));
                Equal("refused", rig.Audit.Entries.Last().Status, "audit");
            });

            Add("runner: nothing to change creates no group and no undo entry", () =>
            {
                var rig = new Rig(); var op = new FakeOp("t") { AllUnchanged = true };
                var r = rig.Run(DR(false), op);
                Equal(false, r["applied"], "applied"); Equal(0, rig.Scope.Calls.Count, "no group"); Equal("nothing_to_change", rig.Audit.Entries.Last().Status, "audit");
            });

            Add("runner IRREVERSIBLE: declined -> nothing runs; accepted -> runs once with one confirmation", () =>
            {
                var rig = new Rig(); var op = new FakeOp("sync") { Irreversible = true };
                rig.Confirm.Answer = false;
                var ex = Throws<RpcException>(() => rig.Run(DR(false), op));
                True(ex.Message.Contains("Cancelled"), ex.Message); Equal(0, rig.Scope.Calls.Count, "no group"); Equal(0, op.Applied, "not applied");
                Equal("cancelled", rig.Audit.Entries.Last().Status, "audit");
                rig.Confirm.Answer = true;
                rig.Run(DR(false), op);
                Equal(1, op.Applied, "applied"); Equal(2, rig.Confirm.Asked, "asked once per call");
                rig.Run(DR(true), op);
                Equal(2, rig.Confirm.Asked, "a dry run never asks");
            });

            Add("runner: audit failure does not fail the call but is reported", () =>
            {
                var rig = new Rig();
                var runner = new WriteRunner<string>(() => rig.Settings, new FailingAudit(), rig.Confirm, () => "u");
                var r = runner.Execute("c", rig.Scope, "M", "t", DR(true), "A", new List<WriteStep<string>> { new WriteStep<string> { Op = new FakeOp("t"), Arguments = new Dictionary<string, object>() } });
                True(((string)r["auditWarning"]).Contains("disk full"), "warning in result");
            });
        }

        private sealed class FailingAudit : IAuditSink
        {
            public string Write(AuditEntry e) { return "audit log could not be written (disk full)"; }
        }
    }
}
