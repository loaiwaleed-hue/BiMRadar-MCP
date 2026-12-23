using System.Drawing;

namespace BIMRadar.Mcp.Navisworks.Viewer
{
    /// <summary>The BIMRadar palette and the few fonts of the panel. 9 pt is 12 px at 100 % scaling.</summary>
    internal static class PanelTheme
    {
        internal static readonly Color Back = Color.FromArgb(0x20, 0x30, 0x40);
        internal static readonly Color Card = Color.FromArgb(0x28, 0x3A, 0x4E);
        internal static readonly Color Line = Color.FromArgb(0x60, 0x70, 0x80);
        internal static readonly Color Text = Color.FromArgb(0xF0, 0xF4, 0xF8);
        internal static readonly Color Muted = Color.FromArgb(0xB0, 0xBC, 0xCA);
        internal static readonly Color Accent = Color.FromArgb(0x30, 0x80, 0xF0);
        internal static readonly Color Warning = Color.FromArgb(0xF0, 0xC0, 0x10);
        internal static readonly Color Side1 = Color.FromArgb(0xFF, 0x00, 0x00);
        internal static readonly Color Side2 = Color.FromArgb(0x00, 0xFF, 0x00);

        internal static readonly Font Body = new Font("Segoe UI", 9f);
        internal static readonly Font Bold = new Font("Segoe UI", 9f, FontStyle.Bold);
        internal static readonly Font Title = new Font("Segoe UI", 10f, FontStyle.Bold);
        internal static readonly Font Header = new Font("Segoe UI", 12f, FontStyle.Bold);

        /// <summary>The colour a priority has in the rules file ("#RRGGBB"); grey when it has none.</summary>
        internal static Color Of(string hex)
        {
            if (!Pure.ClashRuleSet.IsColor(hex)) { return Line; }
            int value = int.Parse(hex.Substring(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            return Color.FromArgb((value >> 16) & 255, (value >> 8) & 255, value & 255);
        }

        /// <summary>Readable text on that colour.</summary>
        internal static Color On(Color back) { return back.R * 299 + back.G * 587 + back.B * 114 > 140000 ? Back : Color.White; }
    }
}
