using System;
using System.Security.Cryptography;
using System.Text;

namespace BIMRadar.Mcp.Revit.CodeEngine
{
    /// <summary>Hashes used for the compiled-assembly cache and for the audit log. Pure.</summary>
    public static class CodeCacheKey
    {
        /// <summary>SHA-256 of the normalized source (UTF-8), lower-case hex. Shown in audit entries.</summary>
        public static string SourceHash(string source)
        {
            return Hex(Sha256(ScriptTemplate.Normalize(source)));
        }

        /// <summary>
        /// Cache key: SHA-256 over the source hash, the Revit year, the engine version, the template version and the
        /// Revit API fingerprint. Any of these changing gives a new key, so an old assembly is never reused for a different setup.
        /// </summary>
        public static string Compute(string source, string revitYear, string engineVersion, string apiFingerprint)
        {
            string material = "BIMRadar.Code|src=" + SourceHash(source)
                + "|year=" + (revitYear ?? "")
                + "|engine=" + (engineVersion ?? "")
                + "|template=" + ScriptTemplate.TemplateVersion
                + "|api=" + (apiFingerprint ?? "");
            return Hex(Sha256(material));
        }

        /// <summary>Assembly name for a cache key: unique per script so two scripts never clash in one process.</summary>
        public static string AssemblyName(string key)
        {
            return "BIMRadarScript_" + key.Substring(0, 16);
        }

        private static byte[] Sha256(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return sha.ComputeHash(new UTF8Encoding(false).GetBytes(text));
            }
        }

        internal static string Hex(byte[] bytes)
        {
            const string digits = "0123456789abcdef";
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) { sb.Append(digits[b >> 4]).Append(digits[b & 15]); }
            return sb.ToString();
        }
    }
}
