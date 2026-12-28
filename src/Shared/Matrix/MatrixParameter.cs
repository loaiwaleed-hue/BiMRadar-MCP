using System;
using System.Security.Cryptography;
using System.Text;

namespace BIMRadar.Mcp.Shared.Matrix
{
    /// <summary>The optional shared parameter that carries the matrix codes in Revit models.</summary>
    public static class MatrixParameter
    {
        /// <summary>Used when neither the matrix nor the user names one.</summary>
        public const string DefaultName = "Clash_Code";
        /// <summary>The name used before; models filled with it are still found.</summary>
        public const string OldName = "BIMRadar_Clash_Code";

        // Never change this value: it decides which GUID a parameter name gets, in every model already filled.
        private static readonly Guid Namespace = new Guid("6d2f7a54-0b1e-4c1c-9a7d-3f6f0f6f2c81");

        /// <summary>
        /// The GUID of the shared parameter of this name: the same on every PC and in every model, without a file to pass
        /// around (RFC 4122, version 5).
        /// </summary>
        public static Guid GuidOf(string name)
        {
            byte[] space = Swap(Namespace.ToByteArray()), text = Encoding.UTF8.GetBytes(name.Trim());
            var all = new byte[space.Length + text.Length];
            space.CopyTo(all, 0);
            text.CopyTo(all, space.Length);
            byte[] hash;
            using (SHA1 sha = SHA1.Create()) { hash = sha.ComputeHash(all); }
            var g = new byte[16];
            Array.Copy(hash, g, 16);
            g[6] = (byte)((g[6] & 0x0F) | 0x50);
            g[8] = (byte)((g[8] & 0x3F) | 0x80);
            return new Guid(Swap(g));
        }

        /// <summary>Between .NET's byte order and the one of the RFC.</summary>
        private static byte[] Swap(byte[] g)
        {
            Array.Reverse(g, 0, 4);
            Array.Reverse(g, 4, 2);
            Array.Reverse(g, 6, 2);
            return g;
        }

        /// <summary>Why Revit would refuse this parameter name; null when it is fine.</summary>
        public static string Problem(string name)
        {
            string s = (name ?? "").Trim();
            if (s.Length == 0) { return "Give the parameter a name."; }
            if (s.Length > 100) { return "The parameter name is too long."; }
            return s.IndexOfAny("\\:{}[]|;<>?`~\t\r\n".ToCharArray()) >= 0 ? "A parameter name cannot contain \\ : { } [ ] | ; < > ? ` ~" : null;
        }
    }
}
