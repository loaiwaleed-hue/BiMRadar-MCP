using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.CodeEngine;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;
using BIMRadar.Mcp.Shared.Workflows;

namespace BIMRadar.Mcp.Revit.Tools
{
    /// <summary>
    /// run_code: compiles and runs C# inside Revit through the shared code engine (CodeEngine/ScriptEngine).
    /// Three ways to run, chosen by two flags:
    ///  - modifies_model=false (default): the script runs inside a transaction group that is ALWAYS rolled back.
    ///  - dry_run=true (default): same, and the result lists what the script would have added, changed and deleted.
    ///  - modifies_model=true and dry_run=false: applied through the WriteRunner as ONE undo step "BIMRadar: Run code".
    /// Every run needs allowRunCode, because even a preview executes the code; applying also needs allowWrites.
    /// </summary>
    internal sealed class RunCode : ITool
    {
        private static readonly string[] Allowed = { "source", "modifies_model", "dry_run", "parameters", "acknowledge_risks", "transaction" };

        public string Name { get { return "run_code"; } }
        public bool ReadOnly { get { return false; } }
        public PermissionLevel Level { get { return PermissionLevel.RunCode; } }
        public bool Irreversible { get { return false; } }

        public string Description
        {
            get
            {
                return "Compiles and runs C# code inside the open Revit session, for anything the fixed tools do not cover. "
                     + "SAFETY: the code runs with the user's full rights inside Revit (files, network, the Revit process); this tool is NOT a sandbox. "
                     + "A best-effort scan refuses obvious calls (Process.Start, File.Delete outside the temp folder, network, registry, native code, loading assemblies) unless acknowledge_risks=true; it can be bypassed, so only run code you have read. "
                     + "Every call needs the switch '" + Switches.RunCode + "' in " + Switches.Where + " (even a preview, because a preview executes the code); applying model changes also needs '" + Switches.Writes + "'. Every call is audited with the source hash and the first 200 characters. "
                     + "SCRIPT SHAPE: 'source' is the BODY of a method that returns object: write statements, optionally 'return <value>;'. Available names: doc (Document), uidoc (UIDocument), uiapp (UIApplication), app (Revit Application), "
                     + "parameters (IDictionary<string, object> from the 'parameters' argument), Param<T>(\"name\", fallback), Id(long) (ElementId on every Revit year), Output.WriteLine(...) and Output.Json(value). "
                     + "Usings in place: System, System.Collections.Generic, System.Linq, System.Text, Autodesk.Revit.DB, Autodesk.Revit.UI; extra 'using X;' lines at the very top are allowed. Use local functions for helpers; async/await is not supported. "
                     + "The returned value is converted to JSON (numbers, text, lists, dictionaries, anonymous objects; ElementId, Element and XYZ are converted; at most about 100000 characters). Revit lengths are in feet. "
                     + "TRANSACTIONS: the engine opens the transaction; the script must NOT start its own Transaction or TransactionGroup (SubTransaction is fine). "
                     + "MODES: modifies_model=false (default) runs inside a transaction group that is always rolled back, so a script that tries to write leaves no change and the result says its changes were discarded. "
                     + "dry_run=true (default) runs the code, rolls everything back and returns the output plus a summary of added, modified and deleted elements. "
                     + "Only modifies_model=true together with dry_run=false applies the changes, as ONE undo step 'BIMRadar: Run code' (one Ctrl+Z); a script error rolls everything back. "
                     + "NO TRANSACTION: in the modes above a transaction is open, and calls that Revit only allows outside one (Document.Export to NWC, for example) do nothing or fail; prefer the export_* tools. "
                     + "transaction='none' (only with modifies_model=false) runs the script with no transaction and no group: any model change throws, the script may not use Transaction or TransactionGroup, there is no preview (dry_run must be omitted or false) "
                     + "and whatever the script does outside the model (files written) is real. Saving, synchronizing or reloading in this mode needs acknowledge_risks=true and cannot be undone. "
                     + "ERRORS: compile errors come back with line and column of YOUR source; run-time exceptions with the line in your source. "
                     + "TIME LIMIT: the call runs on Revit's thread under the 30 s request limit, and the first compile after starting Revit takes a few seconds (later calls use the cache, keyed by the source hash); keep scripts short and bounded, and process large models in several calls. "
                     + "Example: {\"source\":\"var n = new FilteredElementCollector(doc).OfClass(typeof(Wall)).GetElementCount();\\nOutput.WriteLine(\\\"walls: \\\" + n);\\nreturn n;\"}.";
            }
        }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var props = new Dictionary<string, object>();
                props["source"] = Schema.Str("C# statements: the body of a method returning object. See the tool description for the available names. Line numbers in errors refer to this text.");
                props["modifies_model"] = Schema.Bool("Declare true only when the script is meant to change the model. false (default): the script always runs inside a transaction group that is rolled back, so nothing it writes stays.", false);
                props["dry_run"] = Schema.Bool("true (default): run the code, roll everything back and report what it would have changed. false: with modifies_model=true, apply as one undo step.", true);
                props["parameters"] = new Dictionary<string, object>
                {
                    { "type", "object" },
                    { "description", "Values the script reads through 'parameters' or Param<T>(name, fallback): strings, numbers, booleans, lists, objects." }
                };
                props["acknowledge_risks"] = Schema.Bool("Set true only after the user has seen the refusal listing risky calls (Process.Start, File.Delete, network ...) and agreed.", false);
                props["transaction"] = new Dictionary<string, object>
                {
                    { "type", "string" }, { "enum", new List<object> { "auto", "none" } }, { "default", "auto" },
                    { "description", "auto (default): the engine opens the transaction. none: no transaction and no group, for calls Revit only allows outside one; needs modifies_model=false; model changes throw." }
                };
                return new Dictionary<string, object>
                {
                    { "type", "object" },
                    { "properties", props },
                    { "required", new List<object> { "source" } },
                    { "additionalProperties", false }
                };
            }
        }

        // ------------------------------------------------------------------ request

        /// <summary>
        /// One run of a script. run_code fills it from the tool arguments; the routine runner (T9) fills it from a saved routine, with its own tool name,
        /// undo text and audit details, and shares everything else (gate, danger scan, compile, rolled-back runs, apply as one undo step).
        /// </summary>
        internal sealed class RunRequest
        {
            internal string Source;
            internal bool Modifies;
            internal bool DryRun;
            internal Dictionary<string, object> Parameters;
            internal bool Acknowledge;
            /// <summary>transaction='none': run with no transaction and no group (never with Modifies).</summary>
            internal bool NoTransaction;

            /// <summary>Name used in messages, results and the audit log.</summary>
            internal string ToolName = "run_code";
            /// <summary>Text after "BIMRadar: " in Revit's Undo list.</summary>
            internal string UndoAction = "Run code";
            /// <summary>Extra audit fields (routine id, store ...), merged into the audit arguments.</summary>
            internal Dictionary<string, object> AuditExtra;
            /// <summary>Sentence for a preview of a model-changing script that can be applied; null = the run_code wording.</summary>
            internal string ApplyAdvice;
            /// <summary>Sentence for a preview of a script declared read-only; null = the run_code wording.</summary>
            internal string ReadOnlyAdvice;
            /// <summary>
            /// True only for a person using the ribbon (T10): the allowRunCode and allowWrites gates, which limit what an AI may do, are not checked.
            /// Nothing else is skipped: the danger scan, the compile, the single undo step and the audit log all run, and the audit line says source=ribbon.
            /// </summary>
            internal bool SkipSettingsGates;
        }

        private static RunRequest Parse(Dictionary<string, object> args)
        {
            Arg.Only(args, Allowed);
            var r = new RunRequest();
            object src = Arg.Get(args, "source");
            r.Source = src as string;
            if (r.Source == null || r.Source.Trim().Length == 0)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'source' is required: the C# statements to run (the body of a method).");
            }
            if (r.Source.Length > ScriptEngine.MaxSourceChars)
            {
                throw new RpcException(ErrorCodes.InvalidParams, "'source' is " + r.Source.Length + " characters; the limit is " + ScriptEngine.MaxSourceChars + ".");
            }
            r.Modifies = Arg.Flag(args, "modifies_model", false);
            r.DryRun = WriteRunner<UIApplication>.ParseDryRun(args);
            r.Acknowledge = Arg.Flag(args, "acknowledge_risks", false);
            object mode = Arg.Get(args, "transaction");
            if (mode != null)
            {
                string m = mode as string;
                if (m != "auto" && m != "none") { throw new RpcException(ErrorCodes.InvalidParams, "'transaction' must be \"auto\" or \"none\"."); }
                r.NoTransaction = m == "none";
            }
            if (r.NoTransaction)
            {
                if (r.Modifies)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "transaction='none' is only allowed with modifies_model=false: with no transaction open the model cannot be changed. Use transaction='auto' to change the model.");
                }
                if (Arg.Get(args, "dry_run") != null && r.DryRun)
                {
                    throw new RpcException(ErrorCodes.InvalidParams, "transaction='none' cannot be previewed (there is nothing to roll back, and files the script writes are real). Omit dry_run or set it to false.");
                }
                r.DryRun = false;
            }
            object p = Arg.Get(args, "parameters");
            if (p != null)
            {
                r.Parameters = p as Dictionary<string, object>;
                if (r.Parameters == null) { throw new RpcException(ErrorCodes.InvalidParams, "'parameters' must be an object (name to value)."); }
            }
            return r;
        }

        /// <summary>What the audit log keeps: the hash and the first 200 characters, never the whole source.</summary>
        private static Dictionary<string, object> AuditArguments(RunRequest r, string hash)
        {
            string head = r.Source.Length <= 200 ? r.Source : r.Source.Substring(0, 200);
            var names = new List<object>();
            if (r.Parameters != null) { foreach (string k in r.Parameters.Keys) { names.Add(k); } }
            var d = new Dictionary<string, object>();
            d["source_sha256"] = hash;
            d["source_chars"] = r.Source.Length;
            d["source_head"] = head;
            d["modifies_model"] = r.Modifies;
            d["dry_run"] = r.DryRun;
            d["parameter_names"] = names;
            d["acknowledge_risks"] = r.Acknowledge;
            if (r.NoTransaction) { d["transaction"] = "none"; }
            if (r.AuditExtra != null) { foreach (KeyValuePair<string, object> kv in r.AuditExtra) { d[kv.Key] = kv.Value; } }
            return d;
        }

        // ------------------------------------------------------------------ run

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            return Execute(app, Parse(arguments));
        }

        /// <summary>The whole run: gate, danger scan, compile, then a rolled-back run or an apply. Shared by run_code and run_routine.</summary>
        internal static Dictionary<string, object> Execute(UIApplication app, RunRequest req)
        {
            string tool = req.ToolName;
            UIDocument uidoc = app.ActiveUIDocument;
            if (uidoc == null)
            {
                throw new ToolException(ErrorCodes.NoDocument, "No document is open in Revit. Open a project and try again.");
            }
            Document doc = uidoc.Document;
            string hash = CodeCacheKey.SourceHash(req.Source);
            Dictionary<string, object> audit = AuditArguments(req, hash);

            // 1. gate: any execution needs allowRunCode (a preview executes the code too)
            McpSettings settings = SafetyService.Settings();
            if (!req.SkipSettingsGates && !settings.AllowRunCode)
            {
                string text = "'" + tool + "' is disabled. Nothing was run and nothing was changed. " + tool + " executes C# with the user's full rights, so even dry_run (a preview) is refused until you " + Switches.TurnOn("allowRunCode")
                    + " (applying changes also needs '" + Switches.Writes + "'). Changes apply on the next call, no Revit restart needed."
                    + (settings.Problem != null ? " Note: " + settings.Problem + "." : "");
                SafetyService.Audit(doc.Title, tool, audit, req.DryRun, "denied", text, null);
                throw new RpcException(ErrorCodes.Disabled, text);
            }

            // 2. best-effort scan for calls that reach outside Revit (not a sandbox)
            IList<DangerFinding> findings = DangerScan.Scan(req.Source);
            if (req.NoTransaction)
            {
                int line = DangerScan.OwnTransactionLine(req.Source);
                if (line > 0)
                {
                    string text = "Not run. transaction='none' does not allow Transaction, TransactionGroup or LoadFamily in the script (line " + line + "): it could change the model for good although modifies_model=false. Nothing was run and nothing was changed.";
                    SafetyService.Audit(doc.Title, tool, audit, req.DryRun, "refused", "own transaction in a no-transaction run", null);
                    throw new RpcException(ErrorCodes.ToolFailed, text);
                }
                foreach (DangerFinding f in DangerScan.ScanNoTransaction(req.Source)) { findings.Add(f); }
            }
            if (findings.Count > 0 && !req.Acknowledge)
            {
                string text = "Not run. The script does things that reach outside Revit or that BIMRadar cannot undo:\n" + DangerScan.Describe(findings)
                    + "\nThis check is best-effort and is not a sandbox. Show these lines to the user; only if they agree, call again with acknowledge_risks=true. Nothing was run and nothing was changed.";
                SafetyService.Audit(doc.Title, tool, audit, req.DryRun, "refused", "risky API calls: " + string.Join(", ", RuleIds(findings)), null);
                throw new RpcException(ErrorCodes.ToolFailed, text);
            }

            // 3. compile (cached by the source hash)
            CompileResult compiled;
            try { compiled = ScriptEngine.Compile(req.Source); }
            catch (InvalidOperationException ex)
            {
                SafetyService.Audit(doc.Title, tool, audit, req.DryRun, "refused", "compiler unavailable: " + ex.Message, null);
                throw new RpcException(ErrorCodes.ToolFailed, ex.Message);
            }
            if (!compiled.Success)
            {
                SafetyService.Audit(doc.Title, tool, audit, req.DryRun, "refused", "compile failed: " + compiled.Errors.Count + " error(s)", null);
                return CompileFailure(compiled, tool);
            }

            if (req.NoTransaction) { return RunWithoutTransaction(app, doc, req, compiled, audit, findings); }
            Dictionary<string, object> result = req.Modifies && !req.DryRun
                ? Apply(app, doc, req, compiled, audit, findings)
                : RunDiscarded(app, doc, req, compiled, audit, findings, settings);
            return result;
        }

        // ------------------------------------------------------------------ one step of a workflow (T12)

        /// <summary>
        /// Runs one routine inside a TransactionGroup that the workflow runner has already opened: a Transaction only, no
        /// group of its own, so the whole workflow is one undo step. keepChanges=true commits a model-changing script into
        /// the outer group (which a test run rolls back at the end); anything else is rolled back at once. The gate, the
        /// danger scan and the compile are those of <see cref="Execute"/>. Result: ok, value, output, changes, committed,
        /// error {type, message, line, lineText}, commitProblem.
        /// </summary>
        internal static Dictionary<string, object> RunInGroup(UIApplication app, RunRequest req, bool keepChanges)
        {
            UIDocument uidoc = app.ActiveUIDocument;
            if (uidoc == null) { throw new ToolException(ErrorCodes.NoDocument, "No document is open in Revit."); }
            Document doc = uidoc.Document;
            Dictionary<string, object> audit = AuditArguments(req, CodeCacheKey.SourceHash(req.Source));
            bool keep = keepChanges && req.Modifies;

            McpSettings settings = SafetyService.Settings();
            // A preview of a workflow commits into the outer group and rolls that back, so it keeps nothing.
            string off = WorkflowGates.MissingSwitch(settings, req.SkipSettingsGates, keep, req.DryRun);
            if (off != null)
            {
                string text = "Running this is disabled. " + Switches.TurnOn(off) + ".";
                SafetyService.Audit(doc.Title, req.ToolName, audit, req.DryRun, "denied", text, null);
                throw new RpcException(ErrorCodes.Disabled, text);
            }
            IList<DangerFinding> findings = DangerScan.Scan(req.Source);
            if (findings.Count > 0 && !req.Acknowledge)
            {
                string text = "Not run. The code does things that reach outside Revit or that BIMRadar cannot undo:\n" + DangerScan.Describe(findings);
                SafetyService.Audit(doc.Title, req.ToolName, audit, req.DryRun, "refused", "risky API calls: " + string.Join(", ", RuleIds(findings)), null);
                throw new RpcException(ErrorCodes.ToolFailed, text);
            }
            CompileResult compiled = ScriptEngine.Compile(req.Source);
            if (!compiled.Success)
            {
                SafetyService.Audit(doc.Title, req.ToolName, audit, req.DryRun, "refused", "compile failed: " + compiled.Errors.Count + " error(s)", null);
                return CompileFailure(compiled, req.ToolName);
            }

            var d = new Dictionary<string, object>();
            RunResult run = null;
            string commitProblem = null;
            bool committed = false;
            TrackingUndoScope scope = null;
            if (doc.IsReadOnly)
            {
                if (keep) { throw new RpcException(ErrorCodes.ToolFailed, "The document is read-only, so it cannot be changed."); }
                run = ScriptEngine.Run(compiled.Script, app, req.Parameters);
            }
            else
            {
                scope = new TrackingUndoScope(doc);
                bool stepOpen = false;
                try
                {
                    scope.BeginStep(WriteRunner<UIApplication>.UndoPrefix + req.UndoAction);
                    stepOpen = true;
                    run = ScriptEngine.Run(compiled.Script, app, req.Parameters);
                    if (run.Success && keep)
                    {
                        stepOpen = false;
                        scope.CommitStep();
                        committed = true;
                    }
                }
                catch (Exception ex)
                {
                    commitProblem = ex.Message;
                    if (scope.Errors.Count > 0) { commitProblem += " Revit reported: " + FailureCollector.JoinTexts(scope.Errors) + "."; }
                }
                finally
                {
                    // A rollback that fails is reported by the outer group's rollback, which the failure below triggers.
                    try { if (stepOpen) { scope.RollbackStep(); } }
                    catch (Exception ex) { commitProblem = "Rolling the step back failed: " + ex.Message; }
                }
            }

            bool ok = run != null && run.Success && commitProblem == null;
            d["tool"] = req.ToolName;
            d["ok"] = ok;
            d["committed"] = committed;
            if (run != null)
            {
                foreach (KeyValuePair<string, object> kv in RunFields(run)) { d[kv.Key] = kv.Value; }
                if (!run.Success) { d["error"] = run.ErrorDictionary(); }
            }
            if (scope != null)
            {
                d["changes"] = scope.Changes.ToResult();
                if (scope.Warnings.Count > 0) { d["revitWarnings"] = FailureCollector.ToObjects(scope.Warnings); }
            }
            if (commitProblem != null) { d["commitProblem"] = commitProblem; }
            string summary = (ok ? "ok" : "failed") + (scope != null ? ", " + scope.Changes.Total + " change(s)" : "");
            SafetyService.Audit(doc.Title, req.ToolName, audit, req.DryRun, ok ? "workflow_step" : "run_failed", summary, null);
            return d;
        }

        private static List<string> RuleIds(IList<DangerFinding> findings)
        {
            var ids = new List<string>();
            foreach (DangerFinding f in findings) { if (!ids.Contains(f.Rule)) { ids.Add(f.Rule); } }
            return ids;
        }

        // ------------------------------------------------------------------ apply: through the WriteRunner, one undo step

        private sealed class RunCodeOp : IWriteOp<UIApplication>
        {
            private readonly CompiledScript _script;
            private readonly Dictionary<string, object> _parameters;
            private readonly IList<DangerFinding> _findings;

            private readonly string _tool;
            private readonly string _undoAction;
            private readonly bool _skipGates;

            internal RunCodeOp(string tool, string undoAction, CompiledScript script, Dictionary<string, object> parameters, IList<DangerFinding> findings, bool skipGates)
            {
                _skipGates = skipGates;
                _tool = tool;
                _undoAction = undoAction;
                _script = script;
                _parameters = parameters;
                _findings = findings;
            }

            public string Name { get { return _tool; } }
            // A ribbon run is a person's own action: the write runner's gate is told this step needs no permission (Read always passes). Every other rule of the runner still applies.
            public PermissionLevel Level { get { return _skipGates ? PermissionLevel.Read : PermissionLevel.RunCode; } }
            public bool Irreversible { get { return false; } }
            public string ActionTitle { get { return _undoAction; } }

            public Plan BuildPlan(UIApplication app, Dictionary<string, object> arguments)
            {
                // The exact changes are only known after the script has run; the plan just states what will happen.
                var plan = new Plan();
                plan.Items.Add(new PlanItem
                {
                    UniqueId = _script.SourceHash,
                    Label = _tool + " script " + _script.SourceHash.Substring(0, 12),
                    Before = "model as it is now",
                    After = "model after the script ran (see 'changes' in the result)"
                });
                foreach (DangerFinding f in _findings) { plan.Warnings.Add("Risk acknowledged: " + f); }
                plan.State = _script;
                return plan;
            }

            public Dictionary<string, object> Apply(UIApplication app, Plan plan)
            {
                RunResult run = ScriptEngine.Run(_script, app, _parameters);
                if (!run.Success)
                {
                    string msg = "Script failed: " + run.DescribeError() + ".";
                    if (!string.IsNullOrEmpty(run.Output)) { msg += " Output before the failure: " + Shorten(run.Output, 500) + "."; }
                    if (!string.IsNullOrEmpty(run.StackSummary)) { msg += " Stack: " + run.StackSummary + "."; }
                    throw new RpcException(ErrorCodes.ToolFailed, msg);
                }
                return RunFields(run);
            }
        }

        private static Dictionary<string, object> Apply(UIApplication app, Document doc, RunRequest req, CompileResult compiled,
            Dictionary<string, object> audit, IList<DangerFinding> findings)
        {
            WriteTool.RequireDocument(app);   // a read-only document cannot be changed
            var scope = new TrackingUndoScope(doc);
            var steps = new List<WriteStep<UIApplication>>
            {
                new WriteStep<UIApplication>
                {
                    Op = new RunCodeOp(req.ToolName, req.UndoAction, compiled.Script, req.Parameters, findings, req.SkipSettingsGates),
                    Arguments = new Dictionary<string, object>()
                }
            };

            // The audit sees the hash and the first 200 characters, never the whole source (audit holds dry_run=false here).
            Dictionary<string, object> result = SafetyService.Runner.Execute(app, scope, doc.Title, req.ToolName, audit, req.UndoAction, steps);

            result["compile"] = CompileInfo(compiled);
            result["changes"] = scope.Changes.ToResult();
            if (scope.Changes.Total == 0)
            {
                result["note"] = result["note"] + " The script made no model changes that Revit reported, so there is nothing to undo.";
            }
            if (findings.Count > 0) { result["acknowledgedRisks"] = FindingTexts(findings); }
            return result;
        }

        // ------------------------------------------------------------------ preview and read-only: always rolled back

        private static Dictionary<string, object> RunDiscarded(UIApplication app, Document doc, RunRequest req, CompileResult compiled,
            Dictionary<string, object> audit, IList<DangerFinding> findings, McpSettings settings)
        {
            string undoName = WriteRunner<UIApplication>.UndoPrefix + req.UndoAction;
            RunResult run = null;
            TrackingUndoScope scope = null;
            string commitProblem = null;
            string rollbackProblem = null;

            if (doc.IsReadOnly)
            {
                // Nothing can be written to a read-only document, so no transaction is needed.
                run = ScriptEngine.Run(compiled.Script, app, req.Parameters);
            }
            else
            {
                scope = new TrackingUndoScope(doc);
                bool stepOpen = false;
                try
                {
                    scope.BeginGroup(undoName + " (discarded)");
                    scope.BeginStep(undoName);
                    stepOpen = true;
                    run = ScriptEngine.Run(compiled.Script, app, req.Parameters);
                    if (run.Success)
                    {
                        // Committed so Revit validates the change like a real apply and reports it; the group rollback below removes it.
                        scope.CommitStep();
                        stepOpen = false;
                    }
                }
                catch (Exception ex)
                {
                    commitProblem = ex.Message;
                    if (scope.Errors.Count > 0) { commitProblem += " Revit reported: " + FailureCollector.JoinTexts(scope.Errors) + "."; }
                }
                finally
                {
                    try { if (stepOpen) { scope.RollbackStep(); } } catch (Exception rex) { rollbackProblem = rex.Message; }
                    try { scope.RollbackGroup(); } catch (Exception rex) { rollbackProblem = rex.Message; }
                }
            }

            bool ok = run != null && run.Success && commitProblem == null && rollbackProblem == null;
            int changed = scope != null ? scope.Changes.Total : 0;

            var d = new Dictionary<string, object>();
            d["tool"] = req.ToolName;
            d["dryRun"] = req.DryRun;
            d["modifiesModel"] = req.Modifies;
            d["executed"] = run != null;
            d["ok"] = ok;
            d["discarded"] = true;
            d["compile"] = CompileInfo(compiled);
            if (run != null)
            {
                foreach (KeyValuePair<string, object> kv in RunFields(run)) { d[kv.Key] = kv.Value; }
                if (!run.Success) { d["error"] = run.ErrorDictionary(); }
            }
            if (scope != null) { d["changes"] = scope.Changes.ToResult(); }
            if (scope != null && scope.Warnings.Count > 0) { d["revitWarnings"] = FailureCollector.ToObjects(scope.Warnings); }
            if (commitProblem != null) { d["commitProblem"] = commitProblem; }
            if (findings.Count > 0) { d["acknowledgedRisks"] = FindingTexts(findings); }
            if (!req.Modifies && changed > 0) { d["declaredReadOnlyButChanged"] = changed; }

            string note;
            if (rollbackProblem != null)
            {
                note = "ROLLBACK PROBLEM (" + rollbackProblem + "): check the model and use the Undo list entry '" + undoName + "' if present.";
            }
            else if (run != null && !run.Success)
            {
                note = "The script failed; everything was rolled back, the model is as before.";
            }
            else if (commitProblem != null)
            {
                note = "Revit refused the script's changes (see commitProblem); everything was rolled back, the model is as before.";
            }
            else if (req.DryRun)
            {
                note = "Preview only: the script ran and ALL its changes were rolled back, the model is as before (" + changed + " element(s) would be affected: see 'changes'). ";
                if (req.Modifies)
                {
                    bool canApply = settings.AllowWrites;
                    d["applyEnabled"] = canApply;
                    d["canApply"] = ok;
                    note += canApply
                        ? (req.ApplyAdvice ?? "To apply, call again with the same source, modifies_model=true and dry_run=false: one undo step '" + undoName + "'.")
                        : "Applying is disabled: " + Switches.TurnOn("allowWrites") + ".";
                }
                else
                {
                    note += req.ReadOnlyAdvice ?? "The script was declared read-only (modifies_model=false); if it must change the model, call again with modifies_model=true.";
                }
            }
            else
            {
                note = changed > 0
                    ? "Read-only run (modifies_model=false): the script tried to change " + changed + " element(s); those changes were DISCARDED, the model is as before. If the changes are wanted, call again with modifies_model=true (preview first, then dry_run=false)."
                    : "Read-only run (modifies_model=false): the model was not changed.";
            }
            if (run != null && run.Milliseconds > 15000)
            {
                note += " The script took " + (run.Milliseconds / 1000) + " s; the request limit is 30 s, so split the work.";
            }
            d["note"] = note;

            string summary = (ok ? "ok" : "failed") + ", " + changed + " change(s) discarded"
                + (run != null ? ", " + run.Milliseconds + " ms" : "")
                + (run != null && !run.Success ? ", " + run.ErrorType : "");
            string status = !ok ? "run_failed" : req.DryRun ? "preview" : "read_only_run";
            string auditProblem = SafetyService.Audit(doc.Title, req.ToolName, audit, req.DryRun, status, summary, null);
            if (auditProblem != null) { d["auditWarning"] = auditProblem; }
            return d;
        }

        // ------------------------------------------------------------------ no transaction: nothing to roll back

        private static Dictionary<string, object> RunWithoutTransaction(UIApplication app, Document doc, RunRequest req, CompileResult compiled,
            Dictionary<string, object> audit, IList<DangerFinding> findings)
        {
            if (doc.IsModifiable)
            {
                string text = "Not run: a transaction is already open on the document, so the script cannot run outside one.";
                SafetyService.Audit(doc.Title, req.ToolName, audit, false, "refused", text, null);
                throw new RpcException(ErrorCodes.ToolFailed, text);
            }

            // Revit refuses changes without a transaction. The tracker only reports a change that got through anyway.
            var tracker = new ChangeTracker(doc);
            RunResult run;
            tracker.Start();
            try { run = ScriptEngine.Run(compiled.Script, app, req.Parameters); }
            finally { tracker.Stop(); }

            var d = new Dictionary<string, object>();
            d["tool"] = req.ToolName;
            d["dryRun"] = false;
            d["modifiesModel"] = false;
            d["transaction"] = "none";
            d["executed"] = true;
            d["ok"] = run.Success;
            d["compile"] = CompileInfo(compiled);
            foreach (KeyValuePair<string, object> kv in RunFields(run)) { d[kv.Key] = kv.Value; }
            if (!run.Success) { d["error"] = run.ErrorDictionary(); }
            if (findings.Count > 0) { d["acknowledgedRisks"] = FindingTexts(findings); }

            string note = "Ran with no transaction: nothing is rolled back, so files the script wrote are real"
                + (run.Success ? "." : ", including any written before it failed.");
            if (tracker.Total > 0)
            {
                d["changes"] = tracker.ToResult();
                note = "THE MODEL WAS CHANGED (" + tracker.Total + " element(s), see 'changes') although modifies_model=false; check the Undo list. " + note;
            }
            d["note"] = note;

            string summary = (run.Success ? "ok" : "failed, " + run.ErrorType) + ", no transaction, " + run.Milliseconds + " ms"
                + (tracker.Total > 0 ? ", " + tracker.Total + " model change(s)" : "");
            string auditProblem = SafetyService.Audit(doc.Title, req.ToolName, audit, false, run.Success ? "no_transaction_run" : "run_failed", summary, null);
            if (auditProblem != null) { d["auditWarning"] = auditProblem; }
            return d;
        }

        // ------------------------------------------------------------------ result pieces

        private static Dictionary<string, object> RunFields(RunResult run)
        {
            var d = new Dictionary<string, object>();
            if (run.Success)
            {
                d["value"] = run.Value;
                if (run.ValueTruncated) { d["valueTruncated"] = true; }
            }
            d["output"] = run.Output;
            if (run.OutputTruncated) { d["outputTruncated"] = true; }
            d["elapsedMs"] = run.Milliseconds;
            return d;
        }

        internal static Dictionary<string, object> CompileInfo(CompileResult c)
        {
            var d = new Dictionary<string, object>();
            d["from"] = c.Source == CacheSource.Compiled ? "compiled" : c.Source == CacheSource.Memory ? "memory cache" : "disk cache";
            d["ms"] = c.Milliseconds;
            d["sourceSha256"] = c.Script.SourceHash;
            if (c.Warnings.Count > 0)
            {
                var w = new List<object>();
                foreach (ScriptDiagnostic x in c.Warnings) { w.Add(x.ToDictionary()); }
                d["warnings"] = w;
            }
            return d;
        }

        internal static Dictionary<string, object> CompileFailure(CompileResult c, string tool)
        {
            var errors = new List<object>();
            foreach (ScriptDiagnostic e in c.Errors) { errors.Add(e.ToDictionary()); }
            var warnings = new List<object>();
            foreach (ScriptDiagnostic w in c.Warnings) { warnings.Add(w.ToDictionary()); }
            var d = new Dictionary<string, object>();
            d["tool"] = tool;
            d["executed"] = false;
            d["ok"] = false;
            d["stage"] = "compile";
            d["errors"] = errors;
            if (warnings.Count > 0) { d["warnings"] = warnings; }
            d["note"] = "The script did not compile, so nothing ran and nothing was changed. Line and column refer to your 'source' text; line 0 means the message is not about a line of your code.";
            return d;
        }

        internal static List<object> FindingTexts(IList<DangerFinding> findings)
        {
            var list = new List<object>();
            foreach (DangerFinding f in findings) { list.Add(f.ToString()); }
            return list;
        }

        private static string Shorten(string s, int max)
        {
            string t = s.Replace('\n', ' ').Trim();
            return t.Length <= max ? t : t.Substring(0, max) + "...";
        }
    }
}
