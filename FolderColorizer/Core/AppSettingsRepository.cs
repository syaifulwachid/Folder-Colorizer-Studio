using System.IO;
using System.Text.Json;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Persists user preferences (selected folder icon style and colorize mode)
/// so both the WPF UI and headless right-click context menu stay in sync.
/// </summary>
public static class AppSettingsRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string SettingsFilePath =>
        Path.Combine(FolderColorService.AppDataRoot, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                    return loaded;
            }
        }
        catch
        {
            // Fallback to defaults
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(FolderColorService.AppDataRoot);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Non-fatal
        }
    }
}
