using System;
using System.Collections.Generic;
using System.IO;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;

namespace BIMRadar.Mcp.Navisworks
{
    /// <summary>The clash rules of one open document. Main thread only.</summary>
    internal static class NavisRules
    {
        internal static ClashRulesStore For(Document doc) { return new ClashRulesStore(Places(doc)); }

        /// <summary>The disciplines of the models live in the same places as the rules, in a file of their own.</summary>
        internal static DisciplineStore DisciplinesFor(Document doc) { return new DisciplineStore(Places(doc)); }

        /// <summary>Who a clash can be assigned to: offered in the panel here and, through the clash list, in Revit.</summary>
        internal static List<string> AssignNames(Document doc) { return Pure.AssignNames.Offered(Places(doc)); }

        /// <summary>The offered names that can be removed: typed ones, not departments.</summary>
        internal static List<string> RemovableNames(Document doc) { return Pure.AssignNames.Removable(Places(doc)); }

        /// <summary>Keeps a typed name for the project. Null, or why it could not be kept. Never throws.</summary>
        internal static string RememberName(Document doc, string name)
        {
            try { return Pure.AssignNames.Remember(Places(doc), name); }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Takes a name off the list. Null, or why not. Never throws.</summary>
        internal static string ForgetName(Document doc, string name)
        {
            try { return Pure.AssignNames.Forget(Places(doc), name); }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Priorities and disciplines for the clash report.</summary>
        internal static ReportSources<ModelItem> ReportSourcesFor(Document doc)
        {
            ClashRulesFile rules = For(doc).Load();
            return new ReportSources<ModelItem>
            {
                Rules = rules.Problem == null ? rules.Rules : null,
                // A document without a place for rules has none: only a file that is there and unreadable is news.
                RulesBroken = rules.Problem != null && rules.Exists,
                Disciplines = DisciplinesFor(doc).Load().Map,
                Sets = new NavisSetStore(doc)
            };
        }

        internal static ClashRulesPlaces Places(Document doc)
        {
            McpSettings settings = new SettingsStore(SettingsStore.DefaultPath()).Load();
            return new ClashRulesPlaces
            {
                DocumentFile = doc.FileName,
                DocumentTitle = doc.Title,
                TeamFolder = settings.TeamRoutinesFolder,
                PersonalFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Documents", "BIMRadar", "ClashRules"),
                TempFolder = Path.GetTempPath(),
                ExportsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "BIMRadar", "Exports")
            };
        }

        internal static void AuditDisciplines(Document doc, string path)
        {
            Log(doc, "disciplines_window", path, "disciplines saved");
        }

        /// <summary>A person saving from the Rules window needs no switch; it is logged like any other change.</summary>
        internal static void Audit(Document doc, ClashRulesFile file)
        {
            Log(doc, "clash_rules_window", file.Path,
                file.Rules.Rules.Count + " rule(s), " + file.Rules.Priorities.Count + " priorities saved");
        }

        private static void Log(Document doc, string tool, string path, string summary)
        {
            new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()).Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = Environment.UserName, Model = doc == null ? null : doc.Title, Tool = tool,
                Arguments = new Dictionary<string, object> { { "path", path } }, DryRun = false, Status = "applied", Summary = summary
            });
        }
    }

    /// <summary>get_clash_rules and save_clash_rules. They need no Clash API, so they work in Simulate too.</summary>
    internal sealed class RulesTool : INavisTool
    {
        private readonly Func<Document, Dictionary<string, object>, object> _run;

        private RulesTool(string name, string description, Dictionary<string, object> schema, PermissionLevel level,
            Func<Document, Dictionary<string, object>, object> run)
        {
            Name = name;
            Description = description;
            InputSchema = schema;
            Level = level;
            _run = run;
        }

        public string Name { get; private set; }
        public string Description { get; private set; }
        public Dictionary<string, object> InputSchema { get; private set; }
        public PermissionLevel Level { get; private set; }

        public object Run(Dictionary<string, object> arguments) { return _run(ActiveDocument.Require(), arguments); }

        internal static INavisTool[] Create()
        {
            return new INavisTool[]
            {
                new RulesTool(ClashRulesTools.GetName, ClashRulesTools.GetDescription, ClashRulesTools.GetSchema(), PermissionLevel.Read,
                    (doc, a) => ClashRulesTools.Get(For(doc))),
                new RulesTool(ClashRulesTools.SaveName, ClashRulesTools.SaveDescription, ClashRulesTools.SaveSchema(), PermissionLevel.Write,
                    (doc, a) => Save(doc, a ?? new Dictionary<string, object>()))
            };
        }

        private static ClashRulesStore For(Document doc) { return NavisRules.For(doc); }

        private static object Save(Document doc, Dictionary<string, object> arguments)
        {
            var op = new SaveClashRulesOp();
            var steps = new List<WriteStep<ClashRulesStore>>
            {
                new WriteStep<ClashRulesStore> { Op = op, Arguments = WriteRunner<ClashRulesStore>.WithoutDryRun(arguments) }
            };
            return SaveClashRulesOp.Tidied(NavisWrites.Runner<ClashRulesStore>().Execute(For(doc), new NoUndoScope(), doc.Title,
                op.Name, arguments, op.ActionTitle, steps));
        }
    }
}
