using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Navisworks.Pure;
using BIMRadar.Mcp.Shared;
using Autodesk.Navisworks.Api;

namespace BIMRadar.Mcp.Navisworks.Clash
{
    /// <summary>The clash tools. Found by name by ClashLoader in the main plugin.</summary>
    internal static class ClashToolSet
    {
        /// <summary>Below the server's 45 s; running tests takes longer than a read.</summary>
        private const int RunTimeoutMs = 40000;

        /// <summary>For the Clashes panel (found by name by ClashLoader).</summary>
        internal static IClashStore<ModelItem> Store(Document doc) { return new NavisClashStore(doc); }

        internal static INavisTool[] Create()
        {
            return new INavisTool[]
            {
                Read("list_clash_tests", ClashSchemas.ListTestsDescription, ClashSchemas.ListTests(),
                    (doc, a) => ClashQueries<ModelItem>.ListTests(new NavisClashStore(doc), a)),
                Read("get_clash_results", ClashSchemas.GetResultsDescription, ClashSchemas.GetResults(),
                    (doc, a) => ClashQueries<ModelItem>.GetResults(new NavisClashStore(doc), new NavisModel(doc),
                        ReadToolList.Paths, a, ScanBudget.Default())),
                Write("run_clash_test", ClashSchemas.RunTestDescription, ClashSchemas.RunTest(), true, RunTimeoutMs,
                    doc => new RunClashTestOp<ModelItem> { Rules = NavisRules.For(doc) }, RunClashTestOp<ModelItem>.Tidied),
                Write("set_clash_status", ClashSchemas.SetStatusDescription, ClashSchemas.SetStatus(), false, 0,
                    doc => new SetClashStatusOp<ModelItem>(), ClashWriteOp<ModelItem>.Tidy),
                Write("assign_clash", ClashSchemas.AssignDescription, ClashSchemas.Assign(), false, 0,
                    doc => new AssignClashOp<ModelItem>(), ClashWriteOp<ModelItem>.Tidy),
                Write("comment_clash", ClashSchemas.CommentDescription, ClashSchemas.Comment(), false, 0,
                    doc => new CommentClashOp<ModelItem>(), ClashWriteOp<ModelItem>.Tidy),
                Write("group_clashes", ClashSchemas.GroupDescription, ClashSchemas.Group(), false, RunTimeoutMs,
                    doc => new GroupClashesOp<ModelItem>(new NavisModel(doc), ScanBudget.Default()), ClashWriteOp<ModelItem>.Tidy),
                TestWrite("create_clash_test", ClashSchemas.CreateTestDescription, ClashSchemas.CreateTest(), false,
                    (s, m, p, b) => new CreateClashTestOp<ModelItem>(s, m, p, b)),
                TestWrite("update_clash_test", ClashSchemas.UpdateTestDescription, ClashSchemas.UpdateTest(), false,
                    (s, m, p, b) => new UpdateClashTestOp<ModelItem>(s, m, p, b)),
                TestWrite("clash_between", ClashSchemas.BetweenDescription, ClashSchemas.Between(), true,
                    (s, m, p, b) => new ClashBetweenOp<ModelItem>(s, m, p, b)),
                new ExportTool(),
                new ViewpointsTool()
            };
        }

        /// <summary>Up to 50 zooms and saves take longer than a request, hence a run limit of its own.</summary>
        private sealed class ViewpointsTool : INavisTool, ILongRunningNavisTool
        {
            public string Name { get { return "create_clash_viewpoints"; } }
            public string Description { get { return ViewpointSchemas.ClashDescription; } }
            public Dictionary<string, object> InputSchema { get { return ViewpointSchemas.Clash(); } }
            public PermissionLevel Level { get { return PermissionLevel.Write; } }
            public int RunTimeoutSeconds { get { return 600; } }

            public object Run(Dictionary<string, object> arguments)
            {
                Document doc = ActiveDocument.Require();
                var op = new CreateClashViewpointsOp<ModelItem>(new NavisClashStore(doc), new NavisModel(doc),
                    ReadToolList.Paths, ScanBudget.Default());
                return ViewpointResults.Tidy(NavisWrites.Run<IClashViewStore<ModelItem>>(doc, new NavisViewpointStore(doc), op,
                    arguments ?? new Dictionary<string, object>()));
            }
        }

