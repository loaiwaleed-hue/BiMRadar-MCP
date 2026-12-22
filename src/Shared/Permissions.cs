using System;

namespace BIMRadar.Mcp.Shared
{
    /// <summary>What a tool is allowed to do to the model or the machine.</summary>
    public enum PermissionLevel { Read, Write, Delete, Export, RunCode }

    /// <summary>The names of the four switches as BIMRadar -> MCP Settings shows them. Window, refusal messages and tool descriptions all take them from here.</summary>
    public static class Switches
    {
        public const string Writes = "Allow changes to the model";
        public const string Delete = "Allow delete";
        public const string RunCode = "Allow run code and routines";
        public const string ExportOverwrite = "Allow overwriting export files";

        /// <summary>Where the switches are: the Settings button of the MCP panel on the BIMRadar ribbon tab.</summary>
        public const string Where = "BIMRadar \u2192 MCP Settings";

        public static string Name(string key)
        {
            switch (key)
            {
                case "allowWrites": return Writes;
                case "allowDelete": return Delete;
                case "allowRunCode": return RunCode;
                case "allowExportOverwrite": return ExportOverwrite;
                default: return key;
            }
        }

        /// <summary>"turn on Allow delete in BIMRadar -> MCP Settings" for one or more settings.json keys.</summary>
        public static string TurnOn(params string[] keys)
        {
            var names = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) { names[i] = Name(keys[i]); }
            return "turn on " + string.Join(" and ", names) + " in " + Where;
        }
    }

    public static class PermissionGate
    {
        public static string Label(PermissionLevel level)
        {
            switch (level)
            {
                case PermissionLevel.Read: return "read";
                case PermissionLevel.Write: return "write";
                case PermissionLevel.Delete: return "delete";
                case PermissionLevel.Export: return "export";
                default: return "run_code";
            }
        }

        /// <summary>The settings.json key that opens this level; null for read (always allowed).</summary>
        public static string SettingFor(PermissionLevel level)
        {
            switch (level)
            {
                case PermissionLevel.Write: return "allowWrites";
                case PermissionLevel.Delete: return "allowDelete";
                case PermissionLevel.Export: return "allowExportOverwrite";
                case PermissionLevel.RunCode: return "allowRunCode";
                default: return null;
            }
        }

        public static bool IsOpen(PermissionLevel level, McpSettings s)
        {
            switch (level)
            {
                case PermissionLevel.Read: return true;
                // Delete is a kind of write: it needs both flags, so turning writes off always freezes the model.
                case PermissionLevel.Write: return s.AllowWrites;
                case PermissionLevel.Delete: return s.AllowWrites && s.AllowDelete;
                case PermissionLevel.Export: return s.AllowExportOverwrite;
                case PermissionLevel.RunCode: return s.AllowRunCode && s.AllowWrites;
                default: return false;
            }
        }

        /// <summary>Null when allowed; otherwise a message that names the setting to change. No model access happens before this.</summary>
        public static string Check(string toolName, PermissionLevel level, McpSettings s)
        {
            if (IsOpen(level, s)) { return null; }

            var missing = new System.Collections.Generic.List<string>();
            if (level != PermissionLevel.Export && !s.AllowWrites) { missing.Add("allowWrites"); }
            string own = SettingFor(level);
            if (own != null && own != "allowWrites" && !IsFlagOn(own, s)) { missing.Add(own); }

            string text = "'" + toolName + "' is a " + Label(level) + " tool and it is disabled. Nothing was changed. "
                + "To enable it, " + Switches.TurnOn(missing.ToArray())
                + " (changes apply on the next call, no Revit restart needed).";
            if (s.Problem != null) { text += " Note: " + s.Problem + "."; }
            return text;
        }

        private static bool IsFlagOn(string key, McpSettings s)
        {
            switch (key)
            {
                case "allowDelete": return s.AllowDelete;
                case "allowRunCode": return s.AllowRunCode;
                case "allowExportOverwrite": return s.AllowExportOverwrite;
                default: return s.AllowWrites;
            }
        }
    }

    /// <summary>Adds the permission level to the text the AI reads in tools/list.</summary>
    public static class ToolDescriptions
    {
        public static string Decorate(string description, PermissionLevel level, bool irreversible)
        {
            string text = description + " Permission: " + PermissionGate.Label(level);
            if (level == PermissionLevel.Read)
            {
                return text + " (never changes the model).";
            }
            if (level == PermissionLevel.RunCode)
            {
                // run_code executes the code even in a preview, so its gate is not "preview allowed" like the other write levels.
                return text + " (every call, even dry_run, needs the switch '" + Switches.RunCode + "' (" + Switches.Where + ") because the code is executed; "
                    + "applying model changes also needs '" + Switches.Writes + "'; a refused call returns an error and runs nothing).";
            }
            text += " (preview allowed; applying requires the switch '" + Switches.Name(PermissionGate.SettingFor(level)) + "' in " + Switches.Where + "; "
                + "a refused apply returns an error and touches nothing).";
            if (level != PermissionLevel.Export)
            {
                text += " dry_run defaults to true: the call only returns a preview (count, UniqueId + ElementId, before and after) and changes nothing; "
                    + "pass dry_run=false to apply it as ONE undo step named 'BIMRadar: <action>'.";
            }
            if (irreversible)
            {
                text += " IRREVERSIBLE: cannot be undone with Ctrl+Z; Revit asks the user to confirm first.";
            }
            return text;
        }
    }
}
