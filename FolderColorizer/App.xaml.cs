using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using FolderColorizer.Core;
using FolderColorizer.Models;

namespace FolderColorizer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, exArgs) =>
        {
            MessageBox.Show($"Terjadi kesalahan:\n{exArgs.Exception.Message}", "Folder Colorizer Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            exArgs.Handled = true;
        };

        base.OnStartup(e);

        var folders = new List<string>();
        bool isRestore = false;
        Color? cliColor = null;
        bool isSelfTest = false;
        bool registerMenu = false;
        bool unregisterMenu = false;
        string? generateAppIconPath = null;

        // Parse both Folder Colorizer 2 CLI format (/c:R:G:B, /c:_) and modern flags (--color, --restore, --register-menu)
        for (int i = 0; i < e.Args.Length; i++)
        {
            string arg = e.Args[i].Trim();

            if (arg.Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            {
                isSelfTest = true;
            }
            else if (arg.Equals("--register-menu", StringComparison.OrdinalIgnoreCase))
            {
                registerMenu = true;
            }
            else if (arg.Equals("--unregister-menu", StringComparison.OrdinalIgnoreCase))
            {
                unregisterMenu = true;
            }
            else if (arg.Equals("--generate-app-icon", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                generateAppIconPath = e.Args[++i];
            }
            else if (arg.Equals("/c:_", StringComparison.OrdinalIgnoreCase) ||
                     arg.Equals("--restore", StringComparison.OrdinalIgnoreCase))
            {
                isRestore = true;
            }
            else if (arg.StartsWith("/c:", StringComparison.OrdinalIgnoreCase))
            {
                cliColor = ParseColorArg(arg[3..]);
            }
            else if (arg.Equals("--color", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                cliColor = ParseColorArg(e.Args[++i]);
            }
            else
            {
                string cleanedPath = SanitizeFolderArg(arg);
                if (!string.IsNullOrEmpty(cleanedPath) && Directory.Exists(cleanedPath))
                {
                    folders.Add(Path.GetFullPath(cleanedPath));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(generateAppIconPath))
        {
            try
            {
                var baseIcon = SystemIconExtractor.ExtractDefaultFolderIcon(256);
                var tinted = IconColorizer.Colorize(baseIcon, Color.FromRgb(26, 188, 156), ColorizeMode.VibrantTint);
                MultiResIcoWriter.SaveMultiResIcon(tinted, generateAppIconPath);
                Shutdown(0);
            }
            catch
            {
                Shutdown(1);
            }
            return;
        }

        if (registerMenu)
        {
            try
            {
                var presets = PaletteRepository.Load();
                ContextMenuRegistrar.Register(presets);
                Shutdown(0);
            }
            catch
            {
                Shutdown(1);
            }
            return;
        }

        if (unregisterMenu)
        {
            ContextMenuRegistrar.Unregister();
            Shutdown(0);
            return;
        }

        if (isSelfTest)
        {
            int code = SelfTestRunner.Run();
            Shutdown(code);
            return;
        }

        // Headless fast path when invoked from Windows Explorer right-click menu
        if ((isRestore || cliColor.HasValue) && folders.Count > 0)
        {
            var service = new FolderColorService();
            try
            {
                for (int i = 0; i < folders.Count; i++)
                {
                    bool isLast = i == folders.Count - 1;
                    if (isRestore)
                        service.RestoreFolder(folders[i], refreshShell: isLast);
                    else if (cliColor.HasValue)
                        service.ApplyColor(folders[i], cliColor.Value, refreshShell: isLast);
                }
                Shutdown(0);
            }
            catch (UnauthorizedAccessException)
            {
                HandleElevationPrompt(e.Args);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Gagal memproses folder:\n{ex.Message}", "Folder Colorizer Studio",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
            return;
        }

        // Interactive WPF UI mode
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var window = new MainWindow(folders);
        MainWindow = window;
        window.Show();
    }

    public static void RelaunchAsAdmin(IEnumerable<string> args)
    {
        string? exe = Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(exe)) return;

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = string.Join(" ", args.Select(a => $"\"{a}\"")),
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            Process.Start(psi);
        }
        catch
        {
            // User canceled UAC prompt
        }
    }

    private static void HandleElevationPrompt(string[] args)
    {
        var answer = MessageBox.Show(
            "Folder ini memerlukan izin Administrator untuk mengubah ikonnya.\nJalankan ulang sebagai Administrator?",
            "Izin Diperlukan — Folder Colorizer Studio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer == MessageBoxResult.Yes)
        {
            RelaunchAsAdmin(args);
        }
    }

    private static string SanitizeFolderArg(string raw)
    {
        string cleaned = raw.Trim().Trim('"');
        if (cleaned.Length > 3)
            cleaned = cleaned.TrimEnd('\\', '/');
        return cleaned;
    }

    private static Color? ParseColorArg(string value)
    {
        value = value.Trim();
        if (value.Contains(':'))
        {
            string[] parts = value.Split(':');
            if (parts.Length == 3 &&
                byte.TryParse(parts[0], out byte r) &&
                byte.TryParse(parts[1], out byte g) &&
                byte.TryParse(parts[2], out byte b))
            {
                return Color.FromRgb(r, g, b);
            }
        }
        else
        {
            try
            {
                string hex = value.StartsWith('#') ? value : "#" + value;
                if (ColorConverter.ConvertFromString(hex) is Color c)
                    return c;
            }
            catch { }
        }
        return null;
    }
}
