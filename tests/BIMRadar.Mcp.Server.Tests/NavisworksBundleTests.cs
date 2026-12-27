using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace BIMRadar.Mcp.Server.Tests
{
    internal static partial class Program
    {
        private static void RegisterNavisworksBundle()
        {
            Add("navisworks bundle: only the chosen years are copied, listed and bound; a failed year is left out", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "bimradar-nwb-" + Guid.NewGuid().ToString("N"));
                try
                {
                    string source = Path.Combine(root, "source");
                    foreach (int major in new[] { 22, 23 })
                    {
                        string dir = Directory.CreateDirectory(Path.Combine(source, "Contents", "v" + major)).FullName;
                        File.WriteAllText(Path.Combine(dir, "BIMRadar.Mcp.Navisworks.dll"), "not an assembly");
                        File.WriteAllText(Path.Combine(dir, "BIMRadar.Mcp.Navisworks.Clash.dll"), "not an assembly");
                    }
                    string images = Directory.CreateDirectory(Path.Combine(source, "Contents", "v22", "Images")).FullName;
                    File.WriteAllText(Path.Combine(images, "start16.png"), "png");
                    File.WriteAllText(Path.Combine(source, "PackageContents.xml"),
                        "<ApplicationPackage>" +
                        "<Components><ComponentEntry ModuleName=\"./Contents/v22/BIMRadar.Mcp.Navisworks.dll\"/></Components>" +
                        "<Components><ComponentEntry ModuleName=\"./Contents/v23/BIMRadar.Mcp.Navisworks.dll\"/></Components>" +
                        "</ApplicationPackage>");
                    string target = Path.Combine(root, "plugins", "BIMRadar.Mcp.bundle");
                    Directory.CreateDirectory(target);
                    File.WriteAllText(Path.Combine(target, "old.txt"), "old");

                    // every year fails (no API to bind to): the existing bundle stays
                    var text = new StringWriter();
                    int rc = NavisworksBundle.Run(new[] { NavisworksBundle.Flag, "--source", source, "--target", target, "--year", "2025=" + root }, text);
                    Equal(1, rc, "failed year");
                    True(text.ToString().Contains("FAILED Navisworks 2025"), "says which year");
                    True(File.Exists(Path.Combine(target, "old.txt")), "old bundle kept");
                    True(!Directory.Exists(target + ".new"), "no staging folder left");

                    // a working install of 2025 only, over the old bundle
                    foreach (string dll in Directory.GetFiles(Path.Combine(source, "Contents", "v22")))
                    {
                        File.WriteAllBytes(dll, FakeAssembly("Plugin", new Version(1, 0, 0, 0), null, "Autodesk.Navisworks.Api"));
                    }
                    string api = Directory.CreateDirectory(Path.Combine(root, "Navisworks Manage 2025")).FullName;
                    File.WriteAllBytes(Path.Combine(api, "Autodesk.Navisworks.Api.dll"),
                        FakeAssembly("Autodesk.Navisworks.Api", new Version(22, 5, 1, 0), typeof(object).Assembly.GetName().GetPublicKey(), null));
                    var ok = new StringWriter();
                    Equal(0, NavisworksBundle.Run(new[] { NavisworksBundle.Flag, "--source", source, "--target", target, "--year", "2025=" + api }, ok), ok.ToString());
                    True(!File.Exists(Path.Combine(target, "old.txt")), "old bundle replaced");
                    True(!Directory.Exists(Path.Combine(target, "Contents", "v23")), "unchosen year not copied");
                    True(File.Exists(Path.Combine(target, "Contents", "v22", "Images", "start16.png")), "ribbon subfolders copied");
                    string manifest = File.ReadAllText(Path.Combine(target, "PackageContents.xml"));
                    True(manifest.Contains("/v22/") && !manifest.Contains("/v23/"), "manifest lists the chosen year only");
                    foreach (string dll in Directory.GetFiles(Path.Combine(target, "Contents", "v22")))
                    {
                        using (var pe = new PEReader(new MemoryStream(File.ReadAllBytes(dll))))
                        {
                            var md = pe.GetMetadataReader();
                            Equal("22.5.1.0", md.GetAssemblyReference(md.AssemblyReferences.Single()).Version.ToString(), "bound version");
                        }
                    }

                    // Windows refuses to move the new folder (a virus scanner holds it)
                    string[] again = { NavisworksBundle.Flag, "--source", source, "--target", target, "--year", "2025=" + api };
                    NavisworksBundle.RetryDelayMs = 0;
                    try
                    {
                        int refusals = 3;
                        NavisworksBundle.MoveFolder = (a, b) =>
                        {
                            if (a.EndsWith(".new") && refusals-- > 0) { throw new UnauthorizedAccessException("held"); }
                            Directory.Move(a, b);
                        };
                        var held = new StringWriter();
                        Equal(0, NavisworksBundle.Run(again, held), held.ToString());
                        True(!held.ToString().Contains("copied instead"), "a short hold is waited out");

                        NavisworksBundle.MoveFolder = (a, b) =>
                        {
                            if (a.EndsWith(".new")) { throw new UnauthorizedAccessException("held"); }
                            Directory.Move(a, b);
                        };
                        File.WriteAllText(Path.Combine(target, "old.txt"), "old");
                        held = new StringWriter();
                        Equal(0, NavisworksBundle.Run(again, held), held.ToString());
                        True(held.ToString().Contains("copied instead"), "a long hold falls back to a copy");
                        True(!File.Exists(Path.Combine(target, "old.txt")) && File.Exists(Path.Combine(target, "Contents", "v22", "Images", "start16.png")), "copied bundle replaces the old one");
                        True(!Directory.Exists(target + ".new") && !Directory.Exists(target + ".old"), "no leftovers");

                        // nothing works: the previous bundle comes back
                        File.WriteAllText(Path.Combine(target, "old.txt"), "old");
                        NavisworksBundle.MoveFolder = (a, b) =>
                        {
                            if (a.EndsWith(".new")) { File.WriteAllText(b, "in the way"); throw new UnauthorizedAccessException("held"); }
                            if (File.Exists(b)) { File.Delete(b); }
                            Directory.Move(a, b);
                        };
                        held = new StringWriter();
                        Equal(1, NavisworksBundle.Run(again, held), held.ToString());
                        True(File.Exists(Path.Combine(target, "old.txt")), "previous bundle put back");
                    }
                    finally
                    {
                        NavisworksBundle.MoveFolder = Directory.Move;
                        NavisworksBundle.RetryDelayMs = 500;
                    }

                    Equal(2, NavisworksBundle.Run(new[] { NavisworksBundle.Flag, "--source", source, "--target", target }, new StringWriter()), "no year");
                    Equal(2, NavisworksBundle.Run(new[] { NavisworksBundle.Flag, "--source", source, "--target", target, "--year", "2019=x" }, new StringWriter()), "bad year");
                }
                finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
            });
        }

        /// <summary>A metadata-only managed DLL, optionally with a public key or one strong-named assembly reference.</summary>
        private static byte[] FakeAssembly(string name, Version version, byte[] publicKey, string reference)
        {
            var md = new MetadataBuilder();
            md.AddModule(0, md.GetOrAddString(name + ".dll"), md.GetOrAddGuid(Guid.NewGuid()), default, default);
            md.AddAssembly(md.GetOrAddString(name), version, default,
                publicKey == null ? default : md.GetOrAddBlob(publicKey), publicKey == null ? 0 : AssemblyFlags.PublicKey, AssemblyHashAlgorithm.Sha1);
            if (reference != null)
            {
                md.AddAssemblyReference(md.GetOrAddString(reference), new Version(22, 0, 0, 0), default, md.GetOrAddBlob(new byte[8]), 0, default);
            }
            md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default,
                MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            var image = new BlobBuilder();
            new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(md), new BlobBuilder()).Serialize(image);
            return image.ToArray();
        }
    }
}
