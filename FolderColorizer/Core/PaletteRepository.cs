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

    public static List<ColorPreset> GetDefaultPresets() =>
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
    ];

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
