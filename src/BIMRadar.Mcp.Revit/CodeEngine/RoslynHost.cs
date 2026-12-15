using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
#if R25_OR_GREATER
using System.Runtime.Loader;
#endif

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// Finds and loads the compiler (BIMRadar.Mcp.Roslyn.dll and the Roslyn libraries beside it) in isolation, so a different
    /// Roslyn that another add-in loaded can never be mixed with ours.
    /// <list type="bullet">
    /// <item>Revit 2025 and later (.NET 8 / .NET 10): the compiler assemblies load into their own AssemblyLoadContext that
    /// resolves Roslyn only from this add-in's folder; everything else (the runtime) comes from the default context.</item>
    /// <item>Revit 2022-2024 (.NET Framework 4.8): one AppDomain, so no load context exists. The compiler is loaded by path (LoadFrom,
    /// which prefers the files beside it) and a narrow AssemblyResolve handler answers only requests that come from our own
    /// files, so other add-ins are not affected.</item>
    /// </list>
    /// Only plain .NET types (string, byte[], string[]) cross the boundary, so no Roslyn type identity is shared with Revit.
    /// </summary>
    internal static class RoslynHost
    {
        private const string ShimFile = "BIMRadar.Mcp.Roslyn.dll";
        private const string ShimType = "BIMRadar.Mcp.RoslynShim.RoslynCompiler";

        private static readonly object Gate = new object();
        private static MethodInfo _compile;
        private static string _version;
        private static string _loadError;

        /// <summary>The folder the add-in DLL was loaded from (the Roslyn files sit there too).</summary>
        internal static string AddInFolder
        {
            get
            {
                string loc = null;
                try { loc = typeof(RoslynHost).Assembly.Location; } catch (Exception) { }
                if (!string.IsNullOrEmpty(loc)) { return Path.GetDirectoryName(loc); }
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        /// <summary>Roslyn's assembly version, for the cache key and the audit log. Loads the compiler on first use.</summary>
        internal static string Version
        {
            get { Ensure(); return _version; }
        }

        /// <summary>
        /// Compiles. Returns one line per diagnostic: "E|W", id, line, column, message, separated by tab characters;
        /// assembly and pdb are null when there were errors.
        /// </summary>
        internal static string[] Compile(string source, string assemblyName, string[] references, out byte[] assembly, out byte[] pdb)
        {
            Ensure();
            var args = new object[] { source, assemblyName, references, null, null };
            object result;
            try
            {
                result = _compile.Invoke(null, args);
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException("The compiler failed: " + (ex.InnerException != null ? ex.InnerException.GetType().Name + ": " + ex.InnerException.Message : ex.Message), ex.InnerException ?? ex);
            }
            assembly = (byte[])args[3];
            pdb = (byte[])args[4];
            return (string[])result;
        }

        private static void Ensure()
        {
            lock (Gate)
            {
                if (_compile != null) { return; }
                if (_loadError != null) { throw new InvalidOperationException(_loadError); }
                try
                {
                    string shimPath = Path.Combine(AddInFolder, ShimFile);
                    if (!File.Exists(shimPath))
                    {
                        throw new FileNotFoundException("Compiler file not found: " + shimPath + ". The Roslyn files must sit in the same folder as BIMRadar.Mcp.Revit.dll; reinstall BIMRadar MCP.");
                    }
                    Assembly shim = Load(shimPath);
                    Type t = shim.GetType(ShimType, true);
                    MethodInfo compile = t.GetMethod("Compile", BindingFlags.Public | BindingFlags.Static);
                    MethodInfo version = t.GetMethod("RoslynVersion", BindingFlags.Public | BindingFlags.Static);
                    if (compile == null || version == null) { throw new MissingMethodException(ShimType + ".Compile / RoslynVersion not found."); }
                    _version = (string)version.Invoke(null, null);
                    _compile = compile;
                }
                catch (Exception ex)
                {
                    Exception root = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    _loadError = "The code compiler could not be loaded (" + root.GetType().Name + ": " + root.Message + "). "
                        + "Another add-in's copy of Roslyn or System.Collections.Immutable may be in the way; see docs/decisions/T8-code-engine.md.";
                    throw new InvalidOperationException(_loadError, ex);
                }
            }
        }

#if R25_OR_GREATER
        private sealed class RoslynLoadContext : AssemblyLoadContext
        {
            private readonly string _dir;

            internal RoslynLoadContext(string dir) : base("BIMRadar.Roslyn", false) { _dir = dir; }

            protected override Assembly Load(AssemblyName name)
            {
                // Our own files win; the runtime's assemblies are not in this folder, so null sends them to the default context.
                string file = Path.Combine(_dir, name.Name + ".dll");
                return File.Exists(file) ? LoadFromAssemblyPath(file) : null;
            }
        }

        private static Assembly Load(string shimPath)
        {
            var context = new RoslynLoadContext(Path.GetDirectoryName(shimPath));
            return context.LoadFromAssemblyPath(shimPath);
        }
#else
        private static Assembly Load(string shimPath)
        {
            string dir = Path.GetDirectoryName(shimPath);
            string hostName = typeof(RoslynHost).Assembly.GetName().Name;
            var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in System.IO.Directory.GetFiles(dir, "*.dll"))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                if (!string.Equals(n, hostName, StringComparison.OrdinalIgnoreCase)) { ours.Add(n); }
            }

            ResolveEventHandler handler = (sender, args) =>
            {
                try
                {
                    string wanted = new AssemblyName(args.Name).Name;
                    Assembly requester = args.RequestingAssembly;
                    if (requester == null) { return null; }
                    string requesterName = requester.GetName().Name;

                    // A compiled script asks for the add-in itself (its base class): hand out the copy that is already running.
                    if (string.Equals(wanted, hostName, StringComparison.OrdinalIgnoreCase) && requesterName.StartsWith("BIMRadarScript_", StringComparison.Ordinal))
                    {
                        return typeof(RoslynHost).Assembly;
                    }

                    // Only requests that come from our own compiler files are answered, never other add-ins' requests.
                    string requesterPath = null;
                    try { requesterPath = requester.Location; } catch (Exception) { }
                    bool fromUs = !string.IsNullOrEmpty(requesterPath) && requesterPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
                    if (!fromUs || !ours.Contains(wanted)) { return null; }

                    string file = Path.Combine(dir, wanted + ".dll");
                    return File.Exists(file) ? Assembly.LoadFrom(file) : null;
                }
                catch (Exception) { return null; }
            };
            AppDomain.CurrentDomain.AssemblyResolve += handler;
            return Assembly.LoadFrom(shimPath);
        }
#endif
    }
}
