using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Revit.Safety;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Write
{
    /// <summary>A tool that can change the model. The ONLY way to run one is through the shared WriteRunner (dry run, one undo step, rollback, audit).</summary>
    internal interface IWriteTool : ITool, IWriteOp<UIApplication>
    {
    }

    internal abstract class WriteTool : IWriteTool
    {
        public abstract string Name { get; }
        public abstract string Description { get; }
        public abstract string ActionTitle { get; }
        public virtual PermissionLevel Level { get { return PermissionLevel.Write; } }
        public virtual bool Irreversible { get { return false; } }
        public bool ReadOnly { get { return false; } }

        /// <summary>Schema of the tool's own arguments (without dry_run).</summary>
        protected abstract Dictionary<string, object> ArgumentProperties(out List<object> required);

        public Dictionary<string, object> InputSchema
        {
            get
            {
                List<object> required;
                Dictionary<string, object> props = ArgumentProperties(out required);
                props["dry_run"] = new Dictionary<string, object>
                {
                    { "type", "boolean" },
                    { "default", true },
                    { "description", "true (default): only return a preview, change nothing. false: apply as one undo step." }
                };
                var schema = new Dictionary<string, object>();
                schema["type"] = "object";
                schema["properties"] = props;
                if (required != null && required.Count > 0) { schema["required"] = required; }
                schema["additionalProperties"] = false;
                return schema;
            }
        }

        public abstract Plan BuildPlan(UIApplication app, Dictionary<string, object> arguments);
        public abstract Dictionary<string, object> Apply(UIApplication app, Plan plan);

        public virtual object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            Document doc = RequireDocument(app);
            var steps = new List<WriteStep<UIApplication>>
            {
                new WriteStep<UIApplication> { Op = this, Arguments = WriteRunner<UIApplication>.WithoutDryRun(arguments) }
            };
            return SafetyService.Runner.Execute(app, new RevitUndoScope(doc), doc.Title, Name, arguments, ActionTitle, steps);
        }

        internal static Document RequireDocument(UIApplication app)
        {
            UIDocument uidoc = app.ActiveUIDocument;
            if (uidoc == null)
            {
                throw new ToolException(ErrorCodes.NoDocument, "No document is open in Revit. Open a project and try again.");
            }
            if (uidoc.Document.IsReadOnly)
            {
                throw new ToolException(ErrorCodes.ToolFailed, "The active document is read-only; it cannot be changed.");
            }
            return uidoc.Document;
        }
    }
}
