using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Fast pixel-level icon colorizer + HSV/RGB conversion utilities.
/// Implements Folder Colorizer 2's exact luminance tint (0.21R + 0.71G + 0.07B)
/// plus a Vibrant mode that preserves highlights on Windows 11 Fluent icons.
/// </summary>
public static class IconColorizer
{
    public static BitmapSource Colorize(BitmapSource source, Color targetColor, ColorizeMode mode = ColorizeMode.LuminanceTint)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        double tr = targetColor.R;
        double tg = targetColor.G;
        double tb = targetColor.B;

        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte b = pixels[i];
            byte g = pixels[i + 1];
            byte r = pixels[i + 2];
            byte a = pixels[i + 3];

            if (a == 0)
                continue;

            // Exact Folder Colorizer 2 luminance weights [SEEN]
            double luma = (0.21 * r + 0.71 * g + 0.07 * b) / 255.0;

            double outR, outG, outB;
            if (mode == ColorizeMode.LuminanceTint)
            {
                outR = luma * tr;
                outG = luma * tg;
                outB = luma * tb;
            }
            else
            {
                // Vibrant mode: boosts midtones and keeps soft white highlights
                double boosted = Math.Pow(luma, 0.85);
                double highlight = Math.Max(0.0, (luma - 0.78) / 0.22) * 55.0;
                outR = boosted * tr + highlight;
                outG = boosted * tg + highlight;
                outB = boosted * tb + highlight;
            }

            pixels[i] = (byte)Math.Clamp(outB, 0, 255);
            pixels[i + 1] = (byte)Math.Clamp(outG, 0, 255);
            pixels[i + 2] = (byte)Math.Clamp(outR, 0, 255);
            pixels[i + 3] = a;
        }

        var result = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            stride);
        result.Freeze();
        return result;
    }

    public static BitmapSource Resize(BitmapSource source, int size)
    {
        if (source.PixelWidth == size && source.PixelHeight == size)
            return source;

        // High-quality (Fant) downscale via DrawingVisual - avoids aliasing when going 256px -> 20px
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.Fant);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(source, new System.Windows.Rect(0, 0, size, size));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var normalized = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        normalized.Freeze();
        return normalized;
    }

    public static Color HsvToRgb(double hue, double saturation, double value)
    {
        hue = ((hue % 360) + 360) % 360;
        saturation = Math.Clamp(saturation, 0.0, 1.0);
        value = Math.Clamp(value, 0.0, 1.0);

        double c = value * saturation;
        double x = c * (1.0 - Math.Abs((hue / 60.0) % 2.0 - 1.0));
        double m = value - c;

        double r, g, b;
        if (hue < 60) { r = c; g = x; b = 0; }
        else if (hue < 120) { r = x; g = c; b = 0; }
        else if (hue < 180) { r = 0; g = c; b = x; }
        else if (hue < 240) { r = 0; g = x; b = c; }
        else if (hue < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }

        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    public static (double Hue, double Saturation, double Value) RgbToHsv(Color color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double hue = 0;
        if (delta > 1e-6)
        {
            if (max == r) hue = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g) hue = 60.0 * (((b - r) / delta) + 2.0);
            else hue = 60.0 * (((r - g) / delta) + 4.0);
        }
        if (hue < 0) hue += 360.0;

        double sat = max <= 1e-6 ? 0 : delta / max;
        return (hue, sat, max);
    }

    /// <summary>
    /// Suggests a friendly color name based on Euclidean RGB distance (like Folder Colorizer 2).
    /// </summary>
    public static string SuggestColorName(Color c)
    {
        var basis = new (string Name, Color Color)[]
        {
            ("Red", Color.FromRgb(231, 76, 60)),
            ("Orange", Color.FromRgb(230, 126, 34)),
            ("Amber", Color.FromRgb(241, 196, 15)),
            ("Yellow", Color.FromRgb(245, 224, 80)),
            ("Lime", Color.FromRgb(139, 195, 74)),
            ("Emerald", Color.FromRgb(46, 204, 113)),
            ("Teal", Color.FromRgb(26, 188, 156)),
            ("Cyan", Color.FromRgb(0, 188, 212)),
            ("Sky Blue", Color.FromRgb(52, 152, 219)),
            ("Blue", Color.FromRgb(41, 128, 185)),
            ("Indigo", Color.FromRgb(63, 81, 181)),
            ("Purple", Color.FromRgb(155, 89, 182)),
            ("Magenta", Color.FromRgb(233, 30, 99)),
            ("Pink", Color.FromRgb(240, 98, 146)),
            ("Brown", Color.FromRgb(141, 110, 99)),
            ("Slate", Color.FromRgb(96, 125, 139)),
            ("Gray", Color.FromRgb(149, 165, 166)),
            ("Charcoal", Color.FromRgb(52, 73, 94)),
            ("Black", Color.FromRgb(25, 25, 25)),
            ("White", Color.FromRgb(245, 245, 245))
        };

        string bestName = "Custom";
        double bestDist = double.MaxValue;
        Color bestColor = Colors.Gray;

        foreach (var item in basis)
        {
            double dr = c.R - item.Color.R;
            double dg = c.G - item.Color.G;
            double db = c.B - item.Color.B;
            double dist = Math.Sqrt(dr * dr + dg * dg + db * db);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestName = item.Name;
                bestColor = item.Color;
            }
        }

        if (bestName is "Black" or "White" || bestDist < 28)
            return bestName;

        double lumaIn = 0.21 * c.R + 0.71 * c.G + 0.07 * c.B;
        double lumaRef = 0.21 * bestColor.R + 0.71 * bestColor.G + 0.07 * bestColor.B;

        if (lumaIn > lumaRef + 35) return $"Light {bestName}";
        if (lumaIn < lumaRef - 35) return $"Dark {bestName}";
        return bestName;
    }
}
