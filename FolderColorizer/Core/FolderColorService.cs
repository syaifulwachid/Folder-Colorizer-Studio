using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Core service for inspecting, colorizing, and restoring Windows folders.
/// Fully recognizes and upgrades/restores folders previously colored by Folder Colorizer 2.
/// </summary>
public sealed class FolderColorService
{
    public static string AppDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderColorizerStudio");

    public static string IconsDir => Path.Combine(AppDataRoot, "_icons");

    public FolderColorService()
    {
        EnsureIconsDirectory();
    }

    private static void EnsureIconsDirectory()
    {
        if (!Directory.Exists(IconsDir))
        {
            var di = Directory.CreateDirectory(IconsDir);
            di.Attributes |= FileAttributes.Hidden;
        }
    }

    /// <summary>
    /// Inspects a folder's desktop.ini and legacy metadata to determine whether it is
    /// Default, Colored by this app, or Colored by legacy Folder Colorizer 2.
    /// </summary>
    public FolderStatusInfo InspectFolder(string folderPath)
    {
        string normalized = Path.GetFullPath(folderPath).TrimEnd('\\');
        var info = new FolderStatusInfo { FolderPath = normalized };

        string desktopIni = Path.Combine(normalized, "desktop.ini");
        if (!File.Exists(desktopIni))
            return info;

        string? iconResource = ReadIniValue(desktopIni, ".ShellClassInfo", "IconResource");
        string? iconFile = ReadIniValue(desktopIni, ".ShellClassInfo", "IconFile");
        string? iconIndexStr = ReadIniValue(desktopIni, ".ShellClassInfo", "IconIndex");
        string? originalIcon = ReadIniValue(desktopIni, ".ShellClassInfo", "OriginalIcon");

        (string? currentPath, int currentIdx) = ParseIconSpec(iconResource, iconFile, iconIndexStr);
        info.CurrentIconResource = currentPath;

        bool isLegacy = LegacyCompatHelper.IsLegacyIconPath(currentPath);
        bool isOurs = IsOurIconPath(currentPath);
        bool isExternalColorizer = IsExternalColorizerIcon(currentPath);

        info.IsLegacyFolderColorizer2 = isLegacy;
        info.IsColored = isLegacy || isOurs || isExternalColorizer;

        // Resolve original icon backup:
        // 1. desktop.ini OriginalIcon={path}|{index} (used by both Folder Colorizer 2 and this app)
        if (!string.IsNullOrWhiteSpace(originalIcon))
        {
            int pipe = originalIcon.LastIndexOf('|');
            if (pipe > 0)
            {
                info.OriginalIconPath = originalIcon[..pipe].Trim();
                _ = int.TryParse(originalIcon[(pipe + 1)..], out int idx);
                info.OriginalIconIndex = idx;
            }
            else
            {
                info.OriginalIconPath = originalIcon.Trim();
            }
        }
        // 2. Fallback to Folder Colorizer 2's oi.txt index
        else if (isLegacy)
        {
            var (legacyOrigPath, legacyOrigIdx) = LegacyCompatHelper.LookupLegacyOriginalIcon(normalized);
            info.OriginalIconPath = legacyOrigPath;
            info.OriginalIconIndex = legacyOrigIdx;
        }
        // 3. If folder has a non-colorizer custom icon right now, remember it as the original!
        else if (!info.IsColored && !string.IsNullOrWhiteSpace(currentPath))
        {
            info.OriginalIconPath = currentPath;
            info.OriginalIconIndex = currentIdx;
        }

        return info;
    }

