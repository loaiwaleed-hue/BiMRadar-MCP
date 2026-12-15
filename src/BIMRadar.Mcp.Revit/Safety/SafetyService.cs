using System;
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
        private static readonly WriteRunner<UIApplication> RunnerInstance = new WriteRunner<UIApplication>(
            () => Store.Load(),
            new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()),
            new RevitConfirm(),
            () => Environment.UserDomainName + "\\" + Environment.UserName);

        internal static WriteRunner<UIApplication> Runner { get { return RunnerInstance; } }

        /// <summary>Current gates (reads the file; creates it with safe defaults when missing).</summary>
        internal static McpSettings Settings() { return Store.Load(); }

        internal static string SettingsPath { get { return Store.Path; } }
        internal static string AuditDirectory { get { return JsonlAuditLog.DefaultDirectory(); } }
    }
}
