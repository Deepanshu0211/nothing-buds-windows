using NothingBuds.Services;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;

namespace NothingBuds;

public sealed class LiveSpectrum : FrameworkElement
{
    internal EngineState? Source;
    internal Brush? Ink;
    internal bool Waveform;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly float[] bars = new float[16];
    public LiveSpectrum()
    {
        IsVisibleChanged += (_, _) => { if (IsVisible) timer.Start(); else timer.Stop(); };
        timer.Tick += (_, _) => { if (Motion.Enabled) InvalidateVisual(); };
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (Waveform && Motion.Enabled && Source != null)
        {
            var pen = new System.Windows.Media.Pen(Ink ?? Brushes.White, 1.5);
            var last = new System.Windows.Point(0, ActualHeight / 2);
            for (int i = 0; i < 128; i++)
            {
                var p = new System.Windows.Point(i * ActualWidth / 127, ActualHeight * (.5 - .48 * Math.Clamp(Source.Wave[i] * 3, -1, 1)));
                dc.DrawLine(pen, last, p); last = p;
            }
            return;
        }
        double step = ActualWidth / 16;
        for (int i = 0; i < 16; i++)
        {
            float target = Motion.Enabled ? Source?.Spectrum[i] ?? 0 : 0;
            bars[i] = Math.Max(target, bars[i] * .84f);
            double h = Math.Max(2, ActualHeight * bars[i]);
            dc.DrawRoundedRectangle(Ink ?? (i >= 13 ? Brushes.OrangeRed : Brushes.White), null,
                new Rect(i * step + step * .1, (ActualHeight - h) / 2, step * .8, h), 3, 3);
        }
    }
}
