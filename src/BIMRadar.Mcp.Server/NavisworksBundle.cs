using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

namespace BIMRadar.Mcp.Server
{
    /// <summary>
    /// Installs the Navisworks bundle for the chosen years: the one implementation used by the Setup wizard,
    /// install.ps1 and install-navisworks.ps1 (docs/decisions/N1e-installer.md). Only the chosen years are copied and
    /// listed in PackageContents.xml, and each year's DLLs are bound (NavisworksRetarget) to the API installed here.
    /// </summary>
    internal static class NavisworksBundle
    {
        internal const string Flag = "--install-navisworks";
        private static readonly string[] Dlls = { "BIMRadar.Mcp.Navisworks.dll", "BIMRadar.Mcp.Navisworks.Clash.dll" };

        internal static bool IsCliCall(string[] args) { return args.Length > 0 && args[0] == Flag; }

        /// <summary>
        /// --install-navisworks --source &lt;bundle&gt; --target &lt;bundle&gt; --year &lt;yyyy&gt;=&lt;Navisworks folder&gt; [--year ...]
        /// [--out &lt;file&gt;] [--quiet]. Exit codes: 0 every year installed, 1 at least one year failed, 2 bad arguments.
        /// </summary>
        internal static int Run(string[] args, TextWriter output)
        {
            string source = null, target = null;
            var years = new SortedDictionary<int, string>();
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                bool hasValue = i + 1 < args.Length;
                if (a == "--source" && hasValue) { source = args[++i]; }
                else if (a == "--target" && hasValue) { target = args[++i]; }
                else if (a == "--out" && hasValue) { i++; }
                else if (a == "--quiet") { }
                else if (a == "--year" && hasValue && TryYear(args[i + 1], out int year, out string dir)) { years[year] = dir; i++; }
                else { return Usage(output, "Unknown or incomplete option: " + a); }
            }
            if (source == null || target == null || years.Count == 0) { return Usage(output, "--source, --target and --year are required."); }

            try { return Install(source, target, years, output); }
            catch (Exception ex)
            {
                output.WriteLine("FAILED to install the Navisworks bundle: " + ex.Message);
                return 1;
            }
        }

        private static int Usage(TextWriter output, string problem)
        {
            output.WriteLine(problem);
            output.WriteLine("Usage: BIMRadar.Mcp.Server.exe " + Flag + " --source <bundle> --target <bundle> --year <yyyy>=<Navisworks folder> [...] [--out <file>] [--quiet]");
            return 2;
        }

        private static bool TryYear(string value, out int year, out string dir)
        {
            year = 0;
            dir = null;
            int eq = value.IndexOf('=');
            if (eq < 1 || !int.TryParse(value.Substring(0, eq), out year) || year < 2022 || year > 2027) { return false; }
            dir = value.Substring(eq + 1);
            return dir.Length > 0;
        }

        private static int Install(string source, string target, IDictionary<int, string> years, TextWriter output)
        {
            string manifest = Path.Combine(source, "PackageContents.xml");
            if (!File.Exists(manifest)) { output.WriteLine("FAILED: bundle not found: " + source); return 1; }

            // Built beside the target and swapped in at the end, so a failure never leaves half a bundle behind.
            string work = target + ".new";
            if (Directory.Exists(work)) { Directory.Delete(work, true); }
            Directory.CreateDirectory(work);

            var installed = new List<int>();
            foreach (var pair in years)
            {
                int major = pair.Key - 2003;
                string from = Path.Combine(source, "Contents", "v" + major);
                string to = Path.Combine(work, "Contents", "v" + major);
                string problem = CopyAndBind(from, to, pair.Value, output);
                if (problem == null)
                {
                    installed.Add(major);
                    output.WriteLine("Navisworks " + pair.Key + ": plugin bound to " + pair.Value);
                }
                else
                {
                    if (Directory.Exists(to)) { Directory.Delete(to, true); }
                    output.WriteLine("FAILED Navisworks " + pair.Key + ": " + problem);
                }
            }

            if (installed.Count == 0)
            {
                Directory.Delete(work, true);
                output.WriteLine("Nothing was installed; an existing bundle was left as it is.");
                return 1;
            }

            WriteManifest(manifest, Path.Combine(work, "PackageContents.xml"), installed);
            Swap(work, target, output);
            output.WriteLine("Navisworks bundle installed: " + target);
            return installed.Count == years.Count ? 0 : 1;
        }

