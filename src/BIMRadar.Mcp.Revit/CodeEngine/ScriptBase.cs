using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMRadar.Mcp.Revit.Tools.Write;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// Base class of every compiled script. The user's source is the BODY of <see cref="Execute"/>: it can use
    /// <c>doc</c>, <c>uidoc</c>, <c>uiapp</c>, <c>app</c>, <c>parameters</c>, <c>Param</c> and <c>Output</c>, and may <c>return</c> a value
    /// (numbers, strings, lists, dictionaries; Revit ElementId, Element and XYZ are converted). The engine, not the script,
    /// opens the Revit transaction: a script must not start its own <c>Transaction</c> (use <c>SubTransaction</c> if it needs a nested scope).
    /// </summary>
    public abstract class ScriptBase
    {
        /// <summary>The active document.</summary>
        protected Document doc { get; private set; }

        /// <summary>The active UI document.</summary>
        protected UIDocument uidoc { get; private set; }

        /// <summary>The UI application (Revit's UIApplication).</summary>
        protected UIApplication uiapp { get; private set; }

        /// <summary>Revit's Application object (version, units, creation helpers).</summary>
        protected Autodesk.Revit.ApplicationServices.Application app { get; private set; }

        /// <summary>The routine/caller parameters: names to plain values (string, long, double, bool, list, dictionary).</summary>
        protected IDictionary<string, object> parameters { get; private set; }

        /// <summary>Text the script wants to report back (bounded).</summary>
        protected ScriptOutput Output { get; private set; }

        /// <summary>The script body.</summary>
        public abstract object Execute();

        internal void Bind(UIApplication application, IDictionary<string, object> values, ScriptOutput output)
        {
            uiapp = application;
            uidoc = application.ActiveUIDocument;
            doc = uidoc != null ? uidoc.Document : null;
            app = application.Application;
            parameters = values ?? new Dictionary<string, object>();
            Output = output;
        }

        /// <summary>A parameter value converted to T, or the fallback when it was not given.</summary>
        protected T Param<T>(string name, T fallback)
        {
            object v;
            if (parameters == null || !parameters.TryGetValue(name, out v) || v == null) { return fallback; }
            if (v is T) { return (T)v; }
            try
            {
                Type t = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
                if (t.IsEnum) { return (T)Enum.Parse(t, v.ToString(), true); }
                return (T)System.Convert.ChangeType(v, t, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                throw new ArgumentException("Parameter '" + name + "' has the value '" + v + "', which cannot be used as " + typeof(T).Name + ".");
            }
        }

        /// <summary>An ElementId from a number, the same call on every Revit year (32-bit ids before 2024, 64-bit from 2024).</summary>
        protected ElementId Id(long value)
        {
            return ElementResolver.MakeId(value);
        }
    }
}
