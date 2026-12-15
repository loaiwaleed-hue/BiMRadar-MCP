using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace BIMRadar.Mcp.Revit.RoutineUi
{
    /// <summary>
    /// The small look shared by the parameter dialog and the Manage window, built in code (no XAML, so the same source builds for net48, net8 and net10 with no extra
    /// packages). Palette: slate #203040 / #607080 / #90a0b0, blue #3080f0, yellow #f0c010, orange #e05000.
    /// </summary>
    internal static class UiTheme
    {
        internal static readonly Brush Ink = Solid(0x20, 0x30, 0x40);          // slate dark: text, headings
        internal static readonly Brush Muted = Solid(0x60, 0x70, 0x80);        // slate: secondary text
        internal static readonly Brush Line = Solid(0x90, 0xA0, 0xB0);         // light slate: borders
        internal static readonly Brush Blue = Solid(0x30, 0x80, 0xF0);         // primary action, selection
        internal static readonly Brush Yellow = Solid(0xF0, 0xC0, 0x10);       // notes
        internal static readonly Brush Orange = Solid(0xE0, 0x50, 0x00);       // problems, danger
        internal static readonly Brush Paper = Solid(0xF4, 0xF6, 0xF8);        // window background
        internal static readonly Brush White = Solid(0xFF, 0xFF, 0xFF);
        internal static readonly Brush NoteBackground = Solid(0xFD, 0xF6, 0xD8);
        internal static readonly FontFamily Font = new FontFamily("Segoe UI");
        internal static readonly FontFamily Mono = new FontFamily("Consolas");

        private static Brush Solid(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        /// <summary>Window with the shared look. Owner is Revit's main window so the dialog stays on top of Revit and not of other programs.</summary>
        internal static void StyleWindow(Window w, IntPtr owner, string title)
        {
            w.Title = title;
            w.Background = Paper;
            w.FontFamily = Font;
            w.FontSize = 13;
            w.Foreground = Ink;
            w.ShowInTaskbar = false;
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (owner != IntPtr.Zero)
            {
                new WindowInteropHelper(w).Owner = owner;
            }
        }

        internal static Button MakeButton(string text, bool primary, double minWidth)
        {
            var b = new Button
            {
                Content = text,
                MinWidth = minWidth,
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(4, 0, 0, 0),
                Background = primary ? Blue : White,
                Foreground = primary ? White : Ink,
                BorderBrush = primary ? Blue : Line,
                BorderThickness = new Thickness(1),
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal
            };
            return b;
        }

        internal static TextBlock Label(string text)
        {
            return new TextBlock { Text = text, Foreground = Muted, Margin = new Thickness(0, 0, 0, 2), TextWrapping = TextWrapping.Wrap };
        }

        internal static TextBox MakeBox(bool multiline, bool mono)
        {
            var t = new TextBox
            {
                Background = White,
                BorderBrush = Line,
                Foreground = Ink,
                Padding = new Thickness(4, 3, 4, 3),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (mono) { t.FontFamily = Mono; t.FontSize = 12.5; }
            if (multiline)
            {
                t.AcceptsReturn = true;
                t.TextWrapping = TextWrapping.NoWrap;
                t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                t.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                t.VerticalContentAlignment = VerticalAlignment.Top;
            }
            return t;
        }
    }
}
