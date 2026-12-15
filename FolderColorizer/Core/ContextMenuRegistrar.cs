using System.Diagnostics;
using System.IO;
using FolderColorizer.Models;
using Microsoft.Win32;

namespace FolderColorizer.Core;

/// <summary>
/// Pure C# per-user Windows Shell cascading Context Menu ("Colorize! (Studio)")
/// using ExtendedSubCommandsKey under HKCU\Software\Classes\Directory\shell
/// + HKCU\Software\Classes\Directory\ContextMenus\FolderColorizerStudio\shell.
/// Works universally in Windows Explorer, OneCommander, Total Commander, Directory Opus, etc.
/// without requiring Admin rights or a C++ DLL.
/// </summary>
public static class ContextMenuRegistrar
{
    private const string RootKeyPath = @"Software\Classes\Directory\shell\FolderColorizerStudio";
    private const string ContextMenuRelPath = @"Directory\ContextMenus\FolderColorizerStudio";
    private const string ContextMenuFullPath = @"Software\Classes\" + ContextMenuRelPath;

    public static string SwatchesDir => Path.Combine(FolderColorService.AppDataRoot, "_swatches");

    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RootKeyPath);
        return key != null;
    }

    public static void Register(IEnumerable<ColorPreset> presets)
    {
        string exePath = Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Tidak dapat menentukan lokasi executable.");

        Directory.CreateDirectory(SwatchesDir);
        CleanupOldSwatches();
        Unregister();

        string rootIcon = $"\"{exePath}\",0";

        // 1. Register root entry on Directory\shell using ExtendedSubCommandsKey (official Windows Shell spec)
        using (var root = Registry.CurrentUser.CreateSubKey(RootKeyPath))
        {
            root.SetValue("MUIVerb", "Colorize! (Studio)");
            root.SetValue("Icon", rootIcon);
            root.SetValue("ExtendedSubCommandsKey", ContextMenuRelPath);
            root.SetValue("MultiSelectModel", "Player");
        }

        // 2. Populate cascading submenu items under Directory\ContextMenus\FolderColorizerStudio\shell
        using var menuRoot = Registry.CurrentUser.CreateSubKey(ContextMenuFullPath);
        using var shellKey = menuRoot.CreateSubKey("shell");

        int idx = 0;
        foreach (var preset in presets.Take(14))
        {
            // Unique color-stamped filename so Windows Explorer & OneCommander never serve stale cached bullet icons
            string swatchPath = Path.Combine(SwatchesDir, $"swatch_{idx:D2}_{preset.R:X2}{preset.G:X2}{preset.B:X2}.ico");
            MultiResIcoWriter.SaveColorSwatchIcon(preset.WpfColor, swatchPath);

            CreateNestedItem(
                shellKey,
                $"{idx:D2}_Color",
                preset.Name,
                swatchPath,
                $"\"{exePath}\" /c:{preset.RgbColon} \"%1\"",
                commandFlags: 0);
            idx++;
        }

        // Restore Original Color (with separator line above via CommandFlags = 0x20 ECF_SEPARATORBEFORE)
        CreateNestedItem(
            shellKey,
            "98_Restore",
            "Restore Original Color",
            "imageres.dll,-5311",
            $"\"{exePath}\" /c:_ \"%1\"",
            commandFlags: 0x20);

        // Open Color Picker UI
        CreateNestedItem(
            shellKey,
            "99_Colors",
            "Colors...",
            rootIcon,
            $"\"{exePath}\" \"%1\"",
            commandFlags: 0);

        // Notify Windows Shell immediately that context menu verbs & swatch icons were updated
        NativeMethods.SHChangeNotify(
            NativeMethods.SHCNE_ASSOCCHANGED,
            NativeMethods.SHCNF_FLUSHNOWAIT,
            IntPtr.Zero,
            IntPtr.Zero);
    }

    private static void CleanupOldSwatches()
    {
        try
        {
            if (!Directory.Exists(SwatchesDir))
                return;

            foreach (string file in Directory.GetFiles(SwatchesDir, "swatch_*.ico"))
            {
                try { File.Delete(file); } catch { }
            }
        }
        catch { }
    }

    public static void Unregister()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(RootKeyPath, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(ContextMenuFullPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private static void CreateNestedItem(
        RegistryKey parentShell,
        string subKeyName,
        string label,
        string iconSpec,
        string commandLine,
        int commandFlags)
    {
        using var item = parentShell.CreateSubKey(subKeyName);
        item.SetValue("MUIVerb", label);
        item.SetValue("Icon", iconSpec);
        if (commandFlags != 0)
            item.SetValue("CommandFlags", commandFlags, RegistryValueKind.DWord);

        using var cmd = item.CreateSubKey("command");
        cmd.SetValue(string.Empty, commandLine);
    }
}
