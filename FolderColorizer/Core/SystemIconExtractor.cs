using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderColorizer.Models;

namespace FolderColorizer.Core;

/// <summary>
/// Extracts Windows system folder icons or renders built-in modern folder styles
/// as WPF BitmapSource (up to 256x256 resolution).
/// </summary>
public static class SystemIconExtractor
{
    public static BitmapSource ExtractDefaultFolderIcon(int targetSize = 256)
    {
        return GetBaseFolderIcon(AppSettingsRepository.Load().IconStyle, targetSize);
    }

    public static BitmapSource GetBaseFolderIcon(FolderIconStyle style, int targetSize = 256)
    {
        return style switch
        {
            FolderIconStyle.FlatModern => RenderModernFlatFolderIcon(targetSize),
            FolderIconStyle.FluentRounded => RenderFluentRoundedFolderIcon(targetSize),
            FolderIconStyle.WindowsSystem => ExtractWindowsSystemFolderIcon(targetSize),
            _ => RenderModernFlatFolderIcon(targetSize)
        };
    }

    /// <summary>
    /// Extracts the native Windows Shell folder icon (e.g. Windows 10 3D vertical or Windows 11 system folder).
    /// </summary>
    public static BitmapSource ExtractWindowsSystemFolderIcon(int targetSize = 256)
    {
        var shfi = new NativeMethods.SHFILEINFO();
        IntPtr res = NativeMethods.SHGetFileInfo(
            "Folder",
            NativeMethods.FILE_ATTRIBUTE_DIRECTORY,
            out shfi,
            (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
            NativeMethods.SHGFI_SYSICONINDEX | NativeMethods.SHGFI_USEFILEATTRIBUTES);

        if (res != IntPtr.Zero)
        {
            var bmp = GetIconFromSystemImageList(shfi.iIcon, targetSize);
            if (bmp != null)
                return bmp;
        }

        res = NativeMethods.SHGetFileInfo(
            "Folder",
            NativeMethods.FILE_ATTRIBUTE_DIRECTORY,
            out shfi,
            (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
            NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON | NativeMethods.SHGFI_USEFILEATTRIBUTES);

        if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
        {
            try
            {
                return ConvertHIconToBitmapSource(shfi.hIcon);
            }
            finally
            {
                NativeMethods.DestroyIcon(shfi.hIcon);
            }
        }

        return RenderModernFlatFolderIcon(targetSize);
    }

    /// <summary>
    /// Renders a rounded Windows 11 Fluent-inspired folder with soft depth and paper accent.
    /// </summary>
    public static BitmapSource RenderFluentRoundedFolderIcon(int size = 256)
    {
        double s = size;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var backBrush = new LinearGradientBrush(
                Color.FromRgb(198, 198, 198),
                Color.FromRgb(166, 166, 166),
                90);
            backBrush.Freeze();

            var backGeometry = new StreamGeometry();
            using (var ctx = backGeometry.Open())
            {
                double left = s * 0.05;
                double right = s * 0.95;
                double top = s * 0.14;
                double tabRight = s * 0.40;
                double tabSlopeEnd = s * 0.50;
                double shoulderY = s * 0.25;
                double bottom = s * 0.86;
                double r = s * 0.08;

                ctx.BeginFigure(new Point(left + r, top), true, true);
                ctx.LineTo(new Point(tabRight - r * 0.4, top), true, false);
                ctx.QuadraticBezierTo(new Point(tabRight + s * 0.02, top), new Point(tabSlopeEnd, shoulderY), true, false);
                ctx.LineTo(new Point(right - r, shoulderY), true, false);
                ctx.QuadraticBezierTo(new Point(right, shoulderY), new Point(right, shoulderY + r), true, false);
                ctx.LineTo(new Point(right, bottom - r), true, false);
                ctx.QuadraticBezierTo(new Point(right, bottom), new Point(right - r, bottom), true, false);
                ctx.LineTo(new Point(left + r, bottom), true, false);
                ctx.QuadraticBezierTo(new Point(left, bottom), new Point(left, bottom - r), true, false);
                ctx.LineTo(new Point(left, top + r), true, false);
                ctx.QuadraticBezierTo(new Point(left, top), new Point(left + r, top), true, false);
            }
            backGeometry.Freeze();
            dc.DrawGeometry(backBrush, null, backGeometry);

            // Subtle inner sheet edge
            var paperBrush = new SolidColorBrush(Color.FromRgb(242, 242, 242));
            paperBrush.Freeze();
            dc.DrawRoundedRectangle(paperBrush, null, new Rect(s * 0.12, s * 0.28, s * 0.76, s * 0.14), s * 0.03, s * 0.03);

            // Front rounded flap with richer depth gradient
            var frontBrush = new LinearGradientBrush(
                Color.FromRgb(255, 255, 255),
                Color.FromRgb(210, 210, 210),
                90);
            frontBrush.Freeze();

            double frontTop = s * 0.33;
            dc.DrawRoundedRectangle(frontBrush, null, new Rect(s * 0.05, frontTop, s * 0.90, s * 0.53), s * 0.085, s * 0.085);

            // Soft bottom rim shadow
            var rimPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), Math.Max(1.0, s * 0.012));
            rimPen.Freeze();
            dc.DrawLine(rimPen, new Point(s * 0.12, s * 0.855), new Point(s * 0.88, s * 0.855));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        bgra.Freeze();
        return bgra;
    }

