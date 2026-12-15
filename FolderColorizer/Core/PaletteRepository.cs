using System.IO;
using System.Text.Json;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Persists user color presets to %APPDATA%\FolderColorizerStudio\palette.json
/// and automatically imports %APPDATA%\FolderColorize\colors.txt on first run.
/// </summary>
public static class PaletteRepository
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string PaletteFile => Path.Combine(FolderColorService.AppDataRoot, "palette.json");

    public static List<ColorPreset> GetDefaultPresets() => GetTemplate("Modern Balanced");

    public static IReadOnlyList<string> TemplateNames { get; } =
    [
        "Soft Pastel",
        "Modern Balanced",
        "Vibrant Cerah",
        "Ultra Kontras (FTTH)",
        "Lengkap (Soft → Kontras)"
    ];

    public static List<ColorPreset> GetTemplate(string templateName) => templateName switch
    {
        "Soft Pastel" =>
        [
            new("Mint Mist", 167, 232, 208),
            new("Soft Sky", 147, 197, 253),
            new("Lavender", 196, 181, 253),
            new("Peach Cream", 253, 186, 116),
            new("Rose Blush", 249, 168, 212),
            new("Butter Cream", 253, 230, 138),
            new("Sage Leaf", 134, 239, 172),
            new("Mist Slate", 203, 213, 225)
        ],
        "Vibrant Cerah" =>
        [
            new("Electric Cyan", 0, 229, 255),
            new("Vivid Lime", 57, 230, 0),
            new("Royal Azure", 0, 123, 255),
            new("Solar Amber", 255, 196, 0),
            new("Neon Orange", 255, 109, 0),
            new("Crimson", 255, 42, 75),
            new("Vivid Violet", 170, 0, 255),
            new("Hot Magenta", 255, 0, 170),
            new("Deep Teal", 0, 191, 165)
        ],
        "Ultra Kontras (FTTH)" =>
        [
            new("Solid Blue", 0, 34, 255),
            new("Solid Green", 0, 224, 0),
            new("Signal Red", 255, 0, 0),
            new("Pure Yellow", 255, 230, 0),
            new("Hyper Cyan", 0, 216, 255),
            new("Deep Purple", 140, 0, 255),
            new("Neon Pink", 255, 0, 127),
            new("Bright Orange", 255, 85, 0),
            new("Steel Dark", 71, 85, 105)
        ],
        "Lengkap (Soft → Kontras)" =>
        [
            new("Soft Sky", 147, 197, 253),
            new("Mint Mist", 167, 232, 208),
            new("Lavender", 196, 181, 253),
            new("Peach Cream", 253, 186, 116),
            new("Turquoise", 26, 188, 156),
            new("Sun Flower", 241, 196, 14),
            new("Emerald", 39, 175, 97),
            new("Carrot", 230, 127, 34),
            new("Peter River", 27, 154, 243),
            new("Electric Cyan", 0, 229, 255),
            new("Solid Green", 0, 224, 0),
            new("Solid Blue", 0, 34, 255),
            new("Signal Red", 255, 0, 0),
            new("Hot Magenta", 255, 0, 170)
        ],
        _ =>
        [
            new("Turquoise", 26, 188, 156),
            new("Sun Flower", 241, 196, 14),
            new("Emerald", 39, 175, 97),
            new("Carrot", 230, 127, 34),
            new("Peter River", 27, 154, 243),
            new("Alizarin", 231, 76, 60),
            new("Wisteria", 142, 68, 174),
            new("Rose Pink", 233, 30, 99),
            new("Slate Gray", 96, 125, 139)
        ]
    };

    public static List<ColorPreset> Load()
    {
        if (File.Exists(PaletteFile))
        {
            try
            {
                string json = File.ReadAllText(PaletteFile);
                var loaded = JsonSerializer.Deserialize<List<ColorPreset>>(json);
                if (loaded is { Count: > 0 })
                    return loaded;
            }
            catch { }
        }

        // First run: try importing legacy Folder Colorizer 2 palette automatically!
        var legacy = LegacyCompatHelper.ReadLegacyPalette();
        var initial = legacy.Count > 0 ? legacy : GetDefaultPresets();
        Save(initial);
        return initial;
    }

    public static void Save(IEnumerable<ColorPreset> presets)
    {
        Directory.CreateDirectory(FolderColorService.AppDataRoot);
        string json = JsonSerializer.Serialize(presets.ToList(), JsonOpts);
        File.WriteAllText(PaletteFile, json);
    }
}
