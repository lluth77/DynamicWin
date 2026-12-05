using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

static class Palette
{
    public static readonly Color Default = Color.FromRgb(0x64, 0xD2, 0xFF);

    /// <summary>Яркий «акцентный» цвет обложки (взвешено по насыщенности).</summary>
    public static Color Dominant(BitmapSource src)
    {
        try
        {
            var scaled = new TransformedBitmap(src, new ScaleTransform(24.0 / Math.Max(1, src.PixelWidth), 24.0 / Math.Max(1, src.PixelHeight)));
            var conv = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight;
            var px = new byte[w * h * 4];
            conv.CopyPixels(px, w * 4, 0);
            double R = 0, G = 0, B = 0, W = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i], g = px[i + 1], r = px[i + 2];
                double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                double sat = mx < 1 ? 0 : (mx - mn) / mx;
                double wt = 0.05 + sat * sat * (mx / 255.0);
                R += r * wt; G += g * wt; B += b * wt; W += wt;
            }
            if (W <= 0) return Default;
            double rr = R / W, gg = G / W, bb = B / W;
            double m = Math.Max(rr, Math.Max(gg, bb));
            if (m < 8) return Default;
            double k = Math.Min(230.0 / m, 2.4);
            return Color.FromRgb((byte)Math.Min(255, rr * k), (byte)Math.Min(255, gg * k), (byte)Math.Min(255, bb * k));
        }
        catch { return Default; }
    }

    /// <summary>Стабильный приятный цвет для аватара по имени приложения.</summary>
    public static Color Avatar(string name)
    {
        int hash = 17;
        foreach (char ch in name) hash = hash * 31 + ch;
        double hue = Math.Abs(hash % 360);
        return Hsv(hue, 0.55, 0.78);
    }

    static Color Hsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
        double r, g, b;
        if (h < 60) (r, g, b) = (c, x, 0);
        else if (h < 120) (r, g, b) = (x, c, 0);
        else if (h < 180) (r, g, b) = (0, c, x);
        else if (h < 240) (r, g, b) = (0, x, c);
        else if (h < 300) (r, g, b) = (x, 0, c);
        else (r, g, b) = (c, 0, x);
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