    /// <summary>
    /// Renders a clean, modern flat horizontal folder icon (Windows 11 / Fluent style)
    /// in high-luminance grayscale so IconColorizer produces crisp, vibrant solid colors.
    /// </summary>
    public static BitmapSource RenderModernFlatFolderIcon(int size = 256)
    {
        double s = size;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Back plate + top-left tab (slightly darker shade for depth)
            var backBrush = new LinearGradientBrush(
                Color.FromRgb(212, 212, 212),
                Color.FromRgb(188, 188, 188),
                90);
            backBrush.Freeze();

            var tabGeometry = new StreamGeometry();
            using (var ctx = tabGeometry.Open())
            {
                double left = s * 0.06;
                double right = s * 0.94;
                double top = s * 0.16;
                double tabRight = s * 0.42;
                double tabStepRight = s * 0.50;
                double shoulderY = s * 0.27;
                double bottom = s * 0.84;
                double r = s * 0.055;

                ctx.BeginFigure(new Point(left + r, top), isFilled: true, isClosed: true);
                ctx.LineTo(new Point(tabRight - r * 0.6, top), true, false);
                ctx.QuadraticBezierTo(new Point(tabRight, top), new Point(tabRight + s * 0.025, top + s * 0.03), true, false);
                ctx.LineTo(new Point(tabStepRight - s * 0.02, shoulderY - s * 0.02), true, false);
                ctx.QuadraticBezierTo(new Point(tabStepRight, shoulderY), new Point(tabStepRight + r * 0.6, shoulderY), true, false);
                ctx.LineTo(new Point(right - r, shoulderY), true, false);
                ctx.QuadraticBezierTo(new Point(right, shoulderY), new Point(right, shoulderY + r), true, false);
                ctx.LineTo(new Point(right, bottom - r), true, false);
                ctx.QuadraticBezierTo(new Point(right, bottom), new Point(right - r, bottom), true, false);
                ctx.LineTo(new Point(left + r, bottom), true, false);
                ctx.QuadraticBezierTo(new Point(left, bottom), new Point(left, bottom - r), true, false);
                ctx.LineTo(new Point(left, top + r), true, false);
                ctx.QuadraticBezierTo(new Point(left, top), new Point(left + r, top), true, false);
            }
            tabGeometry.Freeze();
            dc.DrawGeometry(backBrush, null, tabGeometry);

            // Front flap (bright, clean horizontal silhouette)
            var frontBrush = new LinearGradientBrush(
                Color.FromRgb(252, 252, 252),
                Color.FromRgb(226, 226, 226),
                90);
            frontBrush.Freeze();

            double frontTop = s * 0.31;
            var frontRect = new Rect(s * 0.06, frontTop, s * 0.88, s * 0.55);
            dc.DrawRoundedRectangle(frontBrush, null, frontRect, s * 0.055, s * 0.055);

            // Subtle top highlight line on the front flap
            var highlightPen = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), Math.Max(1.0, s * 0.008));
            highlightPen.Freeze();
            dc.DrawLine(
                highlightPen,
                new Point(s * 0.11, frontTop + s * 0.012),
                new Point(s * 0.89, frontTop + s * 0.012));
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        bgra.Freeze();
        return bgra;
    }

    public static BitmapSource? TryExtractFromIconSource(string? iconPath, int iconIndex)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
            return null;

        string expanded = Environment.ExpandEnvironmentVariables(iconPath.Trim().Trim('"'));
        if (!File.Exists(expanded))
            return null;

        try
        {
            // If it's a direct .ico file, load the largest frame natively via WPF IconBitmapDecoder
            if (expanded.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                using var fs = new FileStream(expanded, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var best = decoder.Frames
                    .OrderByDescending(f => f.PixelWidth)
                    .FirstOrDefault();
                if (best != null)
                {
                    var normalized = new FormatConvertedBitmap(best, PixelFormats.Bgra32, null, 0);
                    normalized.Freeze();
                    return normalized;
                }
            }

            // Otherwise extract from DLL/EXE (e.g., shell32.dll, imageres.dll)
            var large = new IntPtr[1];
            uint count = NativeMethods.ExtractIconEx(expanded, iconIndex, large, null, 1);
            if (count > 0 && large[0] != IntPtr.Zero)
            {
                try
                {
                    return ConvertHIconToBitmapSource(large[0]);
                }
                finally
                {
                    NativeMethods.DestroyIcon(large[0]);
                }
            }
        }
        catch
        {
            // Fall back to default system folder icon
        }

        return null;
    }

    private static BitmapSource? GetIconFromSystemImageList(int iconIndex, int targetSize)
    {
        int shil = targetSize switch
        {
            <= 16 => NativeMethods.SHIL_SMALL,
            <= 32 => NativeMethods.SHIL_LARGE,
            <= 48 => NativeMethods.SHIL_EXTRALARGE,
            _ => NativeMethods.SHIL_JUMBO
        };

        Guid iid = NativeMethods.IID_IImageList;
        int hr = NativeMethods.SHGetImageList(shil, ref iid, out NativeMethods.IImageList imageList);
        if (hr != 0 || imageList == null)
            return null;

        try
        {
            hr = imageList.GetIcon(iconIndex, NativeMethods.ILD_TRANSPARENT, out IntPtr hIcon);
            if (hr != 0 || hIcon == IntPtr.Zero)
                return null;

            try
            {
                return ConvertHIconToBitmapSource(hIcon);
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(imageList);
        }
    }

    private static BitmapSource ConvertHIconToBitmapSource(IntPtr hIcon)
    {
        var raw = Imaging.CreateBitmapSourceFromHIcon(
            hIcon,
            Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());

        var converted = new FormatConvertedBitmap(raw, PixelFormats.Bgra32, null, 0);
        converted.Freeze();
        return converted;
    }
}
