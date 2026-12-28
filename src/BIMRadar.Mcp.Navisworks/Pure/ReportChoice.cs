using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>What the Report button asks, and what is logged about it.</summary>
    public static class ReportChoice
    {
        /// <summary>The filter arguments, the same as those of export_clash_report.</summary>
        public static Dictionary<string, object> Arguments(bool openOnly)
        {
            var args = new Dictionary<string, object>();
            if (openOnly) { args["status"] = new List<object> { "New", "Active", "Reviewed" }; }
            return args;
        }

        /// <summary>The line under the report when it does not hold everything; null when it does.</summary>
        public static string Limit(Report report, int total)
        {
            return report.Rows.Count >= total ? null
                : "Only " + report.Rows.Count + " of " + total + " clashes are in the report (at most "
                    + ClashExport<object>.MaxRows + " per file). For all of them, write one test at a time.";
        }

        public static AuditEntry Audit(string model, string user, string test, bool openOnly, int written, string path)
        {
            var args = new Dictionary<string, object> { { "from", "Clashes panel" }, { "format", "html" }, { "open_only", openOnly } };
            if (test != null) { args["test"] = test; }
            return new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = user, Model = model, Tool = "export_clash_report",
                Arguments = args, DryRun = false, Status = "applied", Summary = written + " clash(es) to " + path
            };
        }
    }
}
