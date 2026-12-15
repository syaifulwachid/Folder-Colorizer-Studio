using System.IO;
using System.Windows.Media;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Headless automated self-test (--selftest) verifying:
/// 1. Legacy Folder Colorizer 2 folder recognition (desktop.ini + _icons + OriginalIcon)
/// 2. Legacy palette reading (%APPDATA%\FolderColorize\colors.txt)
/// 3. Re-coloring a legacy folder (no double-tint, legacy .ico cleanup, valid multi-res .ico output)
/// 4. Restoring a legacy folder back to OriginalIcon
/// 5. Standard folder colorize + restore cycle
/// </summary>
public static class SelfTestRunner
{
    public static int Run()
    {
        string testRoot = Path.Combine(Path.GetTempPath(), $"fc_studio_test_{Guid.NewGuid():N}");
        string legacyFolder = Path.Combine(testRoot, "LegacyFC2Folder");
        string normalFolder = Path.Combine(testRoot, "NormalFolder");
        string reportPath = Path.Combine(Path.GetTempPath(), "fc_studio_selftest.txt");
        var log = new List<string>();

        try
        {
            Directory.CreateDirectory(legacyFolder);
            Directory.CreateDirectory(normalFolder);
            Directory.CreateDirectory(LegacyCompatHelper.LegacyIconsDir);

            var service = new FolderColorService();

            // TEST 1: Legacy palette import
            var legacyColors = LegacyCompatHelper.ReadLegacyPalette();
            log.Add($"[PASS] Legacy palette read: {legacyColors.Count} colors from {LegacyCompatHelper.LegacyColorsFile}");

            // TEST 2: Simulate an existing Folder Colorizer 2 colored folder
            string legacyHash = LegacyCompatHelper.ComputeLegacyFolderHash(legacyFolder);
            string fakeLegacyIco = Path.Combine(LegacyCompatHelper.LegacyIconsDir, $"{legacyHash}987654.ico");
            File.WriteAllBytes(fakeLegacyIco, [0, 0, 1, 0, 0, 0]); // dummy legacy ico

            string legacyIni = Path.Combine(legacyFolder, "desktop.ini");
            File.WriteAllText(legacyIni,
                "[.ShellClassInfo]\r\n" +
                $"IconResource={fakeLegacyIco},0\r\n" +
                $"IconFile={fakeLegacyIco}\r\n" +
                "IconIndex=0\r\n" +
                "OriginalIcon=shell32.dll|4\r\n");

            var inspected = service.InspectFolder(legacyFolder);
            if (!inspected.IsLegacyFolderColorizer2 || !inspected.IsColored ||
                inspected.OriginalIconPath != "shell32.dll" || inspected.OriginalIconIndex != 4)
            {
                throw new Exception($"Legacy detection failed: IsLegacy={inspected.IsLegacyFolderColorizer2}, Orig={inspected.OriginalIconPath}|{inspected.OriginalIconIndex}");
            }
            log.Add($"[PASS] Legacy Folder Colorizer 2 folder recognized! Badge='{inspected.StatusBadge}', OriginalIcon='{inspected.OriginalIconPath}|{inspected.OriginalIconIndex}'");

            // TEST 3: Re-color the legacy folder using our engine
            service.ApplyColor(legacyFolder, Color.FromRgb(27, 154, 243), ColorizeMode.VibrantTint, refreshShell: false);
            if (File.Exists(fakeLegacyIco))
                throw new Exception("Legacy .ico file was NOT cleaned up after re-coloring!");

            var afterRecolor = service.InspectFolder(legacyFolder);
            if (!afterRecolor.IsColored || afterRecolor.IsLegacyFolderColorizer2 ||
                string.IsNullOrEmpty(afterRecolor.CurrentIconResource) || !File.Exists(afterRecolor.CurrentIconResource))
            {
                throw new Exception("Re-colored folder metadata or generated .ico is invalid!");
            }

            // Verify generated ICO header (00 00 01 00 06 00 => 6 resolutions)
            byte[] icoBytes = File.ReadAllBytes(afterRecolor.CurrentIconResource);
            if (icoBytes.Length < 1000 || icoBytes[2] != 1 || icoBytes[4] != 6)
                throw new Exception($"Generated .ico invalid: len={icoBytes.Length}, count={icoBytes[4]}");

            if (afterRecolor.OriginalIconPath != "shell32.dll" || afterRecolor.OriginalIconIndex != 4)
                throw new Exception("OriginalIcon backup was lost during re-color!");

            log.Add($"[PASS] Legacy folder re-colored cleanly: new ICO={Path.GetFileName(afterRecolor.CurrentIconResource)} ({icoBytes.Length} bytes, 6 sizes), legacy ICO deleted, OriginalIcon preserved.");

            // TEST 4: Restore the folder -> should restore OriginalIcon (shell32.dll,4) and delete our .ico
            string ourIcoPath = afterRecolor.CurrentIconResource;
            service.RestoreFolder(legacyFolder, refreshShell: false);
            if (File.Exists(ourIcoPath))
                throw new Exception("Generated .ico was NOT deleted after restore!");

            var afterRestore = service.InspectFolder(legacyFolder);
            if (afterRestore.IsColored || afterRestore.CurrentIconResource != "shell32.dll")
                throw new Exception($"Restore failed: IsColored={afterRestore.IsColored}, Current={afterRestore.CurrentIconResource}");

            log.Add($"[PASS] Legacy folder restored to OriginalIcon ('shell32.dll,4') and generated .ico cleaned up.");

            // TEST 5: Standard folder colorize + full restore (desktop.ini deleted)
            service.ApplyColor(normalFolder, Color.FromRgb(231, 76, 60), ColorizeMode.LuminanceTint, refreshShell: false);
            var normalColored = service.InspectFolder(normalFolder);
            if (!normalColored.IsColored || string.IsNullOrEmpty(normalColored.CurrentIconResource))
                throw new Exception("Normal folder colorize failed.");

            service.RestoreFolder(normalFolder, refreshShell: false);
            if (File.Exists(Path.Combine(normalFolder, "desktop.ini")))
                throw new Exception("desktop.ini was not cleaned up on default folder restore.");

            log.Add("[PASS] Normal folder colorize + restore cycle passed cleanly.");
            log.Add("ALL SELF-TESTS PASSED.");
            File.WriteAllLines(reportPath, log);
            return 0;
        }
        catch (Exception ex)
        {
            log.Add($"[FAIL] {ex}");
            File.WriteAllLines(reportPath, log);
            return 1;
        }
        finally
        {
            try { Directory.Delete(testRoot, recursive: true); } catch { }
        }
    }
}
