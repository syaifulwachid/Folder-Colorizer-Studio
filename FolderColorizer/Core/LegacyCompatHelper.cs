using System.IO;
using System.Security.Cryptography;
using System.Text;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Full backward-compatibility bridge for folders and palettes created by
/// Softorino Folder Colorizer 2 (%APPDATA%\FolderColorize).
/// </summary>
public static class LegacyCompatHelper
{
    public static string LegacyRootDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderColorize");

    public static string LegacyIconsDir => Path.Combine(LegacyRootDir, "_icons");
    public static string LegacyColorsFile => Path.Combine(LegacyRootDir, "colors.txt");
    public static string LegacyOriginalIconsIndexFile => Path.Combine(LegacyIconsDir, "oi.txt");

    /// <summary>
    /// Computes the exact MD5(UTF-16LE(folderPath)) hash used by Folder Colorizer 2 for .ico naming.
    /// </summary>
    public static string ComputeLegacyFolderHash(string folderPath)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(folderPath);
        byte[] hash = MD5.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool IsLegacyIconPath(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
            return false;

        string normalized = iconPath.Trim().Trim('"');
        return normalized.Contains(@"\FolderColorize\_icons\", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith(LegacyIconsDir, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads legacy %APPDATA%\FolderColorize\colors.txt (format: Name|R:G:B).
    /// </summary>
    public static List<ColorPreset> ReadLegacyPalette()
    {
        var list = new List<ColorPreset>();
        if (!File.Exists(LegacyColorsFile))
            return list;

        try
        {
            foreach (string rawLine in File.ReadAllLines(LegacyColorsFile, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line))
                    continue;

                int pipeIdx = line.IndexOf('|');
                if (pipeIdx <= 0 || pipeIdx >= line.Length - 1)
                    continue;

                string name = line[..pipeIdx].Trim();
                string[] rgb = line[(pipeIdx + 1)..].Trim().Split(':');
                if (rgb.Length == 3 &&
                    byte.TryParse(rgb[0], out byte r) &&
                    byte.TryParse(rgb[1], out byte g) &&
                    byte.TryParse(rgb[2], out byte b))
                {
                    list.Add(new ColorPreset(name, r, g, b));
                }
            }
        }
        catch
        {
            // Ignore malformed legacy palette
        }

        return list;
    }

    /// <summary>
    /// Reads legacy %APPDATA%\FolderColorize\_icons\oi.txt (format: {folderPath}:{iconIndex}|{originalIconPath}).
    /// </summary>
    public static (string? IconPath, int IconIndex) LookupLegacyOriginalIcon(string folderPath)
    {
        if (!File.Exists(LegacyOriginalIconsIndexFile))
            return (null, 0);

        try
        {
            string normalizedTarget = folderPath.TrimEnd('\\');
            foreach (string rawLine in File.ReadAllLines(LegacyOriginalIconsIndexFile, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                int pipeIdx = line.LastIndexOf('|');
                if (pipeIdx <= 0)
                    continue;

                string left = line[..pipeIdx];
                string origPath = line[(pipeIdx + 1)..].Trim();

                // Left format is "{folderPath}:{index}" (note drive letter has a colon too, so use LastIndexOf)
                int colonIdx = left.LastIndexOf(':');
                if (colonIdx <= 1)
                    continue;

                string entryFolder = left[..colonIdx].TrimEnd('\\');
                string indexPart = left[(colonIdx + 1)..];

                if (string.Equals(entryFolder, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    _ = int.TryParse(indexPart, out int idx);
                    return (string.IsNullOrWhiteSpace(origPath) ? null : origPath, idx);
                }
            }
        }
        catch
        {
            // Ignore read errors
        }

        return (null, 0);
    }

    /// <summary>
    /// Deletes stale legacy .ico files created by Folder Colorizer 2 for a specific folder.
    /// </summary>
    public static void CleanupLegacyIconsForFolder(string folderPath, string? specificLegacyIconPath = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(specificLegacyIconPath) &&
                IsLegacyIconPath(specificLegacyIconPath) &&
                File.Exists(specificLegacyIconPath))
            {
                TryDeleteFile(specificLegacyIconPath);
            }

            if (!Directory.Exists(LegacyIconsDir))
                return;

            string hash = ComputeLegacyFolderHash(folderPath);
            string hashTrimmed = ComputeLegacyFolderHash(folderPath.TrimEnd('\\'));

            foreach (string pattern in new[] { $"{hash}*.ico", $"{hashTrimmed}*.ico" }.Distinct())
            {
                foreach (string file in Directory.GetFiles(LegacyIconsDir, pattern))
                {
                    TryDeleteFile(file);
                }
            }
        }
        catch
        {
            // Non-fatal cleanup
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch
        {
            // File may be locked briefly by Explorer
        }
    }
}
