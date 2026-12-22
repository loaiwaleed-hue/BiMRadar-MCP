using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace BIMRadar.Mcp.Server
{
    /// <summary>
    /// Rewrites the version and public key token of the Navisworks assembly references inside our own plugin DLL.
    /// The plugin is compiled against our stubs (docs/decisions/N1-navisworks.md); .NET Framework only binds it to
    /// Autodesk's strong-named assembly when the reference identity matches. Patches fixed-size fields in place, so
    /// nothing in the file moves. The plugin itself is not signed.
    /// </summary>
    internal static class NavisworksRetarget
    {
        internal const string Flag = "--retarget-navisworks";
        private const string Prefix = "Autodesk.Navisworks.";

        /// <summary>Public key token of Autodesk's assemblies, as seen in their full names.</summary>
        internal const string AutodeskToken = "d85e58fa5af9b484";

        internal static bool IsCliCall(string[] args) { return args.Length > 0 && args[0] == Flag; }

        /// <summary>--retarget-navisworks &lt;plugin.dll&gt; (--navisworks-dir &lt;dir&gt; | --version a.b.c.d)</summary>
        internal static int Run(string[] args, TextWriter output)
        {
            try
            {
                if (args.Length != 4 || (args[2] != "--navisworks-dir" && args[2] != "--version"))
                {
                    output.WriteLine("Usage: " + Flag + " <plugin.dll> (--navisworks-dir <dir> | --version <a.b.c.d>)");
                    return 2;
                }
                Version version;
                byte[] token = Convert.FromHexString(AutodeskToken);
                if (args[2] == "--version")
                {
                    version = Version.Parse(args[3]);
                }
                else
                {
                    AssemblyName installed = AssemblyName.GetAssemblyName(Path.Combine(args[3], Prefix + "Api.dll"));
                    version = installed.Version;
                    token = installed.GetPublicKeyToken();
                }

                byte[] image = File.ReadAllBytes(args[1]);
                IList<string> changed = Patch(image, n => n.StartsWith(Prefix, StringComparison.Ordinal), version, token);
                if (changed.Count == 0)
                {
                    output.WriteLine("No " + Prefix + "* reference in " + args[1] + ".");
                    return 1;
                }
                File.WriteAllBytes(args[1], image);
                output.WriteLine("Retargeted " + string.Join(", ", changed) + " to " + version + ", token " + Convert.ToHexString(token).ToLowerInvariant() + ".");
                return 0;
            }
            catch (Exception ex)
            {
                output.WriteLine("Retarget failed: " + ex.Message);
                return 1;
            }
        }

        /// <summary>Patches matching AssemblyRef rows of a managed image in place; returns their names.</summary>
        internal static IList<string> Patch(byte[] image, Func<string, bool> match, Version version, byte[] token)
        {
            if (token == null || token.Length != 8) { throw new ArgumentException("The public key token must be 8 bytes."); }
            if (version == null || version.Build < 0 || version.Revision < 0) { throw new ArgumentException("The version needs four parts."); }

            var changed = new List<string>();
            var writes = new List<KeyValuePair<int, byte[]>>();
            using (var pe = new PEReader(new MemoryStream(image, false)))
            {
                MetadataReader md = pe.GetMetadataReader();
                int start = pe.PEHeaders.MetadataStartOffset;
                int table = start + md.GetTableMetadataOffset(TableIndex.AssemblyRef);
                int rowSize = md.GetTableRowSize(TableIndex.AssemblyRef);
                int blobs = start + md.GetHeapMetadataOffset(HeapIndex.Blob);

                foreach (AssemblyReferenceHandle handle in md.AssemblyReferences)
                {
                    AssemblyReference reference = md.GetAssemblyReference(handle);
                    string name = md.GetString(reference.Name);
                    if (!match(name)) { continue; }
                    if ((reference.Flags & AssemblyFlags.PublicKey) != 0 || md.GetBlobBytes(reference.PublicKeyOrToken).Length != 8)
                    {
                        throw new InvalidOperationException("The reference to " + name + " has no 8-byte public key token to replace (stubs must be public-signed).");
                    }

                    // Row layout starts with Major, Minor, Build, Revision (2 bytes each, little endian).
                    int row = table + (MetadataTokens.GetRowNumber(handle) - 1) * rowSize;
                    var v = new byte[8];
                    int[] parts = { version.Major, version.Minor, version.Build, version.Revision };
                    for (int i = 0; i < 4; i++) { BitConverter.GetBytes(checked((ushort)parts[i])).CopyTo(v, i * 2); }
                    writes.Add(new KeyValuePair<int, byte[]>(row, v));

                    // The token blob is stored as a one-byte length (8) followed by the bytes.
                    int blob = blobs + MetadataTokens.GetHeapOffset(reference.PublicKeyOrToken);
                    if (image[blob] != 8) { throw new InvalidOperationException("Unexpected metadata layout for " + name + "."); }
                    writes.Add(new KeyValuePair<int, byte[]>(blob + 1, token));
                    changed.Add(name);
                }
            }
            foreach (var w in writes) { w.Value.CopyTo(image, w.Key); }
            return changed;
        }
    }
}
