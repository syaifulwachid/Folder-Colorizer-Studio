using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace FolderColorizer.Core;

/// <summary>
/// Detects OneCommander installation, manages its ExtractAllFolderIcons setting,
/// and syncs colored folder PNG icons directly to OneCommander's native
/// Resources\FolderIcons\Dark &amp; Light directories without touching built-in icons.
/// </summary>
public static class OneCommanderHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string OneCommanderRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OneCommander");

    public static string SettingsJsonPath => Path.Combine(
        OneCommanderRoot, "Settings", "OneCommanderV3.json");

    public static string FolderIconsDarkDir => Path.Combine(
        OneCommanderRoot, "Resources", "FolderIcons", "Dark");

    public static string FolderIconsLightDir => Path.Combine(
        OneCommanderRoot, "Resources", "FolderIcons", "Light");

    private static string TrackedIconsFile => Path.Combine(
        FolderColorService.AppDataRoot, "oc_icons.json");

    public static bool IsInstalled() =>
        File.Exists(SettingsJsonPath) || Directory.Exists(FolderIconsDarkDir);

    /// <summary>
    /// Exports a 64x64 PNG of the colored folder icon to OneCommander's FolderIcons\Dark and Light
    /// folders so OneCommander displays the exact same colored icon natively in List/Details view.
    /// Never overwrites OneCommander's built-in system folder icons (Documents, Desktop, etc.).
    /// </summary>
    public static void SyncFolderIcon(string folderPath, BitmapSource tintedIcon)
    {
        try
        {
            if (!IsInstalled())
                return;

            string folderName = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(folderName) ||
                folderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return;

            var tracked = LoadTrackedIcons();
            string darkPath = Path.Combine(FolderIconsDarkDir, $"{folderName}.png");
            string lightPath = Path.Combine(FolderIconsLightDir, $"{folderName}.png");

            // Never overwrite a pre-existing built-in OneCommander icon that we didn't create
            bool alreadyTracked = tracked.Contains(folderName);
            if (!alreadyTracked && (File.Exists(darkPath) || File.Exists(lightPath)))
                return;

            BitmapSource resized = IconColorizer.Resize(tintedIcon, 64);

            foreach (string themeDir in GetTargetThemeDirs())
            {
                if (!Directory.Exists(themeDir))
                    continue;

                SavePng(resized, Path.Combine(themeDir, $"{folderName}.png"));
                WriteSizeCaches(themeDir, folderName, tintedIcon);
            }

            if (tracked.Add(folderName))
                SaveTrackedIcons(tracked);
        }
        catch
        {
            // Non-fatal: never block Windows Explorer colorization if OneCommander sync fails
        }
    }

    /// <summary>
    /// Removes the synced PNG from OneCommander's FolderIcons only if it was created by this app.
    /// </summary>
    public static void RemoveFolderIcon(string folderPath)
    {
        try
        {
            string folderName = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(folderName))
                return;

            var tracked = LoadTrackedIcons();
            if (!tracked.Contains(folderName))
                return;

            string darkPath = Path.Combine(FolderIconsDarkDir, $"{folderName}.png");
            string lightPath = Path.Combine(FolderIconsLightDir, $"{folderName}.png");

            if (File.Exists(darkPath)) File.Delete(darkPath);
            if (File.Exists(lightPath)) File.Delete(lightPath);
            foreach (string themeDir in GetTargetThemeDirs())
            {
                string themePng = Path.Combine(themeDir, $"{folderName}.png");
                if (File.Exists(themePng)) File.Delete(themePng);
                DeleteSizeCaches(themeDir, folderName);
            }

            tracked.Remove(folderName);
            SaveTrackedIcons(tracked);
        }
        catch
        {
            // Non-fatal
        }
    }

    /// <summary>
    /// Restarts OneCommander cleanly so it reloads Resources\FolderIcons\Dark &amp; Light PNGs.
    /// With RestoreSession enabled in OneCommander, all tabs and named windows reopen automatically.
    /// </summary>
    public static bool ReloadIfRunning()
    {
        try
        {
            var running = Process.GetProcessesByName("OneCommander");
            if (running.Length == 0)
                return false;

            string? exePath = null;
            foreach (var proc in running)
            {
                try
                {
                    exePath ??= proc.MainModule?.FileName;
                    proc.CloseMainWindow();
                    if (!proc.WaitForExit(1800))
                    {
                        proc.Kill();
                        proc.WaitForExit(1500);
                    }
                }
                catch
                {
                    // Ignore close errors
                }
                finally
                {
                    proc.Dispose();
                }
            }

            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                Thread.Sleep(250);
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true
                });
                return true;
            }
        }
        catch
        {
            // Non-fatal
        }

        return false;
    }

    /// <summary>
    /// OneCommander builds per-size caches (Resources\FolderIcons\<Theme>\20\, \24\, ...) ONCE from the root PNGs
    /// and never refreshes them (log: "Resizing N icons completed"). If we only replace the root PNG, the list view
    /// keeps showing the stale cached size variant. So every existing numeric size folder is rewritten as well.
    /// </summary>
    private static void WriteSizeCaches(string themeDir, string folderName, BitmapSource tintedIcon)
    {
        foreach (string sizeDir in Directory.GetDirectories(themeDir))
        {
            if (!int.TryParse(Path.GetFileName(sizeDir), out int px) || px < 8 || px > 512)
                continue;

            SavePng(IconColorizer.Resize(tintedIcon, px), Path.Combine(sizeDir, $"{folderName}.png"));
        }
    }

    private static void DeleteSizeCaches(string themeDir, string folderName)
    {
        if (!Directory.Exists(themeDir))
            return;

        foreach (string sizeDir in Directory.GetDirectories(themeDir))
        {
            if (!int.TryParse(Path.GetFileName(sizeDir), out _))
                continue;

            string cached = Path.Combine(sizeDir, $"{folderName}.png");
            if (File.Exists(cached))
                File.Delete(cached);
        }
    }

    /// <summary>
    /// Pack folders OneCommander may read: the pack currently selected in Settings > Theme > "Folder icons pack"
    /// (FolderIconsTheme), plus Dark and Light so switching theme keeps the colors.
    /// </summary>
    private static IEnumerable<string> GetTargetThemeDirs()
    {
        string packsRoot = Path.GetDirectoryName(FolderIconsDarkDir)!;
        var dirs = new List<string> { FolderIconsDarkDir, FolderIconsLightDir };

        try
        {
            if (File.Exists(SettingsJsonPath))
            {
                var m = Regex.Match(File.ReadAllText(SettingsJsonPath), "\"FolderIconsTheme\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success)
                {
                    string active = Path.Combine(packsRoot, m.Groups[1].Value);
                    if (Directory.Exists(active))
                        dirs.Add(active);
                }
            }
        }
        catch { }

        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
    }

    private static void SavePng(BitmapSource source, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        encoder.Save(fs);
    }

    private static HashSet<string> LoadTrackedIcons()
    {
        try
        {
            if (File.Exists(TrackedIconsFile))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(TrackedIconsFile));
                if (list != null)
                    return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static void SaveTrackedIcons(HashSet<string> tracked)
    {
        try
        {
            Directory.CreateDirectory(FolderColorService.AppDataRoot);
            File.WriteAllText(TrackedIconsFile, JsonSerializer.Serialize(tracked.OrderBy(x => x).ToList(), JsonOptions));
        }
        catch { }
    }

    public static bool IsCustomFolderIconsEnabled()
    {
        try
        {
            if (!File.Exists(SettingsJsonPath))
                return false;

            string content = File.ReadAllText(SettingsJsonPath);
            bool extractEnabled = Regex.IsMatch(
                content,
                "\"ExtractAllFolderIcons\"\\s*:\\s*\"True\"",
                RegexOptions.IgnoreCase);
            bool windowsDefaultFolder = Regex.IsMatch(
                content,
                "\"MainFolderIcon\"\\s*:\\s*\"\"",
                RegexOptions.IgnoreCase);
            bool folderThemeEnabled = Regex.IsMatch(
                content,
                "\"FolderIconsTheme\"\\s*:\\s*\"[^\"]+\"",
                RegexOptions.IgnoreCase);

            return extractEnabled && (windowsDefaultFolder || folderThemeEnabled);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Enables ExtractAllFolderIcons in OneCommanderV3.json.
    /// If OneCommander is currently running, safely closes it before editing (so it doesn't
    /// overwrite the JSON on exit) and relaunches it immediately afterward.
    /// </summary>
    public static bool EnableCustomFolderIcons(bool restartIfRunning = true)
    {
        if (!File.Exists(SettingsJsonPath))
            return false;

        string? exePath = null;
        var running = Process.GetProcessesByName("OneCommander");

        if (running.Length > 0 && restartIfRunning)
        {
            foreach (var proc in running)
            {
                try
                {
                    exePath ??= proc.MainModule?.FileName;
                    proc.CloseMainWindow();
                    if (!proc.WaitForExit(2000))
                    {
                        proc.Kill();
                        proc.WaitForExit(2000);
                    }
                }
                catch
                {
                    // Ignore process close errors
                }
                finally
                {
                    proc.Dispose();
                }
            }

            // Brief pause to ensure OneCommander finishes flushing its settings file on exit
            Thread.Sleep(400);
        }
        else
        {
            foreach (var proc in running)
                proc.Dispose();
        }

        string content = File.ReadAllText(SettingsJsonPath);
        string updated = content;

        // Set OneCommander to native Windows folder icons mode (Folder icons pack: (Windows),
        // Override all folder icons with: Windows Default, ExtractAllFolderIcons: True)
        // so desktop.ini icons from both Folder Colorizer Studio and FTTH Pipeline Master render natively.
        if (Regex.IsMatch(updated, "\"ExtractAllFolderIcons\"\\s*:\\s*\"[^\"]*\"", RegexOptions.IgnoreCase))
        {
            updated = Regex.Replace(
                updated,
                "\"ExtractAllFolderIcons\"\\s*:\\s*\"[^\"]*\"",
                "\"ExtractAllFolderIcons\": \"True\"",
                RegexOptions.IgnoreCase);
        }

        if (Regex.IsMatch(updated, "\"MainFolderIcon\"\\s*:\\s*\"[^\"]*\"", RegexOptions.IgnoreCase))
        {
            updated = Regex.Replace(
                updated,
                "\"MainFolderIcon\"\\s*:\\s*\"[^\"]*\"",
                "\"MainFolderIcon\": \"\"",
                RegexOptions.IgnoreCase);
        }

        if (Regex.IsMatch(updated, "\"FolderIconsTheme\"\\s*:\\s*\"[^\"]*\"", RegexOptions.IgnoreCase))
        {
            updated = Regex.Replace(
                updated,
                "\"FolderIconsTheme\"\\s*:\\s*\"[^\"]*\"",
                "\"FolderIconsTheme\": \"\"",
                RegexOptions.IgnoreCase);
        }

        if (updated == content)
            return false;

        File.WriteAllText(SettingsJsonPath, updated);

        if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath) && restartIfRunning)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true
                });
            }
            catch
            {
                // Non-fatal
            }
        }

        return true;
    }
}
