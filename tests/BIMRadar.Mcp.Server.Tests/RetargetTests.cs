using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static void RegisterRetarget()
        {
            Add("retarget: version and token of matching references are rewritten, others are untouched", () =>
            {
                // Any managed assembly with a strong-named reference will do: this test assembly itself.
                byte[] image = File.ReadAllBytes(typeof(Program).Assembly.Location);
                byte[] original = (byte[])image.Clone();
                byte[] token = { 1, 2, 3, 4, 5, 6, 7, 8 };
                var changed = NavisworksRetarget.Patch(image, n => n == "System.Runtime", new Version(22, 1, 2, 3), token);
                Equal(1, changed.Count, "one reference");

                using (var pe = new PEReader(new MemoryStream(image)))
                {
                    var md = pe.GetMetadataReader();
                    var refs = md.AssemblyReferences.Select(md.GetAssemblyReference).ToList();
                    var target = refs.First(r => md.GetString(r.Name) == "System.Runtime");
                    Equal("22.1.2.3", target.Version.ToString(), "version");
                    Equal("0102030405060708", Convert.ToHexString(md.GetBlobBytes(target.PublicKeyOrToken)), "token");
                    True(refs.Where(r => md.GetString(r.Name) != "System.Runtime").All(r => r.Version.Major != 22), "other versions untouched");
                }
                Equal(original.Length, image.Length, "size unchanged");
            });

            Add("retarget: no matching reference leaves the file alone; bad arguments fail", () =>
            {
                string copy = Path.Combine(Path.GetTempPath(), "bimradar-retarget-" + Guid.NewGuid().ToString("N") + ".dll");
                File.Copy(typeof(Program).Assembly.Location, copy);
                try
                {
                    var before = File.ReadAllBytes(copy);
                    var text = new StringWriter();
                    Equal(1, NavisworksRetarget.Run(new[] { NavisworksRetarget.Flag, copy, "--version", "22.0.0.0" }, text), "no ref");
                    True(before.SequenceEqual(File.ReadAllBytes(copy)), "unchanged");
                    Equal(2, NavisworksRetarget.Run(new[] { NavisworksRetarget.Flag, copy }, new StringWriter()), "usage");
                    Equal(1, NavisworksRetarget.Run(new[] { NavisworksRetarget.Flag, copy, "--navisworks-dir", "no-such-dir" }, new StringWriter()), "no install");
                }
                finally { File.Delete(copy); }
            });
        }
    }
}