        /// <summary>With pictures it takes longer than a request, hence a run limit of its own.</summary>
        private sealed class ExportTool : INavisTool, ILongRunningNavisTool
        {
            public string Name { get { return "export_clash_report"; } }
            public string Description { get { return ClashSchemas.ExportDescription; } }
            public Dictionary<string, object> InputSchema { get { return ClashSchemas.Export(); } }
            public PermissionLevel Level { get { return PermissionLevel.Read; } }
            public int RunTimeoutSeconds { get { return 180; } }

            public object Run(Dictionary<string, object> arguments) { return Export(ActiveDocument.Require(), arguments); }
        }

        private static object Export(Document doc, Dictionary<string, object> arguments)
        {
            var args = arguments ?? new Dictionary<string, object>();
            McpSettings settings = new SettingsStore(SettingsStore.DefaultPath()).Load();
            DateTime now = DateTime.Now;
            // The exports root itself (not a new folder per call), so that a chosen file_name is stable.
            string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Documents", "BIMRadar", "Exports");
            var extras = new ReportExtras<ModelItem>
            {
                History = Viewer.NavisHistory.Create(), Document = Viewer.FeedSaver.Name(doc), Camera = new Viewer.NavisCamera(doc, () => true),
                Shapes = new Viewer.NavisShapes()
            };
            Dictionary<string, object> result = ClashExport<ModelItem>.Run(new NavisClashStore(doc), new NavisModel(doc),
                ReadToolList.Paths, args, ScanBudget.Default(), settings, folder, now, doc.Title, NavisRules.ReportSourcesFor(doc), extras);
            object written;
            if (result.TryGetValue("written", out written))
            {
                new JsonlAuditLog(JsonlAuditLog.DefaultDirectory()).Write(new AuditEntry
                {
                    TimeUtc = DateTime.UtcNow, User = Environment.UserName, Model = doc.Title, Tool = "export_clash_report",
                    Arguments = args, DryRun = false, Status = "applied", Summary = written + " clash(es) to " + result["path"]
                });
            }
            return result;
        }

        private static INavisTool TestWrite(string name, string description, Dictionary<string, object> schema, bool irreversible,
            Func<ISetStore<ModelItem>, INavisModel<ModelItem>, PathCache, ScanBudget, IWriteOp<IClashTestStore<ModelItem>>> op)
        {
            return new Tool(name, description, schema, PermissionLevel.Write, irreversible, RunTimeoutMs,
                (doc, a) =>
                {
                    var test = (ClashTestOp<ModelItem>)op(new NavisSetStore(doc), new NavisModel(doc), ReadToolList.Paths, ScanBudget.Default());
                    test.Rules = NavisRules.For(doc);
                    return ClashTestOp<ModelItem>.Tidied(NavisWrites.Run<IClashTestStore<ModelItem>>(doc, new NavisClashStore(doc), test,
                        a ?? new Dictionary<string, object>()));
                });
        }

        private static INavisTool Read(string name, string description, Dictionary<string, object> schema,
            Func<Document, Dictionary<string, object>, object> run)
        {
            return new Tool(name, description, schema, PermissionLevel.Read, false, 0, run);
        }

        private static INavisTool Write(string name, string description, Dictionary<string, object> schema, bool irreversible,
            int timeoutMs, Func<Document, IWriteOp<IClashStore<ModelItem>>> op,
            Func<Dictionary<string, object>, Dictionary<string, object>> tidy)
        {
            return new Tool(name, description, schema, PermissionLevel.Write, irreversible, timeoutMs,
                (doc, a) => tidy(NavisWrites.Run<IClashStore<ModelItem>>(doc, new NavisClashStore(doc), op(doc),
                    a ?? new Dictionary<string, object>())));
        }

        private sealed class Tool : INavisTool, INavisToolTraits
        {
            private readonly Func<Document, Dictionary<string, object>, object> _run;

            internal Tool(string name, string description, Dictionary<string, object> schema, PermissionLevel level,
                bool irreversible, int timeoutMs, Func<Document, Dictionary<string, object>, object> run)
            {
                Name = name;
                Description = description;
                InputSchema = schema;
                Level = level;
                Irreversible = irreversible;
                TimeoutMs = timeoutMs;
                _run = run;
            }

            public string Name { get; private set; }
            public string Description { get; private set; }
            public Dictionary<string, object> InputSchema { get; private set; }
            public PermissionLevel Level { get; private set; }
            public bool Irreversible { get; private set; }
            public int TimeoutMs { get; private set; }

            public object Run(Dictionary<string, object> arguments) { return _run(ActiveDocument.Require(), arguments); }
        }
    }
}
