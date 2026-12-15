using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
#if R25_OR_GREATER
using System.Runtime.Loader;
#endif

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>
    /// The shared code engine: compiles C# against the running Revit's API and runs it. It knows nothing about MCP, so
    /// run_code and the routines of T9/T10 (which re-run saved code with no AI) use exactly the same two calls:
    /// <code>
    /// CompileResult c = ScriptEngine.Compile(source);                       // cached by hash
    /// if (c.Success) RunResult r = ScriptEngine.Run(c.Script, uiapp, parameters);
    /// </code>
    /// Run does not open a transaction: the caller decides (the run_code tool and the routine runner open one undo step
    /// around it). Run and Compile must be called on Revit's API thread, except that Compile alone may also run on a
    /// background thread (it never touches the Revit API), which the warm-up does.
    /// </summary>
    public static class ScriptEngine
    {
        /// <summary>Part of every cache key. Bump it when the compiler package (Roslyn) or the engine's output changes.</summary>
        public const string EngineVersion = "1+roslyn4.8";

        public const int MaxSourceChars = 200000;
        private const int MaxMemoryEntries = 32;
        private const int MaxDiskEntries = 300;

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, CompiledScript> Cache = new Dictionary<string, CompiledScript>(StringComparer.Ordinal);
        private static bool _pruned;
        private static int _warmStarted;
        private static string _apiFingerprint;

#if R22
        internal const string BuildYear = "2022";
#elif R23
        internal const string BuildYear = "2023";
#elif R24
        internal const string BuildYear = "2024";
#elif R25
        internal const string BuildYear = "2025";
#elif R26
        internal const string BuildYear = "2026";
#else
        internal const string BuildYear = "2027";
#endif

        /// <summary>%LOCALAPPDATA%\BIMRadar\Mcp\cache\code</summary>
        public static string CacheDirectory
        {
            get { return Path.Combine(Logger.DataDir, "cache", "code"); }
        }

        // ------------------------------------------------------------------ compile

        /// <summary>
        /// Compiles the source (a method body, see <see cref="ScriptBase"/>). Looks in memory, then in the disk cache,
        /// then compiles. Compile errors come back in the result, with line and column in the user's own text.
        /// Throws only when the compiler itself cannot be loaded.
        /// </summary>
        public static CompileResult Compile(string source)
        {
            var sw = Stopwatch.StartNew();
            string normalized = ScriptTemplate.Normalize(source);
            var result = new CompileResult();

            if (normalized.Trim().Length == 0)
            {
                result.Errors.Add(new ScriptDiagnostic { IsError = true, Id = "BIM0001", Message = "The script is empty." });
                return result;
            }
            if (normalized.Length > MaxSourceChars)
            {
                result.Errors.Add(new ScriptDiagnostic { IsError = true, Id = "BIM0002", Message = "The script is " + normalized.Length + " characters; the limit is " + MaxSourceChars + "." });
                return result;
            }

            WrappedScript wrapped = ScriptTemplate.Wrap(normalized);
            string hash = CodeCacheKey.SourceHash(normalized);
            string key = CodeCacheKey.Compute(normalized, BuildYear, EngineVersion, ApiFingerprint());

            lock (Gate)
            {
                CompiledScript cached;
                if (Cache.TryGetValue(key, out cached))
                {
                    cached.LastUsedUtc = DateTime.UtcNow;
                    return Done(result, cached, CacheSource.Memory, sw);
                }

                string dllPath = Path.Combine(CacheDirectory, key + ".dll");
                string pdbPath = Path.Combine(CacheDirectory, key + ".pdb");
                if (File.Exists(dllPath))
                {
                    try
                    {
                        byte[] dllBytes = File.ReadAllBytes(dllPath);
                        byte[] pdbBytes = File.Exists(pdbPath) ? File.ReadAllBytes(pdbPath) : null;
                        CompiledScript fromDisk = Load(key, hash, normalized, wrapped, dllBytes, pdbBytes, dllPath, CacheSource.Disk);
                        Remember(key, fromDisk);
                        return Done(result, fromDisk, CacheSource.Disk, sw);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error("code", "Cached assembly " + dllPath + " could not be used (" + ex.GetType().Name + ": " + ex.Message + "); compiling again.");
                    }
                }

                byte[] dll, pdb;
                string[] lines = RoslynHost.Compile(wrapped.Text, CodeCacheKey.AssemblyName(key), ReferenceSet.Get(), out dll, out pdb);
                DiagnosticMapper.Parse(lines, wrapped, normalized, result.Errors, result.Warnings);
                if (dll == null || result.Errors.Count > 0)
                {
                    if (result.Errors.Count == 0)
                    {
                        result.Errors.Add(new ScriptDiagnostic { IsError = true, Id = "BIM0003", Message = "The compiler produced no assembly and gave no error." });
                    }
                    result.Milliseconds = sw.ElapsedMilliseconds;
                    return result;
                }

                string writtenPath = WriteDisk(key, dll, pdb);
                CompiledScript compiled = Load(key, hash, normalized, wrapped, dll, pdb, writtenPath, CacheSource.Compiled);
                foreach (ScriptDiagnostic w in result.Warnings) { compiled.Warnings.Add(w); }
                Remember(key, compiled);
                return Done(result, compiled, CacheSource.Compiled, sw);
            }
        }

        private static CompileResult Done(CompileResult result, CompiledScript script, CacheSource source, Stopwatch sw)
        {
            result.Success = true;
            result.Script = script;
            result.Source = source;
            result.Milliseconds = sw.ElapsedMilliseconds;
            if (source == CacheSource.Compiled) { script.CompileMilliseconds = result.Milliseconds; }
            script.Source = source;
            foreach (ScriptDiagnostic w in script.Warnings)
            {
                if (!result.Warnings.Contains(w)) { result.Warnings.Add(w); }
            }
            return result;
        }

        /// <summary>
        /// Compiles a trivial script on a background thread so Roslyn is loaded and warm before the first real call.
        /// Safe to call many times; only the first call does anything. It never touches the Revit API.
        /// </summary>
        public static void WarmUpInBackground()
        {
            if (Interlocked.Exchange(ref _warmStarted, 1) == 1) { return; }
            Task.Run(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    CompileResult r = Compile("return null; // BIMRadar warm-up");
                    Logger.Info("code", "Code engine warm-up: " + (r.Success ? "ok" : "failed") + " in " + sw.ElapsedMilliseconds + " ms.");
                }
                catch (Exception ex)
                {
                    Logger.Error("code", "Code engine warm-up failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            });
        }

        /// <summary>Drops the in-memory cache (the files on disk stay). For tests and for "clear cache" commands.</summary>
        public static void ClearMemoryCache()
        {
            lock (Gate)
            {
                foreach (CompiledScript s in Cache.Values) { Release(s); }
                Cache.Clear();
            }
        }

        private static string ApiFingerprint()
        {
            if (_apiFingerprint != null) { return _apiFingerprint; }
            string fp;
            try
            {
                Assembly api = typeof(Document).Assembly;
                fp = api.GetName().Version.ToString();
                string loc = api.Location;
                if (!string.IsNullOrEmpty(loc)) { fp += "/" + FileVersionInfo.GetVersionInfo(loc).FileVersion; }
            }
            catch (Exception) { fp = "unknown"; }
            _apiFingerprint = fp;
            return fp;
        }

        // ------------------------------------------------------------------ cache and loading

        private static void Remember(string key, CompiledScript script)
        {
            script.Key = key;
            script.LastUsedUtc = DateTime.UtcNow;
            Cache[key] = script;
            while (Cache.Count > MaxMemoryEntries)
            {
                string oldest = null;
                DateTime oldestTime = DateTime.MaxValue;
                foreach (KeyValuePair<string, CompiledScript> kv in Cache)
                {
                    if (kv.Value.LastUsedUtc < oldestTime) { oldestTime = kv.Value.LastUsedUtc; oldest = kv.Key; }
                }
                if (oldest == null) { break; }
                Release(Cache[oldest]);
                Cache.Remove(oldest);
            }
        }

        private static void Release(CompiledScript script)
        {
#if R25_OR_GREATER
            var alc = script.LoadContext as AssemblyLoadContext;
            if (alc != null) { try { alc.Unload(); } catch (Exception) { } }
#endif
        }

        /// <summary>Writes key.dll / key.pdb (temp name, then move) and returns the dll path; null when the disk is not writable.</summary>
        private static string WriteDisk(string key, byte[] dll, byte[] pdb)
        {
            try
            {
                string dir = CacheDirectory;
                Directory.CreateDirectory(dir);
                if (!_pruned) { _pruned = true; Prune(dir); }
                string dllPath = Path.Combine(dir, key + ".dll");
                string pdbPath = Path.Combine(dir, key + ".pdb");
                if (File.Exists(dllPath)) { return dllPath; }
                string tag = Guid.NewGuid().ToString("N");
                if (pdb != null)
                {
                    string tmpPdb = pdbPath + "." + tag + ".tmp";
                    File.WriteAllBytes(tmpPdb, pdb);
                    if (!File.Exists(pdbPath)) { File.Move(tmpPdb, pdbPath); } else { File.Delete(tmpPdb); }
                }
                string tmp = dllPath + "." + tag + ".tmp";
                File.WriteAllBytes(tmp, dll);
                if (!File.Exists(dllPath)) { File.Move(tmp, dllPath); } else { File.Delete(tmp); }
                return dllPath;
            }
            catch (Exception ex)
            {
                Logger.Error("code", "Disk cache not written (" + ex.GetType().Name + ": " + ex.Message + "); the script still runs from memory.");
                return null;
            }
        }

        private static void Prune(string dir)
        {
            try
            {
                var files = new List<FileInfo>(new DirectoryInfo(dir).GetFiles("*.dll"));
                files.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                for (int i = 0; i < files.Count; i++)
                {
                    bool old = files[i].LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30);
                    if (i < MaxDiskEntries && !old) { continue; }
                    try
                    {
                        files[i].Delete();
                        string pdb = Path.ChangeExtension(files[i].FullName, ".pdb");
                        if (File.Exists(pdb)) { File.Delete(pdb); }
                    }
                    catch (Exception) { /* in use by another Revit session: leave it */ }
                }
            }
            catch (Exception) { /* pruning is housekeeping only */ }
        }

#if R25_OR_GREATER
        /// <summary>
        /// A script's own load context: collectible, so a script that leaves the cache can be unloaded. It resolves the add-in
        /// (the script's base class) from whatever context Revit loaded the add-in into, and everything else from the default context.
        /// </summary>
        private sealed class ScriptLoadContext : AssemblyLoadContext
        {
            private readonly Assembly _host = typeof(ScriptEngine).Assembly;

            internal ScriptLoadContext(string name) : base(name, true) { }

            protected override Assembly Load(AssemblyName name)
            {
                if (string.Equals(name.Name, _host.GetName().Name, StringComparison.OrdinalIgnoreCase)) { return _host; }
                AssemblyLoadContext hostContext = AssemblyLoadContext.GetLoadContext(_host);
                if (hostContext != null && hostContext != AssemblyLoadContext.Default)
                {
                    try { return hostContext.LoadFromAssemblyName(name); } catch (Exception) { }
                }
                return null;
            }
        }
#endif

        private static CompiledScript Load(string key, string hash, string normalized, WrappedScript wrapped, byte[] dll, byte[] pdb, string dllPath, CacheSource source)
        {
            Assembly asm;
            object context = null;
#if R25_OR_GREATER
            var alc = new ScriptLoadContext(CodeCacheKey.AssemblyName(key));
            using (var peStream = new MemoryStream(dll))
            {
                if (pdb != null)
                {
                    using (var pdbStream = new MemoryStream(pdb)) { asm = alc.LoadFromStream(peStream, pdbStream); }
                }
                else
                {
                    asm = alc.LoadFromStream(peStream);
                }
            }
            context = alc;
#else
            // .NET Framework has no unloadable context. Loading from the cache file lets stack traces find the pdb next to it.
            asm = dllPath != null ? Assembly.LoadFrom(dllPath) : Assembly.Load(dll, pdb);
#endif
            Type type = asm.GetType(ScriptTemplate.FullTypeName, false);
            if (type == null) { throw new InvalidOperationException("The compiled script has no " + ScriptTemplate.FullTypeName + " class."); }
            if (!typeof(ScriptBase).IsAssignableFrom(type))
            {
                throw new InvalidOperationException("The compiled script's base class is not this add-in's ScriptBase (two copies of BIMRadar.Mcp.Revit.dll are loaded). See docs/decisions/T8-code-engine.md, load isolation.");
            }
            return new CompiledScript
            {
                Key = key, SourceHash = hash, UserSource = normalized, Assembly = asm, ScriptType = type, Template = wrapped, Source = source, LoadContext = context
            };
        }

        // ------------------------------------------------------------------ run

        /// <summary>
        /// Runs a compiled script on the calling thread (must be Revit's API thread). Never throws for a failing script:
        /// the exception is described in the result with the line in the user's source. No transaction is opened here.
        /// </summary>
        public static RunResult Run(CompiledScript compiled, UIApplication app, IDictionary<string, object> parameters, RunOptions options)
        {
            if (compiled == null) { throw new ArgumentNullException("compiled"); }
            if (app == null) { throw new ArgumentNullException("app"); }
            if (options == null) { options = new RunOptions(); }

            var output = new ScriptOutput { Converter = RevitValueConverter.Instance };
            var result = new RunResult();
            var sw = Stopwatch.StartNew();
            try
            {
                var script = (ScriptBase)Activator.CreateInstance(compiled.ScriptType);
                script.Bind(app, parameters, output);
                object value = script.Execute();
                ShapedValue shaped = ResultShaper.Shape(value, RevitValueConverter.Instance, options.Limits);
                result.Value = shaped.Value;
                result.ValueTruncated = shaped.Truncated;
                result.Success = true;
            }
            catch (Exception ex)
            {
                DiagnosticMapper.DescribeException(ex, compiled.Assembly, compiled.Template, compiled.UserSource, result);
            }
            result.Milliseconds = sw.ElapsedMilliseconds;
            result.Output = output.Text;
            result.OutputTruncated = output.Truncated;
            compiled.LastUsedUtc = DateTime.UtcNow;
            return result;
        }

        public static RunResult Run(CompiledScript compiled, UIApplication app, IDictionary<string, object> parameters)
        {
            return Run(compiled, app, parameters, null);
        }
    }
}
