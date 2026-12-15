using System.Text.Json.Serialization;
using System.Windows.Media;

namespace FolderColorizer.Models;

public sealed class ColorPreset
{
    public string Name { get; set; } = string.Empty;
    public byte R { get; set; }
    public byte G { get; set; }
    public byte B { get; set; }

    [JsonIgnore]
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    [JsonIgnore]
    public string RgbColon => $"{R}:{G}:{B}";
    [JsonIgnore]
    public Color WpfColor => Color.FromRgb(R, G, B);
    [JsonIgnore]
    public SolidColorBrush Brush => new(WpfColor);

    public ColorPreset() { }

    public ColorPreset(string name, byte r, byte g, byte b)
    {
        Name = name;
        R = r;
        G = g;
        B = b;
    }

    public static ColorPreset FromColor(string name, Color color) =>
        new(name, color.R, color.G, color.B);
}

public enum ColorizeMode
{
    LuminanceTint = 0, // Matches Folder Colorizer 2 formula (0.21R + 0.71G + 0.07B)
    VibrantTint = 1    // Preserves highlights better for Windows 11 Fluent icons
}

public enum FolderIconStyle
{
    FlatModern = 0,    // Clean horizontal flat folder (modern solid look)
    FluentRounded = 1, // Rounded Windows 11 Fluent folder with soft depth
    WindowsSystem = 2  // Native Windows Shell folder icon (imageres.dll / shell32.dll)
}

public sealed class AppSettings
{
    public FolderIconStyle IconStyle { get; set; } = FolderIconStyle.FlatModern;
    public ColorizeMode ColorizeMode { get; set; } = ColorizeMode.LuminanceTint;
    public bool AutoReloadOneCommander { get; set; } = false;
}

public sealed class FolderStatusInfo
{
    public string FolderPath { get; set; } = string.Empty;
    public bool IsColored { get; set; }
    public bool IsLegacyFolderColorizer2 { get; set; }
    public string? CurrentIconResource { get; set; }
    public string? OriginalIconPath { get; set; }
    public int OriginalIconIndex { get; set; }
    public string StatusBadge => IsLegacyFolderColorizer2
        ? "Folder Colorizer 2 (Legacy)"
        : IsColored ? "Colored" : "Default";
}
