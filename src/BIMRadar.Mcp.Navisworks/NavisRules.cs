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
        internal static ClashRulesStore For(Document doc)
        {
            McpSettings settings = new SettingsStore(SettingsStore.DefaultPath()).Load();
            return new ClashRulesStore(new ClashRulesPlaces
            {
                DocumentFile = doc.FileName,
                DocumentTitle = doc.Title,
                TeamFolder = settings.TeamRoutinesFolder,
                PersonalFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Documents", "BIMRadar", "ClashRules"),
                TempFolder = Path.GetTempPath(),
                ExportsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "BIMRadar", "Exports")
            });
        }

        /// <summary>A person saving from the Rules window needs no switch; it is logged like any other change.</summary>
        internal static void Audit(Document doc, ClashRulesFile file)
        {
            new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()).Write(new AuditEntry
            {
                TimeUtc = DateTime.UtcNow, User = Environment.UserName, Model = doc == null ? null : doc.Title, Tool = "clash_rules_window",
                Arguments = new Dictionary<string, object> { { "path", file.Path } }, DryRun = false, Status = "applied",
                Summary = file.Rules.Rules.Count + " rule(s), " + file.Rules.Priorities.Count + " priorities saved"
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
