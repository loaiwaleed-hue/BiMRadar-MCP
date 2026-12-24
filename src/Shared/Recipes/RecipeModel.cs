using System;
using System.Collections.Generic;
using BIMRadar.Mcp.Shared.Routines;

namespace BIMRadar.Mcp.Shared.Recipes
{
    /// <summary>One step: a tool call (Tool + App) or a saved routine (Routine). Arguments may hold {{placeholders}}.</summary>
    public sealed class RecipeStep
    {
        public const string Revit = "revit";
        public const string Navisworks = "navisworks";
        public const string Server = "server";

        public string Tool;
        /// <summary>revit, navisworks or server; always revit for a routine step.</summary>
        public string App;
        public string Routine;
        /// <summary>Routine steps only: personal or team, when the id is in both stores.</summary>
        public string Store;
        /// <summary>The tool's arguments, or the routine's parameter values.</summary>
        public Dictionary<string, object> Arguments = new Dictionary<string, object>();
        /// <summary>Skip the step when a value it takes from an earlier step is an empty list.</summary>
        public bool SkipIfEmpty;
        /// <summary>Switched off in the workflow builder: kept in the list but not run. Saved as "enabled": false.</summary>
        public bool Disabled;

        public bool IsRoutine { get { return Routine != null; } }

        public Dictionary<string, object> ToDictionary()
        {
            var d = new Dictionary<string, object>();
            if (IsRoutine)
            {
                d["routine"] = Routine;
                if (Store != null) { d["store"] = Store; }
            }
            else
            {
                d["tool"] = Tool;
                d["app"] = App;
            }
            d["arguments"] = Arguments;
            if (SkipIfEmpty) { d["skip_if_empty"] = true; }
            if (Disabled) { d["enabled"] = false; }
            return d;
        }
    }

    /// <summary>
    /// A named list of steps that is run again without any AI. The same format describes a workflow of routines
    /// (every step a routine). Plain data: docs/decisions/N2-sets-clash-recipes.md.
    /// </summary>
    public sealed class RecipeDefinition
    {
        public const int CurrentFormat = 1;

        public int FormatVersion = CurrentFormat;
        public string Id;
        public string Name;
        public string Description = "";
        public string Author = "";
        /// <summary>Optional, like a routine's group; orders workflows in lists.</summary>
        public string Group = "";
        public string Created = "";
        public string Updated = "";
        /// <summary>Declared like routine parameters; a length_mm value stays in millimetres here.</summary>
        public List<RoutineParameter> Parameters = new List<RoutineParameter>();
        public List<RecipeStep> Steps = new List<RecipeStep>();
    }

    /// <summary>A problem with a recipe or its store, to show as a message.</summary>
    public sealed class RecipeException : Exception
    {
        public RecipeException(string message) : base(message) { }
    }
}
