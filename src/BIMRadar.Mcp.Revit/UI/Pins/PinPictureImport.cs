using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BIMRadar.Mcp.Shared.Pins;

namespace BIMRadar.Mcp.Revit.PinUi
{
    /// <summary>"My own picture": scales a PNG to the 16 and 32 px button images at 96 DPI, kept in the user's BIMRadar folder (the original is not needed again).</summary>
    internal static class PinPictureImport
    {
        /// <summary>Null when done (<paramref name="icon"/> is the value for the pin); otherwise a message for the person.</summary>
        internal static string Import(string path, out string icon)
        {
            icon = null;
            int width, height;
            string problem = PinImage.Check(path, out width, out height);
            if (problem != null) { return problem; }
            try
            {
                BitmapSource source;
                using (FileStream s = File.OpenRead(path))
                {
                    source = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                }
                string stem = Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(PinStore.IconFolder());
                foreach (int size in new[] { 16, 32 })
                {
                    double x, y, w, h;
                    PinImage.Fit(source.PixelWidth, source.PixelHeight, size, out x, out y, out w, out h);
                    var visual = new DrawingVisual();
                    RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                    using (DrawingContext dc = visual.RenderOpen()) { dc.DrawImage(source, new Rect(x, y, w, h)); }
                    var target = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                    target.Render(visual);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(target));
                    using (FileStream output = File.Create(Path.Combine(PinStore.IconFolder(), stem + "-" + size + ".png"))) { encoder.Save(output); }
                }
                icon = PinIcons.UserPrefix + stem;
                return null;
            }
            catch (Exception ex)
            {
                Logger.Error("pins", "Importing a button picture failed: " + ex);
                return "This picture could not be used; it may be damaged. Pick another PNG file.";
            }
        }
    }
}
