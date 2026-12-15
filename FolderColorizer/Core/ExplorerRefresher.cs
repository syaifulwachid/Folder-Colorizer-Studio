using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FolderColorizer.Core;

/// <summary>
/// Multi-layer Windows Explorer, Desktop, and third-party file manager (e.g., OneCommander)
/// icon cache refresher.
/// </summary>
public static class ExplorerRefresher
{
    public static void RefreshFolder(string folderPath, bool forceGlobalCacheFlush = false)
    {
        string normalized = Path.GetFullPath(folderPath).TrimEnd('\\');
        string desktopIni = Path.Combine(normalized, "desktop.ini");

        // Layer 0: Trigger FileSystemWatcher events for third-party file managers (OneCommander, etc.)
        TriggerFileSystemWatcher(normalized);

        // Layer 1: Notify Shell for the specific folder, its attributes, and its desktop.ini
        NativeMethods.SHChangeNotify(
            NativeMethods.SHCNE_UPDATEITEM,
            NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSHNOWAIT,
            desktopIni,
            null);

        NativeMethods.SHChangeNotify(
            NativeMethods.SHCNE_ATTRIBUTES,
            NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSHNOWAIT,
            normalized,
            null);

        NativeMethods.SHChangeNotify(
            NativeMethods.SHCNE_UPDATEDIR,
            NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSHNOWAIT,
            normalized,
            null);

        string? parent = Path.GetDirectoryName(normalized);
        if (!string.IsNullOrEmpty(parent))
        {
            NativeMethods.SHChangeNotify(
                NativeMethods.SHCNE_UPDATEDIR,
                NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSHNOWAIT,
                parent,
                null);
        }

        // Layer 2: Global shell association refresh
        NativeMethods.SHChangeNotify(
            NativeMethods.SHCNE_ASSOCCHANGED,
            NativeMethods.SHCNF_FLUSH,
            IntPtr.Zero,
            IntPtr.Zero);

        if (forceGlobalCacheFlush)
        {
            ForceFlushIconCache();
        }
        else
        {
            RefreshDesktopListView();
        }

        // Layer 3: Actively notify running third-party file managers (e.g., OneCommander) to refresh view
        RefreshThirdPartyFileManagers();
    }

    /// <summary>
    /// Toggles folder ReadOnly attribute (if set) and updates LastWriteTimeUtc so FileSystemWatcher
    /// in third-party file managers (OneCommander, Directory Opus, Total Commander) invalidates cached icons.
    /// </summary>
    private static void TriggerFileSystemWatcher(string folderPath)
    {
        try
        {
            if (!Directory.Exists(folderPath))
                return;

            var attrs = File.GetAttributes(folderPath);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(folderPath, attrs & ~FileAttributes.ReadOnly);
                File.SetAttributes(folderPath, attrs);
            }

            Directory.SetLastWriteTimeUtc(folderPath, DateTime.UtcNow);
        }
        catch
        {
            // Non-fatal
        }
    }

    /// <summary>
    /// Sends F5 refresh to running OneCommander windows so its internal icon cache reloads immediately.
    /// </summary>
    private static void RefreshThirdPartyFileManagers()
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("OneCommander"))
            {
                try
                {
                    IntPtr hwnd = proc.MainWindowHandle;
                    if (hwnd != IntPtr.Zero)
                    {
                        NativeMethods.PostMessage(hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_F5), IntPtr.Zero);
                        NativeMethods.PostMessage(hwnd, NativeMethods.WM_KEYUP, new IntPtr(NativeMethods.VK_F5), new IntPtr(unchecked((int)0x80000000)));
                    }
                }
                catch
                {
                    // Non-fatal
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    /// <summary>
    /// Aggressive global icon cache flush (toggles Shell Icon Size +1/-1 and broadcasts WM_SETTINGCHANGE).
    /// Useful when Explorer stubbornly holds onto an old cached thumbnail.
    /// </summary>
    public static void ForceFlushIconCache()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics", writable: true);
            if (key != null)
            {
                object? raw = key.GetValue("Shell Icon Size");
                if (raw != null && int.TryParse(raw.ToString(), out int origSize))
                {
                    key.SetValue("Shell Icon Size", (origSize + 1).ToString(), RegistryValueKind.String);
                    NativeMethods.SendMessageTimeout(
                        NativeMethods.HWND_BROADCAST,
                        NativeMethods.WM_SETTINGCHANGE,
                        IntPtr.Zero,
                        "WindowMetrics",
                        NativeMethods.SMTO_ABORTIFHUNG,
                        3000,
                        out _);

                    key.SetValue("Shell Icon Size", origSize.ToString(), RegistryValueKind.String);
                    NativeMethods.SendMessageTimeout(
                        NativeMethods.HWND_BROADCAST,
                        NativeMethods.WM_SETTINGCHANGE,
                        IntPtr.Zero,
                        "WindowMetrics",
                        NativeMethods.SMTO_ABORTIFHUNG,
                        3000,
                        out _);
                }
            }
        }
        catch
        {
            // Ignore registry/timeout errors
        }

        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_FLUSH, IntPtr.Zero, IntPtr.Zero);
        RefreshDesktopListView();
    }

    private static void RefreshDesktopListView()
    {
        try
        {
            IntPtr progman = NativeMethods.FindWindow("Progman", "Program Manager");
            if (progman == IntPtr.Zero) return;

            IntPtr defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView == IntPtr.Zero) return;

            IntPtr listView = NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
            if (listView == IntPtr.Zero) return;

            NativeMethods.PostMessage(listView, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_F5), IntPtr.Zero);
            NativeMethods.PostMessage(listView, NativeMethods.WM_KEYUP, new IntPtr(NativeMethods.VK_F5), new IntPtr(unchecked((int)0x80000000)));
        }
        catch
        {
            // Non-fatal
        }
    }
}
