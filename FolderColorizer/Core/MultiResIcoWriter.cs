using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FolderColorizer.Core;

/// <summary>
/// Pure C# multi-resolution .ico writer (zero external dependencies).
/// Uses standard 32-bit BGRA BMP DIB (+ AND mask) for 16, 32, 48 px frames (for 100% compatibility
/// with Windows 10/11 Explorer, OneCommander, and legacy Win32 GDI icon loaders)
/// and PNG compression for 64, 128, 256 px frames.
/// </summary>
public static class MultiResIcoWriter
{
    private static readonly int[] DefaultSizes = [16, 32, 48, 64, 128, 256];

    public static void SaveMultiResIcon(BitmapSource baseIcon, string outputPath, int[]? sizes = null)
    {
        sizes ??= DefaultSizes;
        var frames = new List<(int Size, byte[] Data)>(sizes.Length);

        foreach (int size in sizes)
        {
            BitmapSource resized = IconColorizer.Resize(baseIcon, size);
            // Official Windows ICO best practice: uncompressed 32-bit DIB for <= 48px, PNG for >= 64px
            byte[] payload = size <= 48 ? EncodeBmpDib(resized) : EncodePng(resized);
            frames.Add((size, payload));
        }

        WriteIcoFile(outputPath, frames);
    }

    /// <summary>
    /// Generates a tiny 16x16 + 32x32 colored circle swatch .ico for Windows Explorer context menu items.
    /// </summary>
    public static void SaveColorSwatchIcon(Color color, string outputPath)
    {
        const int size = 32;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            var fill = new SolidColorBrush(color);
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 1.5);
            dc.DrawEllipse(fill, pen, new Point(size / 2.0, size / 2.0), size / 2.0 - 3, size / 2.0 - 3);
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();

        var frames = new List<(int Size, byte[] Data)>
        {
            (16, EncodeBmpDib(IconColorizer.Resize(rtb, 16))),
            (32, EncodeBmpDib(rtb))
        };

        WriteIcoFile(outputPath, frames);
    }

    /// <summary>
    /// Encodes a BitmapSource as an ICO-format 32-bit BGRA BITMAPINFOHEADER + bottom-up XOR pixels + 1-bit AND mask.
    /// </summary>
    private static byte[] EncodeBmpDib(BitmapSource bitmap)
    {
        BitmapSource bgra = bitmap.Format == PixelFormats.Bgra32
            ? bitmap
            : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);

        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        byte[] topDown = new byte[stride * h];
        bgra.CopyPixels(topDown, stride, 0);

        int andRowBytes = ((w + 31) / 32) * 4;
        int andMaskSize = andRowBytes * h;

        using var ms = new MemoryStream(40 + topDown.Length + andMaskSize);
        using var bw = new BinaryWriter(ms);

        // BITMAPINFOHEADER (40 bytes)
        bw.Write((uint)40);                        // biSize
        bw.Write(w);                               // biWidth
        bw.Write(h * 2);                           // biHeight (doubled for XOR + AND masks in ICO)
        bw.Write((ushort)1);                       // biPlanes
        bw.Write((ushort)32);                      // biBitCount (32-bit BGRA)
        bw.Write((uint)0);                         // biCompression (BI_RGB)
        bw.Write((uint)(topDown.Length + andMaskSize)); // biSizeImage
        bw.Write(0);                               // biXPelsPerMeter
        bw.Write(0);                               // biYPelsPerMeter
        bw.Write((uint)0);                         // biClrUsed
        bw.Write((uint)0);                         // biClrImportant

        // XOR pixel data (bottom-up rows)
        for (int y = h - 1; y >= 0; y--)
        {
            bw.Write(topDown, y * stride, stride);
        }

        // 1-bit AND mask (bottom-up rows, 1 = transparent where alpha == 0)
        byte[] andRow = new byte[andRowBytes];
        for (int y = h - 1; y >= 0; y--)
        {
            Array.Clear(andRow, 0, andRowBytes);
            int rowOff = y * stride;
            for (int x = 0; x < w; x++)
            {
                byte alpha = topDown[rowOff + x * 4 + 3];
                if (alpha == 0)
                {
                    andRow[x >> 3] |= (byte)(0x80 >> (x & 7));
                }
            }
            bw.Write(andRow, 0, andRowBytes);
        }

        return ms.ToArray();
    }

    private static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static void WriteIcoFile(string outputPath, List<(int Size, byte[] Data)> frames)
    {
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0);              // Reserved
        bw.Write((ushort)1);              // Type: 1 = ICO
        bw.Write((ushort)frames.Count);   // Image count

        int offset = 6 + frames.Count * 16;

        // ICONDIRENTRY table (16 bytes each)
        foreach (var (size, data) in frames)
        {
            bw.Write((byte)(size >= 256 ? 0 : size)); // Width (0 = 256)
            bw.Write((byte)(size >= 256 ? 0 : size)); // Height (0 = 256)
            bw.Write((byte)0);                        // Color count (0 = >=8bpp)
            bw.Write((byte)0);                        // Reserved
            bw.Write((ushort)1);                      // Color planes
            bw.Write((ushort)32);                     // Bits per pixel
            bw.Write((uint)data.Length);              // Bytes in resource
            bw.Write((uint)offset);                   // Offset of image data
            offset += data.Length;
        }

        // Image payloads
        foreach (var (_, data) in frames)
        {
            bw.Write(data);
        }
    }
}