        // Replaced by the tests to stand in for a folder that another program holds.
        internal static Action<string, string> MoveFolder = Directory.Move;
        internal static int RetryDelayMs = 500;

        /// <summary>
        /// Puts the new bundle in place. A virus scanner or a sync client can hold the freshly written files for a moment, and
        /// Windows then refuses to move the folder: so it is retried, then copied. The old bundle is set aside first and put back
        /// when nothing works, so a failed update never leaves Navisworks without the plugin.
        /// </summary>
        private static void Swap(string work, string target, TextWriter output)
        {
            string old = target + ".old";
            if (Directory.Exists(target))
            {
                if (Directory.Exists(old)) { Directory.Delete(old, true); }
                Retry(() => MoveFolder(target, old));
            }
            try
            {
                try { Retry(() => MoveFolder(work, target)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    output.WriteLine("The new bundle folder is in use (" + ex.GetType().Name + "); its files are copied instead.");
                    Retry(() => CopyFolder(work, target));
                }
            }
            catch (Exception)
            {
                if (Directory.Exists(old))
                {
                    if (Directory.Exists(target)) { Directory.Delete(target, true); }
                    Retry(() => MoveFolder(old, target));
                    output.WriteLine("The previous Navisworks bundle was put back.");
                }
                throw;
            }
            // Leftovers do no harm: Navisworks loads only folders whose name ends with .bundle, and the next Setup removes them.
            TryDelete(work);
            TryDelete(old);
        }

        private static void Retry(Action action)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { action(); return; }
                catch (Exception ex) when (attempt < 10 && (ex is IOException || ex is UnauthorizedAccessException)) { Thread.Sleep(RetryDelayMs); }
            }
        }

        private static void CopyFolder(string from, string to)
        {
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(file, copy, true);
            }
        }

        private static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) { Directory.Delete(dir, true); } }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private static string CopyAndBind(string from, string to, string navisworksDir, TextWriter output)
        {
            foreach (string dll in Dlls)
            {
                if (!File.Exists(Path.Combine(from, dll))) { return "the release has no " + dll + " for this year."; }
            }
            Directory.CreateDirectory(to);
            // Subfolders too: the ribbon layout is in en-US\ and the icons in Images\.
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(file, copy, true);
                // A file from a downloaded zip keeps its "from the internet" mark, which stops .NET Framework loading it.
                if (OperatingSystem.IsWindows()) { File.Delete(copy + ":Zone.Identifier"); }
            }
            foreach (string dll in Dlls)
            {
                string[] retarget = { NavisworksRetarget.Flag, Path.Combine(to, dll), "--navisworks-dir", navisworksDir };
                if (NavisworksRetarget.Run(retarget, output) != 0) { return "binding " + dll + " to the installed API failed."; }
            }
            return null;
        }

        /// <summary>PackageContents.xml with only the components of the installed versions (major = year - 2003).</summary>
        private static void WriteManifest(string source, string destination, ICollection<int> majors)
        {
            XDocument doc = XDocument.Load(source);
            foreach (XElement components in doc.Root.Elements("Components").ToList())
            {
                string module = (string)components.Element("ComponentEntry")?.Attribute("ModuleName") ?? "";
                if (!majors.Any(m => module.Contains("/v" + m + "/"))) { components.Remove(); }
            }
            doc.Save(destination);
        }
    }
}
