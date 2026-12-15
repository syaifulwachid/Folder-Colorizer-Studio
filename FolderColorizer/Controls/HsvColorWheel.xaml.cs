using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderColorizer.Core;

namespace FolderColorizer.Controls;

public partial class HsvColorWheel : UserControl
{
    private const int WheelPixelSize = 240;
    private double _hue = 168;
    private double _saturation = 0.86;
    private double _brightness = 0.74;
    private bool _isDragging;

    public event Action<Color>? SelectedColorChanged;

    public double Brightness
    {
        get => _brightness;
        set
        {
            double clamped = Math.Clamp(value, 0.05, 1.0);
            if (Math.Abs(_brightness - clamped) < 1e-4) return;
            _brightness = clamped;
            RenderWheel();
            UpdateSelectorVisual();
            SelectedColorChanged?.Invoke(SelectedColor);
        }
    }

    public Color SelectedColor => IconColorizer.HsvToRgb(_hue, _saturation, _brightness);

    public HsvColorWheel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RenderWheel();
            UpdateSelectorVisual();
        };
    }

    public void SetColor(Color color, bool raiseEvent = false)
    {
        var (h, s, v) = IconColorizer.RgbToHsv(color);
        _hue = h;
        _saturation = s;
        _brightness = Math.Max(v, 0.05);
        RenderWheel();
        UpdateSelectorVisual();
        if (raiseEvent)
            SelectedColorChanged?.Invoke(SelectedColor);
    }

    private void RenderWheel()
    {
        int size = WheelPixelSize;
        int stride = size * 4;
        byte[] pixels = new byte[stride * size];
        double cx = size / 2.0;
        double cy = size / 2.0;
        double radius = size / 2.0 - 2.0;

        for (int y = 0; y < size; y++)
        {
            double dy = y - cy;
            for (int x = 0; x < size; x++)
            {
                double dx = x - cx;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                int idx = y * stride + x * 4;

                if (dist > radius + 1.0)
                {
                    pixels[idx + 3] = 0;
                    continue;
                }

                double sat = Math.Min(1.0, dist / radius);
                double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
                if (angle < 0) angle += 360.0;

                Color c = IconColorizer.HsvToRgb(angle, sat, _brightness);
                byte alpha = dist > radius ? (byte)Math.Clamp((1.0 - (dist - radius)) * 255.0, 0, 255) : (byte)255;

                pixels[idx] = c.B;
                pixels[idx + 1] = c.G;
                pixels[idx + 2] = c.R;
                pixels[idx + 3] = alpha;
            }
        }

        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bmp.Freeze();
        WheelImage.Source = bmp;
    }

    private void UpdateSelectorVisual()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        double cx = w / 2.0;
        double cy = h / 2.0;
        double radius = Math.Min(cx, cy) - 2.0;

        double rad = _hue * Math.PI / 180.0;
        double x = cx + Math.Cos(rad) * (_saturation * radius);
        double y = cy + Math.Sin(rad) * (_saturation * radius);

        Canvas.SetLeft(SelectorRing, x - SelectorRing.Width / 2.0);
        Canvas.SetTop(SelectorRing, y - SelectorRing.Height / 2.0);
        SelectorRing.Fill = new SolidColorBrush(SelectedColor);
    }

    private void PickFromPoint(Point pt)
    {
        double cx = ActualWidth / 2.0;
        double cy = ActualHeight / 2.0;
        double radius = Math.Min(cx, cy) - 2.0;

        double dx = pt.X - cx;
        double dy = pt.Y - cy;
        double dist = Math.Sqrt(dx * dx + dy * dy);

        _saturation = Math.Clamp(dist / radius, 0.0, 1.0);
        double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
        if (angle < 0) angle += 360.0;
        _hue = angle;

        UpdateSelectorVisual();
        SelectedColorChanged?.Invoke(SelectedColor);
    }

    private void WheelCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        WheelCanvas.CaptureMouse();
        PickFromPoint(e.GetPosition(WheelCanvas));
    }

    private void WheelCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        PickFromPoint(e.GetPosition(WheelCanvas));
    }

    private void WheelCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        WheelCanvas.ReleaseMouseCapture();
    }
}
