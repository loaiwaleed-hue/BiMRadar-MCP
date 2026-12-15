using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// The assembly files a script is compiled against: the running Revit's own RevitAPI and RevitAPIUI (taken from the
    /// loaded assemblies, with the Revit install folder as fallback), this add-in (the script base class) and the .NET
    /// libraries of the runtime Revit is using. One file per assembly name.
    /// </summary>
    internal static class ReferenceSet
    {
        private static readonly object Gate = new object();
        private static string[] _cached;

        internal static string[] Get()
        {
            lock (Gate)
            {
                if (_cached == null) { _cached = Build(); }
                return _cached;
            }
        }

        private static string[] Build()
        {
            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string ownDir = RoslynHost.AddInFolder;
            string hostPath = typeof(ReferenceSet).Assembly.Location;

            // 1. Revit itself and this add-in
            AddAssembly(byName, typeof(Document).Assembly);
            AddAssembly(byName, typeof(UIApplication).Assembly);
            AddAssembly(byName, typeof(ReferenceSet).Assembly);
            string installDir = AppDomain.CurrentDomain.BaseDirectory;
            AddFile(byName, Path.Combine(installDir, "RevitAPI.dll"));
            AddFile(byName, Path.Combine(installDir, "RevitAPIUI.dll"));

            // 2. the runtime's libraries
#if R25_OR_GREATER
            string tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
            if (!string.IsNullOrEmpty(tpa))
            {
                foreach (string path in tpa.Split(Path.PathSeparator))
                {
                    if (IsFrameworkName(Path.GetFileNameWithoutExtension(path))) { AddFile(byName, path); }
                }
            }
#else
            string runtimeDir = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
            foreach (string n in new[]
            {
                "mscorlib", "System", "System.Core", "System.Xml", "System.Xml.Linq", "System.Data", "System.Drawing",
                "System.Windows.Forms", "System.Numerics", "System.IO.Compression", "System.IO.Compression.FileSystem",
                "System.Runtime.Serialization", "System.Net.Http", "Microsoft.CSharp"
            })
            {
                AddFile(byName, Path.Combine(runtimeDir, n + ".dll"));
            }
#endif

            // 3. other libraries Revit has loaded that a script may use (WPF, netstandard facade ...), never our own Roslyn copies
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic) { continue; }
                string loc;
                try { loc = a.Location; } catch (Exception) { continue; }
                if (string.IsNullOrEmpty(loc)) { continue; }
                if (loc.StartsWith(ownDir, StringComparison.OrdinalIgnoreCase) && !string.Equals(loc, hostPath, StringComparison.OrdinalIgnoreCase)) { continue; }
                string name = a.GetName().Name;
                if (IsFrameworkName(name) || name == "AdWindows" || name == "UIFramework" || name == "RevitAPIIFC" || name == "RevitAPIMacros")
                {
                    AddFile(byName, loc);
                }
            }

            var list = new List<string>(byName.Values);
            if (!byName.ContainsKey("RevitAPI") || !byName.ContainsKey("RevitAPIUI"))
            {
                throw new InvalidOperationException("RevitAPI.dll / RevitAPIUI.dll could not be located for compiling (looked at the loaded assemblies and " + installDir + ").");
            }
            return list.ToArray();
        }

        private static bool IsFrameworkName(string name)
        {
            if (string.IsNullOrEmpty(name)) { return false; }
            return name.StartsWith("System", StringComparison.Ordinal) || name == "mscorlib" || name == "netstandard"
                || name == "Microsoft.CSharp" || name.StartsWith("Microsoft.Win32", StringComparison.Ordinal)
                || name == "WindowsBase" || name.StartsWith("Presentation", StringComparison.Ordinal);
        }

        private static void AddAssembly(Dictionary<string, string> map, Assembly a)
        {
            string loc = null;
            try { loc = a.Location; } catch (Exception) { }
            AddFile(map, loc);
        }

        private static void AddFile(Dictionary<string, string> map, string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { return; }
            string name = Path.GetFileNameWithoutExtension(path);
            if (!map.ContainsKey(name)) { map[name] = path; }
        }
    }
}
