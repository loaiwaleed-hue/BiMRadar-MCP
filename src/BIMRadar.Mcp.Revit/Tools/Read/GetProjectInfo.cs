using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Dispatch;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Revit.Tools.Read
{
    /// <summary>Read-only summary of the active project. Opens no transaction and changes nothing.</summary>
    internal sealed class GetProjectInfo : ITool
    {
        public string Name { get { return "get_project_info"; } }

        public string Description
        {
            get
            {
                return "Returns basic information about the active Revit document: title, file path, Revit version, "
                     + "project length unit, number of levels, active view and the basic Project Information fields. "
                     + "Read-only.";
            }
        }

        public bool ReadOnly { get { return true; } }
        public PermissionLevel Level { get { return PermissionLevel.Read; } }
        public bool Irreversible { get { return false; } }

        public Dictionary<string, object> InputSchema
        {
            get
            {
                var schema = new Dictionary<string, object>();
                schema["type"] = "object";
                schema["properties"] = new Dictionary<string, object>();
                schema["additionalProperties"] = false;
                return schema;
            }
        }

        public object Run(UIApplication app, Dictionary<string, object> arguments)
        {
            UIDocument uidoc = app.ActiveUIDocument;
            if (uidoc == null)
            {
                throw new ToolException(ErrorCodes.NoDocument, "No document is open in Revit. Open a project and try again.");
            }

            Document doc = uidoc.Document;
            var result = new Dictionary<string, object>();
            result["title"] = doc.Title;
            result["path"] = doc.PathName;
            result["revitVersion"] = app.Application.VersionNumber;
            result["revitBuild"] = app.Application.VersionBuild;
            result["isFamilyDocument"] = doc.IsFamilyDocument;
            result["isWorkshared"] = doc.IsWorkshared;
            result["lengthUnit"] = LengthUnit(doc);
            result["levelCount"] = new FilteredElementCollector(doc).OfClass(typeof(Level)).GetElementCount();
            result["activeView"] = ActiveView(doc);
            result["projectInformation"] = ProjectInformation(doc);
            return result;
        }

        private static Dictionary<string, object> LengthUnit(Document doc)
        {
            var d = new Dictionary<string, object>();
            try
            {
                ForgeTypeId unitId = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId();
                d["id"] = unitId.TypeId;
                try { d["label"] = LabelUtils.GetLabelForUnit(unitId); } catch (Exception) { }
            }
            catch (Exception ex)
            {
                d["error"] = ex.GetType().Name + ": " + ex.Message;
            }
            return d;
        }

        private static Dictionary<string, object> ActiveView(Document doc)
        {
            View v = doc.ActiveView;
            if (v == null) { return null; }
            var d = new Dictionary<string, object>();
            d["name"] = v.Name;
            d["viewType"] = v.ViewType.ToString();
#if R24_OR_GREATER
            d["id"] = v.Id.Value;               // ElementId is 64-bit from Revit 2024
#else
            d["id"] = (long)v.Id.IntegerValue;  // 32-bit before 2024
#endif
            return d;
        }

        private static Dictionary<string, object> ProjectInformation(Document doc)
        {
            ProjectInfo pi = doc.ProjectInformation;
            if (pi == null) { return null; }
            var d = new Dictionary<string, object>();
            d["name"] = pi.Name;
            d["number"] = pi.Number;
            d["address"] = pi.Address;
            d["clientName"] = pi.ClientName;
            d["status"] = pi.Status;
            d["issueDate"] = pi.IssueDate;
            d["author"] = pi.Author;
            d["buildingName"] = pi.BuildingName;
            d["organizationName"] = pi.OrganizationName;
            return d;
        }
    }
}