    /// <summary>
    /// Applies a color to the target folder, seamlessly handling folders previously colored
    /// by Folder Colorizer 2 without double-tinting or leaving orphan icons behind.
    /// </summary>
    public void ApplyColor(
        string folderPath,
        Color color,
        ColorizeMode? mode = null,
        FolderIconStyle? style = null,
        bool refreshShell = true)
    {
        if (!Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"Folder tidak ditemukan: {folderPath}");

        EnsureIconsDirectory();
        var settings = AppSettingsRepository.Load();
        ColorizeMode effectiveMode = mode ?? settings.ColorizeMode;
        FolderIconStyle effectiveStyle = style ?? settings.IconStyle;

        var status = InspectFolder(folderPath);
        string normalized = status.FolderPath;

        // 1. Load clean uncolored base icon:
        //    Only preserve OriginalIcon if it's a genuine user custom icon
        //    (not standard Windows imageres.dll/-3, shell32.dll, or external colorizers like FTTH Pipeline Master ._fttx_*.ico)
        BitmapSource? customOriginal = null;
        if (!string.IsNullOrWhiteSpace(status.OriginalIconPath) &&
            !IsSystemDefaultFolderIcon(status.OriginalIconPath, status.OriginalIconIndex) &&
            !IsExternalColorizerIcon(status.OriginalIconPath))
        {
            customOriginal = SystemIconExtractor.TryExtractFromIconSource(status.OriginalIconPath, status.OriginalIconIndex);
        }

        BitmapSource baseIcon = customOriginal ?? SystemIconExtractor.GetBaseFolderIcon(effectiveStyle, 256);

        // 2. Colorize pixels
        BitmapSource tinted = IconColorizer.Colorize(baseIcon, color, effectiveMode);

        // 3. Remove previous generated .ico files (both ours and legacy Folder Colorizer 2!)
        CleanupOurIconsForFolder(normalized, status.CurrentIconResource);
        if (status.IsLegacyFolderColorizer2)
        {
            LegacyCompatHelper.CleanupLegacyIconsForFolder(normalized, status.CurrentIconResource);
        }

        // 4. Write new unique .ico filename to bust Windows Explorer's icon cache
        string hash = ComputeFolderHash(normalized);
        string icoPath = Path.Combine(IconsDir, $"{hash}_{Random.Shared.Next(100000, 999999)}.ico");
        MultiResIcoWriter.SaveMultiResIcon(tinted, icoPath);

        // 5. Apply via official Win32 SHGetSetFolderCustomSettings
        ApplyFolderCustomIcon(normalized, icoPath, 0);

        // 6. Preserve OriginalIcon metadata in desktop.ini (same format as Folder Colorizer 2)
        string desktopIni = Path.Combine(normalized, "desktop.ini");
        EnsureDesktopIniWritable(desktopIni);

        if (!string.IsNullOrWhiteSpace(status.OriginalIconPath))
        {
            NativeMethods.WritePrivateProfileString(
                ".ShellClassInfo",
                "OriginalIcon",
                $"{status.OriginalIconPath}|{status.OriginalIconIndex}",
                desktopIni);
        }

        // Ensure both IconResource and IconFile are present for full Windows compatibility
        NativeMethods.WritePrivateProfileString(".ShellClassInfo", "IconResource", $"{icoPath},0", desktopIni);
        NativeMethods.WritePrivateProfileString(".ShellClassInfo", "IconFile", icoPath, desktopIni);
        NativeMethods.WritePrivateProfileString(".ShellClassInfo", "IconIndex", "0", desktopIni);

        RestoreDesktopIniAttributes(normalized, desktopIni);

        // 7. Dual-Engine: Sync colored PNG icon to OneCommander's native FolderIcons directory
        OneCommanderHelper.SyncFolderIcon(normalized, tinted);

        if (refreshShell)
        {
            ExplorerRefresher.RefreshFolder(normalized);
            if (settings.AutoReloadOneCommander)
                OneCommanderHelper.ReloadIfRunning();
        }
    }

    /// <summary>
    /// Restores a folder (whether colored by this app OR legacy Folder Colorizer 2)
    /// back to its original custom icon or default Windows folder icon.
    /// </summary>
    public void RestoreFolder(string folderPath, bool refreshShell = true)
    {
        if (!Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"Folder tidak ditemukan: {folderPath}");

        var status = InspectFolder(folderPath);
        string normalized = status.FolderPath;
        string desktopIni = Path.Combine(normalized, "desktop.ini");

        // Clean up both our icons and any legacy Folder Colorizer 2 icons
        CleanupOurIconsForFolder(normalized, status.CurrentIconResource);
        if (status.IsLegacyFolderColorizer2)
        {
            LegacyCompatHelper.CleanupLegacyIconsForFolder(normalized, status.CurrentIconResource);
        }

        if (!string.IsNullOrWhiteSpace(status.OriginalIconPath) &&
            !IsOurIconPath(status.OriginalIconPath) &&
            !LegacyCompatHelper.IsLegacyIconPath(status.OriginalIconPath) &&
            !IsExternalColorizerIcon(status.OriginalIconPath) &&
            !IsSystemDefaultFolderIcon(status.OriginalIconPath, status.OriginalIconIndex))
        {
            // Restore the folder's previous custom icon
            ApplyFolderCustomIcon(normalized, status.OriginalIconPath, status.OriginalIconIndex);
            EnsureDesktopIniWritable(desktopIni);
            NativeMethods.WritePrivateProfileString(".ShellClassInfo", "OriginalIcon", null, desktopIni);
            RestoreDesktopIniAttributes(normalized, desktopIni);
        }
        else
        {
            // Reset to Windows default folder icon
            ApplyFolderCustomIcon(normalized, null, 0);

            if (File.Exists(desktopIni))
            {
                EnsureDesktopIniWritable(desktopIni);
                NativeMethods.WritePrivateProfileString(".ShellClassInfo", "IconResource", null, desktopIni);
                NativeMethods.WritePrivateProfileString(".ShellClassInfo", "IconFile", null, desktopIni);
                NativeMethods.WritePrivateProfileString(".ShellClassInfo", "IconIndex", null, desktopIni);
                NativeMethods.WritePrivateProfileString(".ShellClassInfo", "OriginalIcon", null, desktopIni);

                // If desktop.ini only has an empty [.ShellClassInfo] section left, delete it cleanly
                string remaining = File.ReadAllText(desktopIni).Trim();
                if (string.IsNullOrWhiteSpace(remaining) ||
                    remaining.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(desktopIni);
                    try
                    {
                        var dirAttrs = File.GetAttributes(normalized);
                        File.SetAttributes(normalized, dirAttrs & ~FileAttributes.ReadOnly);
                    }
                    catch { }
                }
                else
                {
                    RestoreDesktopIniAttributes(normalized, desktopIni);
                }
            }
        }

        // Remove synced PNG icon from OneCommander if we created it
        OneCommanderHelper.RemoveFolderIcon(normalized);

        if (refreshShell)
        {
            ExplorerRefresher.RefreshFolder(normalized);
            if (AppSettingsRepository.Load().AutoReloadOneCommander)
                OneCommanderHelper.ReloadIfRunning();
        }
    }

