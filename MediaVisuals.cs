using NothingBuds.Services;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace NothingBuds;

internal static class Motion
{
    internal static bool Enabled => AppSettings.Current.Animations && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    internal static DoubleAnimation Tween(double from, double to, int ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
}

public sealed class RecordDisc : FrameworkElement
{
    private readonly RotateTransform _spin = new();
    private bool _playing, _spinning;
    private Brush _cover = FloatingWindow.Res("Card2Brush");
    private BitmapSource? _source;
    internal Brush Accent { get; private set; } = Brushes.White;

    public RecordDisc()
    {
        RenderTransformOrigin = new Point(.5, .5);
        RenderTransform = _spin;
        IsVisibleChanged += (_, _) => RefreshSpin();
    }

    internal void Set(BitmapSource? cover, bool playing)
    {
        _playing = playing;
        if (cover != _source)
        {
            _source = cover;
            _cover = cover == null ? FloatingWindow.Res("Card2Brush") : new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            Accent = cover == null ? Brushes.White : Tint(cover);
            InvalidateVisual();
        }
        RefreshSpin();
    }

    private static Brush Tint(BitmapSource cover)
    {
        var sample = new FormatConvertedBitmap(cover, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[sample.PixelWidth * sample.PixelHeight * 4];
        sample.CopyPixels(pixels, sample.PixelWidth * 4, 0);
        double r = 0, g = 0, b = 0, sum = 0;
        for (int i = 0; i < pixels.Length; i += 16)
        {
            double weight = pixels[i+3] * (1 + Math.Abs(pixels[i] - pixels[i+1]) + Math.Abs(pixels[i+1] - pixels[i+2]));
            b += pixels[i] * weight;
            g += pixels[i+1] * weight;
            r += pixels[i+2] * weight;
            sum += weight;
        }
        if (sum == 0) return Brushes.White;
        byte Light(double c) => (byte)(145 + 110 * c / sum / 255);
        return new SolidColorBrush(Color.FromRgb(Light(r), Light(g), Light(b)));
    }

    internal void RefreshSpin()
    {
        bool run = _playing && Motion.Enabled && IsVisible;
        if (run == _spinning) return;
        _spinning = run;
        double angle = _spin.Angle % 360;
        _spin.Angle = angle;
        _spin.BeginAnimation(RotateTransform.AngleProperty, run ?
            new DoubleAnimation(angle, angle + 360, TimeSpan.FromSeconds(18)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = Math.Min(c.X, c.Y);
        if (r < 4) return;
        dc.DrawEllipse(_cover, null, c, r-2, r-2);
        dc.DrawEllipse(null, new System.Windows.Media.Pen(Accent, 1), c, r-1, r-1);
        dc.DrawEllipse(Brushes.Black, new System.Windows.Media.Pen(Accent, 2), c, 3, 3);
        if (_source == null) dc.DrawEllipse(Accent, null, new Point(c.X, c.Y - r * .65), 2, 2);
    }
}

// Each column represents one recent peak from the stereo endpoint.
public sealed class PulseMeter : FrameworkElement
{
    private readonly float[] _history = new float[11];
    internal Brush Ink { get; set; } = Brushes.White;
    internal void Push(float peak)
    {
        if (peak == 0 && !_history.Any(x => x > 0)) return;
        Array.Copy(_history, 1, _history, 0, _history.Length - 1);
        _history[^1] = MathF.Sqrt(Math.Clamp(peak, 0, 1));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double step = ActualWidth / _history.Length;
        for (int i = 0; i < _history.Length; i++)
        {
            int n = (int)Math.Round(_history[i] * Math.Max(0, ActualHeight / 6 - .5));
            for (int j = -n; j <= n; j++)
                dc.DrawEllipse(Ink, null, new Point((i+.5)*step, ActualHeight/2 + j*3), 1, 1);
        }
    }
}
