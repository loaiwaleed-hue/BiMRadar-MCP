using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Safety
{
    /// <summary>
    /// Wires the Shared safety pieces (settings, audit log, write runner) to Revit. One instance of everything;
    /// settings.json is read again on every call.
    /// </summary>
    internal static class SafetyService
    {
        private static readonly SettingsStore Store = new SettingsStore(SettingsStore.DefaultPath());
        private static readonly JsonlAuditLog AuditLog = new JsonlAuditLog(JsonlAuditLog.DefaultDirectory());
        private static readonly WriteRunner<UIApplication> RunnerInstance = new WriteRunner<UIApplication>(
            () => Store.Load(),
            AuditLog,
            new RevitConfirm(),
            () => Environment.UserDomainName + "\\" + Environment.UserName);

        internal static WriteRunner<UIApplication> Runner { get { return RunnerInstance; } }

        /// <summary>Writes one audit line for a call that does not go through the WriteRunner (run_code previews and read-only runs). Returns a problem text or null.</summary>
        internal static string Audit(string model, string tool, Dictionary<string, object> arguments, bool dryRun, string status, string summary, string undoName)
        {
            string user;
            try { user = Environment.UserDomainName + "\\" + Environment.UserName; } catch (Exception) { user = "unknown"; }
            return AuditLog.Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = user, Model = model, Tool = tool,
                Arguments = arguments ?? new Dictionary<string, object>(), DryRun = dryRun,
                Status = status, Summary = summary, UndoName = undoName
            });
        }

        /// <summary>Current gates (reads the file; creates it with safe defaults when missing).</summary>
        internal static McpSettings Settings() { return Store.Load(); }

        internal static string SettingsPath { get { return Store.Path; } }
        internal static string AuditDirectory { get { return JsonlAuditLog.DefaultDirectory(); } }
    }
}