    private static void ApplyFolderCustomIcon(string folderPath, string? iconPath, int iconIndex)
    {
        var fcs = new NativeMethods.SHFOLDERCUSTOMSETTINGS
        {
            dwSize = (uint)Marshal.SizeOf<NativeMethods.SHFOLDERCUSTOMSETTINGS>(),
            dwMask = NativeMethods.FCSM_ICONFILE,
            pszIconFile = iconPath,
            cchIconFile = 0,
            iIconIndex = iconIndex
        };

        int hr = NativeMethods.SHGetSetFolderCustomSettings(ref fcs, folderPath, NativeMethods.FCS_FORCEWRITE);
        if (hr != 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    private static void EnsureDesktopIniWritable(string desktopIni)
    {
        if (File.Exists(desktopIni))
        {
            File.SetAttributes(desktopIni, FileAttributes.Normal);
        }
    }

    private static void RestoreDesktopIniAttributes(string folderPath, string desktopIni)
    {
        if (File.Exists(desktopIni))
        {
            File.SetAttributes(desktopIni, FileAttributes.Hidden | FileAttributes.System);
        }

        var dirAttrs = File.GetAttributes(folderPath);
        File.SetAttributes(folderPath, dirAttrs | FileAttributes.ReadOnly);
    }

    public static bool IsSystemDefaultFolderIcon(string? iconPath, int iconIndex)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
            return true;

        string fileName = Path.GetFileName(iconPath.Trim().Trim('"'));
        if (fileName.Equals("imageres.dll", StringComparison.OrdinalIgnoreCase) &&
            (iconIndex == -3 || iconIndex == 3 || iconIndex == 4 || iconIndex == -4))
        {
            return true;
        }

        if (fileName.Equals("shell32.dll", StringComparison.OrdinalIgnoreCase) &&
            (iconIndex == 3 || iconIndex == 4 || iconIndex == -4))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Recognizes icons created by companion tools such as FTTH Pipeline Master (._fttx_*.ico)
    /// so we never double-tint them and never delete their files, allowing harmonious control from both apps.
    /// </summary>
    public static bool IsExternalColorizerIcon(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
            return false;

        string fileName = Path.GetFileName(iconPath.Trim().Trim('"'));
        return fileName.StartsWith("._fttx_", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".ico", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOurIconPath(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
            return false;

        string normalized = iconPath.Trim().Trim('"');
        return normalized.Contains(@"\FolderColorizerStudio\_icons\", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith(IconsDir, StringComparison.OrdinalIgnoreCase);
    }

    private static void CleanupOurIconsForFolder(string folderPath, string? specificPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(specificPath) && IsOurIconPath(specificPath) && File.Exists(specificPath))
            {
                File.SetAttributes(specificPath, FileAttributes.Normal);
                File.Delete(specificPath);
            }

            if (!Directory.Exists(IconsDir))
                return;

            string hash = ComputeFolderHash(folderPath);
            foreach (string file in Directory.GetFiles(IconsDir, $"{hash}_*.ico"))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                catch { }
            }
        }
        catch { }
    }

    private static string ComputeFolderHash(string folderPath)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(folderPath.ToLowerInvariant());
        return Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
    }

    private static string? ReadIniValue(string iniPath, string section, string key)
    {
        var sb = new StringBuilder(1024);
        uint len = NativeMethods.GetPrivateProfileString(section, key, string.Empty, sb, (uint)sb.Capacity, iniPath);
        return len > 0 ? sb.ToString().Trim() : null;
    }

    private static (string? Path, int Index) ParseIconSpec(string? iconResource, string? iconFile, string? iconIndexStr)
    {
        if (!string.IsNullOrWhiteSpace(iconResource))
        {
            int comma = iconResource.LastIndexOf(',');
            if (comma > 0)
            {
                string path = iconResource[..comma].Trim().Trim('"');
                _ = int.TryParse(iconResource[(comma + 1)..].Trim(), out int idx);
                return (path, idx);
            }
            return (iconResource.Trim().Trim('"'), 0);
        }

        if (!string.IsNullOrWhiteSpace(iconFile))
        {
            _ = int.TryParse(iconIndexStr, out int idx);
            return (iconFile.Trim().Trim('"'), idx);
        }

        return (null, 0);
    }
}
