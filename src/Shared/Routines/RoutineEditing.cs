using System;
using System.Collections;
using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared.Routines
{
    /// <summary>
    /// The file-only operations of the Manage window, kept free of Revit so they are unit tested: the parameters as editable text, a free id for a copy,
    /// duplicate, and save of an edited routine. The Manage window itself adds the compile check (the engine needs Revit) before it calls Save.
    /// Nothing here touches a model.
    /// </summary>
    public static class RoutineEditing
    {
        /// <summary>The parameter definitions as indented JSON, the same shape as routine.json (an empty list is "[]").</summary>
        public static string ParametersToText(IList<RoutineParameter> parameters)
        {
            var list = new List<object>();
            if (parameters != null) { foreach (RoutineParameter p in parameters) { list.Add(p.ToDictionary()); } }
            return RoutineJson.WriteIndented(list).TrimEnd('\n');
        }

        /// <summary>
        /// Reads the text of the parameters box. Blank text means no parameters. On failure returns false and one sentence for the person
        /// (a JSON mistake with its position, or the first definition problem).
        /// </summary>
        public static bool TryParseParameters(string text, out List<RoutineParameter> parameters, out string error)
        {
            parameters = new List<RoutineParameter>();
            error = null;
            if (string.IsNullOrWhiteSpace(text)) { return true; }

            object parsed;
            try { parsed = Json.Parse(text); }
            catch (JsonParseException ex) { error = "The parameters are not valid JSON (" + ex.Message + ")."; return false; }

            var items = parsed as List<object>;
            if (items == null) { error = "The parameters must be a JSON list: [ { \"name\": ..., \"type\": ... }, ... ]."; return false; }
            int n = 0;
            foreach (object item in items)
            {
                n++;
                var pd = item as Dictionary<string, object>;
                if (pd == null) { error = "Parameter " + n + " must be an object."; return false; }
                try { parameters.Add(RoutineJson.ParseParameter(pd, n)); }
                catch (RoutineException ex) { error = ex.Message + "."; return false; }
            }
            return true;
        }

        /// <summary>The id a copy should get in the target store: the same id when it is free, else id-copy, id-copy-2 ... (within the 64 character limit).</summary>
        public static string FreeId(RoutineStore target, string wantedId)
        {
            if (!Taken(target, wantedId)) { return wantedId; }
            for (int n = 1; n < 1000; n++)
            {
                string suffix = n == 1 ? "-copy" : "-copy-" + n;
                string baseId = wantedId.Length + suffix.Length > RoutineValidation.MaxIdLength
                    ? wantedId.Substring(0, RoutineValidation.MaxIdLength - suffix.Length).TrimEnd('-')
                    : wantedId;
                string candidate = baseId + suffix;
                if (!Taken(target, candidate)) { return candidate; }
            }
            throw new RoutineException("could not find a free id for the copy of '" + wantedId + "'");
        }

        private static bool Taken(RoutineStore store, string id)
        {
            return System.IO.Directory.Exists(store.FolderFor(id));
        }

        /// <summary>"Duplicate to my routines" is only for a valid TEAM routine (a personal routine is already yours).</summary>
        public static bool CanDuplicateToPersonal(RoutineEntry entry)
        {
            return entry != null && entry.IsValid && entry.Store == RoutineStore.Team;
        }

        /// <summary>
        /// Copies a routine into another store (normally team to personal). The id stays when it is free there; otherwise the copy gets "-copy" and its name
        /// "(copy)", so nothing is ever replaced. Returns the saved copy. Throws <see cref="RoutineException"/> with a message to show.
        /// </summary>
        public static RoutineEntry Duplicate(RoutineEntry source, RoutineStore target)
        {
            if (source == null || !source.IsValid) { throw new RoutineException("only a valid routine can be duplicated"); }
            RoutineDefinition s = source.Definition;
            string id = FreeId(target, source.Id);
            var copy = new RoutineDefinition
            {
                Id = id,
                Name = id == source.Id ? s.Name : Truncate(s.Name + " (copy)", RoutineValidation.MaxNameLength),
                Description = s.Description,
                Group = s.Group,
                Author = s.Author,
                ModifiesModel = s.ModifiesModel,
                EngineVersion = s.EngineVersion,
                TemplateVersion = s.TemplateVersion,
                Icon = s.Icon,
                Code = s.Code
            };
            foreach (RoutineParameter p in s.Parameters) { copy.Parameters.Add(Clone(p)); }
            return target.Save(copy, false);
        }

        /// <summary>
        /// Saves an edited routine over the one with the same id (the previous version goes to .trash, <c>created</c> is kept). The id cannot change here:
        /// it is the folder name, and a different id is a different routine (use Duplicate).
        /// </summary>
        public static RoutineEntry SaveEdited(RoutineStore store, RoutineEntry original, RoutineDefinition edited)
        {
            if (original == null) { throw new RoutineException("no routine selected"); }
            edited.Id = original.Id;
            return store.Save(edited, true);
        }

        public static RoutineParameter Clone(RoutineParameter p)
        {
            return new RoutineParameter
            {
                Name = p.Name, Type = p.Type, Default = p.Default, Description = p.Description, Required = p.Required,
                Options = new List<string>(p.Options ?? new List<string>()), Min = p.Min, Max = p.Max
            };
        }

        private static string Truncate(string s, int max) { return s.Length <= max ? s : s.Substring(0, max); }
    }
}
