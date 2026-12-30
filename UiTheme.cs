using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DoubaoUsageMonitor;

public sealed class UiPalette
{
    public bool Dark;
    public Color PillBg, PillBgHover, PillBorder, Text, TextMuted, TextDim;
    public Color Accent, Warn, Danger, Track, PanelBg, PanelBorder, HoverFill;
    public Color Seg1, Seg2, Seg3, Seg4;
    public SolidColorBrush Brush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static UiPalette For(bool dark)
    {
        if (dark)
        {
            return new UiPalette
            {
                Dark = true,
                PillBg = Color.FromArgb(0xCC, 0x24, 0x25, 0x28),
                PillBgHover = Color.FromArgb(0xF0, 0x2F, 0x31, 0x36),
                PillBorder = Color.FromArgb(0x2B, 0xFF, 0xFF, 0xFF),
                Text = Color.FromRgb(0xF0, 0xF2, 0xF5),
                TextMuted = Color.FromRgb(0xA8, 0xAD, 0xB5),
                TextDim = Color.FromRgb(0x80, 0x86, 0x8F),
                Accent = Color.FromRgb(0x5A, 0xA2, 0xFF),
                Warn = Color.FromRgb(0xF5, 0xA5, 0x24),
                Danger = Color.FromRgb(0xFF, 0x60, 0x60),
                Track = Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF),
                PanelBg = Color.FromArgb(0xF7, 0x23, 0x24, 0x27),
                PanelBorder = Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF),
                HoverFill = Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF),
                Seg1 = Color.FromRgb(0x2C, 0x62, 0xF0),
                Seg2 = Color.FromRgb(0x3D, 0x7B, 0xF7),
                Seg3 = Color.FromRgb(0x5C, 0x9B, 0xFF),
                Seg4 = Color.FromRgb(0xA9, 0xC7, 0xFF),
            };
        }
        return new UiPalette
        {
            Dark = false,
            PillBg = Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF),
            PillBgHover = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
            PillBorder = Color.FromArgb(0x26, 0x00, 0x00, 0x00),
            Text = Color.FromRgb(0x1F, 0x23, 0x29),
            TextMuted = Color.FromRgb(0x5F, 0x67, 0x73),
            TextDim = Color.FromRgb(0x8A, 0x92, 0x9E),
            Accent = Color.FromRgb(0x2F, 0x6B, 0xFF),
            Warn = Color.FromRgb(0xD9, 0x7A, 0x00),
            Danger = Color.FromRgb(0xE0, 0x3B, 0x3B),
            Track = Color.FromArgb(0x22, 0x00, 0x00, 0x00),
            PanelBg = Color.FromArgb(0xF9, 0xFF, 0xFF, 0xFF),
            PanelBorder = Color.FromArgb(0x1F, 0x00, 0x00, 0x00),
            HoverFill = Color.FromArgb(0x0F, 0x00, 0x00, 0x00),
            Seg1 = Color.FromRgb(0x2F, 0x6B, 0xFF),
            Seg2 = Color.FromRgb(0x58, 0x8A, 0xFF),
            Seg3 = Color.FromRgb(0x83, 0xAF, 0xFF),
            Seg4 = Color.FromRgb(0xB8, 0xD2, 0xFF),
        };
    }
}