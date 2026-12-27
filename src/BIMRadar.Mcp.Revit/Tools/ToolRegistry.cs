using System;
using System.Collections.Generic;
using System.Linq;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Revit.Tools.CreateTools;
using BIMRadar.Mcp.Revit.Tools.ExportTools;
using BIMRadar.Mcp.Revit.Tools.Modify;
using BIMRadar.Mcp.Revit.Tools.Read;
using BIMRadar.Mcp.Revit.Tools.RoutineTools;
using BIMRadar.Mcp.Revit.Tools.ViewTools;
using BIMRadar.Mcp.Revit.Tools.Write;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools
{
    /// <summary>All tools the server can offer. tools/list is built from this, so tools describe themselves.</summary>
    internal static class ToolRegistry
    {
        private static readonly List<ITool> Tools = new List<ITool>
        {
            new GetProjectInfo(),
            new ListCategories(),
            new ListLevels(),
            new ListViews(),
            new ListSheets(),
            new ListRooms(),
            new ListElementTypes(),
            new QueryElements(),
            new GetElement(),
            new GetSelection(),
            new GetModelWarnings(),
            new SelectElements(),
            new ExportViewImage(),
            new SetParameter(),
            new SetParameterBulk(),
            new RenameElement(),
            new MoveElements(),
            new RotateElements(),
            new MirrorElements(),
            new CopyElements(),
            new ChangeType(),
            new DeleteElements(),
            new SetWorkset(),
            new IsolateElements(),
            new ResetIsolate(),
            new HideElements(),
            new UnhideElements(),
            new OverrideColor(),
            new ShowClashView(),
            new CreateWall(),
            new CreateFloor(),
            new CreateCeiling(),
            new CreateColumn(),
            new CreateBeam(),
            new CreateLevel(),
            new CreateGrid(),
            new CreateRoom(),
            new CreateFloorPlan(),
            new Create3dView(),
            new CreateSection(),
            new CreateElevation(),
            new CreateSheet(),
            new PlaceViewOnSheet(),
            new CreateSchedule(),
            new CreateViewFilter(),
            new CreateViewTemplate(),
            new CreateDimension(),
            new CreateTag(),
            new CreateTextNote(),
            new PlaceFamilyInstance(),
            new ExportPdf(),
            new ExportIfc(),
            new ExportSchedule(),
            new ExportNwc(),
            new Batch(),
            new RunCode(),
            new ListRoutines(),
            new GetRoutine(),
            new SaveRoutine(),
            new RunRoutine(),
            new RunWorkflow(),
            new DeleteRoutine()
        };

        internal static ITool Find(string name)
        {
            return Tools.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
        }

        /// <summary>One dictionary per tool: name, description, inputSchema, readOnly.</summary>
        internal static IList<object> Describe()
        {
            var list = new List<object>();
            McpSettings settings = SafetyService.Settings();
            // Someone who turned run_code on will use it soon: load the compiler on a background thread now, so the first call is not slow.
            if (settings.AllowRunCode) { BIMRadar.Mcp.Revit.CodeEngine.ScriptEngine.WarmUpInBackground(); }
            foreach (ITool t in Tools)
            {
                var d = new Dictionary<string, object>();
                d["name"] = t.Name;
                var custom = t as ICustomPermission;
                d["description"] = custom != null ? t.Description + " " + custom.PermissionText : ToolDescriptions.Decorate(t.Description, t.Level, t.Irreversible);
                d["inputSchema"] = t.InputSchema;
                d["readOnly"] = t.ReadOnly;
                d["permission"] = PermissionGate.Label(t.Level);
                d["irreversible"] = t.Irreversible;
                d["enabled"] = custom != null ? custom.IsEnabled(settings) : PermissionGate.IsOpen(t.Level, settings);
                var slow = t as ILongRunningTool;
                if (slow != null) { d["timeoutSeconds"] = slow.RunTimeoutSeconds; }
                list.Add(d);
            }
            return list;
        }
    }
}
