using System;
using System.IO;

namespace BIMRadar.Mcp.Shared.Pins
{
    /// <summary>
    /// The rules for "My own picture": what is accepted and where it lands in the 16 and 32 px button images. The pixel work itself is WPF and lives in the
    /// add-in; these rules are tested without it.
    /// </summary>
    public static class PinImage
    {
        public const long MaxBytes = 5 * 1024 * 1024;
        public const int MaxSide = 4096;
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>Null when the file is a usable PNG (size read from its header); otherwise what to tell the person.</summary>
        public static string Check(string path, out int width, out int height)
        {
            width = height = 0;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists) { return "The picture file was not found."; }
                if (file.Length > MaxBytes) { return "The picture is larger than 5 MB. Pick a smaller one."; }
                var head = new byte[24];
                int read = 0;
                using (FileStream s = file.OpenRead())
                {
                    int n;
                    while (read < head.Length && (n = s.Read(head, read, head.Length - read)) > 0) { read += n; }
                }
                bool png = read == head.Length;
                for (int i = 0; png && i < Signature.Length; i++) { png = head[i] == Signature[i]; }
                png = png && head[12] == 'I' && head[13] == 'H' && head[14] == 'D' && head[15] == 'R';
                if (!png) { return "This file is not a PNG picture. Pick a .png file."; }
                width = BigEndian(head, 16);
                height = BigEndian(head, 20);
                if (width < 1 || height < 1) { return "This PNG picture is damaged."; }
                if (width > MaxSide || height > MaxSide) { return "The picture is larger than " + MaxSide + " pixels on a side. Pick a smaller one."; }
                return null;
            }
            catch (Exception ex)
            {
                return "The picture could not be read (" + ex.Message + ").";
            }
        }

        private static int BigEndian(byte[] b, int at)
        {
            return (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
        }

        /// <summary>The rectangle a picture fills inside a square of <paramref name="size"/> pixels: proportions kept, centred, the rest transparent.</summary>
        public static void Fit(int width, int height, int size, out double x, out double y, out double w, out double h)
        {
            double scale = Math.Min((double)size / width, (double)size / height);
            w = Math.Max(1.0, Math.Round(width * scale));
            h = Math.Max(1.0, Math.Round(height * scale));
            x = Math.Floor((size - w) / 2);
            y = Math.Floor((size - h) / 2);
        }
    }
}
