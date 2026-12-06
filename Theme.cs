using System;
using System.Windows;
using System.Windows.Media;

namespace DynamicIsland;

static class Theme
{
    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static Color ContrastText(Color c)
    {
        double luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        return luminance >= 0.60 ? Colors.Black : Colors.White;
    }

    public static void Apply(AppSettings s)
    {
        var r = Application.Current.Resources;
        bool light = s.LightTheme;
        byte a = (byte)(Math.Clamp(s.BackgroundOpacity, 0.4, 1.0) * 255);
        Color bg = light ? Color.FromArgb(a, 0xF2, 0xF2, 0xF7) : Color.FromArgb(a, 0, 0, 0);
        Color fg = light ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White;
        Color accent = Palette.Default;
        if (s.AccentMode == "Custom")
        { try { accent = (Color)ColorConverter.ConvertFromString(s.CustomAccentHex)!; } catch { } }
        r["Accent"] = Frozen(accent);
        r["AccentText"] = Frozen(ContrastText(accent));
        r["ToggleOff"] = Frozen(light ? Color.FromRgb(0xD1, 0xD1, 0xD6) : Color.FromRgb(0x48, 0x48, 0x4A));
        r["IslandBg"] = Frozen(bg);
        r["Fg"] = Frozen(fg);
        r["FgDim"] = Frozen(Color.FromArgb(0x99, fg.R, fg.G, fg.B));
        r["Track"] = Frozen(Color.FromArgb(0x30, fg.R, fg.G, fg.B));
        r["Tile"] = Frozen(Color.FromArgb(light ? (byte)0x0E : (byte)0x0F, fg.R, fg.G, fg.B));
        r["TileOn"] = Frozen(Color.FromArgb(light ? (byte)0x22 : (byte)0x24, fg.R, fg.G, fg.B));
        r["Hair"] = Frozen(Color.FromArgb(light ? (byte)0x1C : (byte)0x1F, fg.R, fg.G, fg.B));
        r["Rim"] = Frozen(Color.FromArgb(light ? (byte)0x22 : (byte)0x2A, fg.R, fg.G, fg.B));
    }
}
