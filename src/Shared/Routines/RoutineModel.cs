using System;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>The value types a routine parameter can have. The names after the arrows are what routine.json holds.</summary>
    public enum RoutineParamType
    {
        String,      // "string"
        Number,      // "number": a decimal number
        Integer,     // "integer": a whole number
        Bool,        // "bool"
        LengthMm,    // "length_mm": a length typed in millimetres; the script receives Revit's internal unit (feet)
        ElementId,   // "element_id": one element id (a whole number)
        ElementIds,  // "element_ids": a list of element ids
        Choice       // "choice": one of the listed options
    }

    /// <summary>One parameter of a routine: what the Manage window or the AI asks for, and how the value is checked.</summary>
    public sealed class RoutineParameter
    {
        public string Name;
        public RoutineParamType Type = RoutineParamType.String;
        /// <summary>Raw JSON value (string, long, double, bool or list); null = no default. For length_mm it is in millimetres.</summary>
        public object Default;
        public string Description = "";
        public bool Required;
        /// <summary>Only for Choice: the allowed values.</summary>
        public List<string> Options = new List<string>();
        /// <summary>Optional limits for Number, Integer and LengthMm (LengthMm in millimetres).</summary>
        public double? Min;
        public double? Max;

        public static string TypeName(RoutineParamType t)
        {
            switch (t)
            {
                case RoutineParamType.String: return "string";
                case RoutineParamType.Number: return "number";
                case RoutineParamType.Integer: return "integer";
                case RoutineParamType.Bool: return "bool";
                case RoutineParamType.LengthMm: return "length_mm";
                case RoutineParamType.ElementId: return "element_id";
                case RoutineParamType.ElementIds: return "element_ids";
                default: return "choice";
            }
        }

        public static bool TryParseType(string text, out RoutineParamType type)
        {
            type = RoutineParamType.String;
            switch (text)
            {
                case "string": type = RoutineParamType.String; return true;
                case "number": type = RoutineParamType.Number; return true;
                case "integer": type = RoutineParamType.Integer; return true;
                case "bool": type = RoutineParamType.Bool; return true;
                case "length_mm": type = RoutineParamType.LengthMm; return true;
                case "element_id": type = RoutineParamType.ElementId; return true;
                case "element_ids": type = RoutineParamType.ElementIds; return true;
                case "choice": type = RoutineParamType.Choice; return true;
                default: return false;
            }
        }

        public static readonly string[] TypeNames = { "string", "number", "integer", "bool", "length_mm", "element_id", "element_ids", "choice" };

        /// <summary>The same shape routine.json uses (also returned by get_routine and save_routine).</summary>
        public Dictionary<string, object> ToDictionary()
        {
            var d = new Dictionary<string, object>();
            d["name"] = Name;
            d["type"] = TypeName(Type);
            d["description"] = Description ?? "";
            d["required"] = Required;
            if (Default != null) { d["default"] = Default; }
            if (Type == RoutineParamType.Choice)
            {
                var o = new List<object>();
                foreach (string s in Options) { o.Add(s); }
                d["options"] = o;
            }
            if (Min.HasValue) { d["min"] = Min.Value; }
            if (Max.HasValue) { d["max"] = Max.Value; }
            return d;
        }
    }

    /// <summary>A routine as a whole: routine.json plus code.cs. Plain data, no Revit types.</summary>
    public sealed class RoutineDefinition
    {
        /// <summary>The routine.json format this build writes and understands. See docs/decisions/T9-routines.md.</summary>
        public const int CurrentFormat = 1;

        public int FormatVersion = CurrentFormat;
        public string Id;
        public string Name;
        public string Description = "";
        /// <summary>Heading in the ribbon dropdown (for example "Doors"). Empty = "General".</summary>
        public string Group = "";
        public string Author = "";
        public bool ModifiesModel;
        /// <summary>UTC, "yyyy-MM-ddTHH:mm:ssZ".</summary>
        public string Created = "";
        public string Updated = "";
        /// <summary>The code engine version the routine was last compiled with (informational: the cache key decides recompiling).</summary>
        public string EngineVersion = "";
        public string TemplateVersion = "";
        /// <summary>Optional icon name or file for the ribbon (reserved for a later ticket).</summary>
        public string Icon;
        public List<RoutineParameter> Parameters = new List<RoutineParameter>();

        /// <summary>The script body (code.cs), in the shape the code engine takes.</summary>
        public string Code = "";

        public string GroupOrDefault { get { return string.IsNullOrWhiteSpace(Group) ? "General" : Group.Trim(); } }
    }

    /// <summary>One routine found in a store, or the reason it could not be read. Never thrown.</summary>
    public sealed class RoutineEntry
    {
        public string Store;           // "personal" or "team"
        public string Id;              // the folder name
        public string Folder;
        public RoutineDefinition Definition;   // null when Error is set
        public string Error;
        /// <summary>Whether this store accepts changes right now (team: probed).</summary>
        public bool StoreWritable;

        public bool IsValid { get { return Error == null && Definition != null; } }
        public string DisplayName { get { return Definition != null && !string.IsNullOrEmpty(Definition.Name) ? Definition.Name : Id; } }
    }

    /// <summary>A problem with a routine or its store that the caller should show as a message (not a crash).</summary>
    public sealed class RoutineException : Exception
    {
        public RoutineException(string message) : base(message) { }
    }
}
