using NothingBuds.Bluetooth;
using NothingBuds.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Image = System.Windows.Controls.Image;

namespace NothingBuds;

public partial class MainWindow
{
    private string? _livePair;
    private AncMode? _lastMode;
    private (bool left, bool right) _charging;
    private readonly Dictionary<Image, (TranslateTransform fly, TranslateTransform drift, RotateTransform tilt)> _poses = new();

    private void SetupEffects()
    {
        _tick.Tick += MeterTick;
        NowMeter.IsVisibleChanged += (_, _) => UpdateMeter(AppSettings.Current.Widget);
        foreach (var img in new[] { BudImgL, BudImgR, BudImgSingle })
        {
            var fly = new TranslateTransform();
            var drift = new TranslateTransform();
            var tilt = new RotateTransform();
            _poses[img] = (fly, drift, tilt);
            img.RenderTransformOrigin = new Point(.5, .5);
            img.RenderTransform = new TransformGroup { Children = { tilt, fly, drift } };
            img.IsVisibleChanged += (_, _) => { RefreshDrift(img); RevealBud(img); };
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, img.GetType())
                .AddValueChanged(img, (_, _) => RevealBud(img));
            img.MouseMove += (_, e) =>
            {
                if (!Motion.Enabled) return;
                tilt.Angle = Math.Clamp(e.GetPosition(img).X / Math.Max(1, img.ActualWidth) - .5, -.5, .5) * 13;
            };
            img.MouseLeave += (_, _) =>
            {
                double angle = tilt.Angle;
                tilt.Angle = 0;
                tilt.BeginAnimation(RotateTransform.AngleProperty, Motion.Enabled ? Tween(angle, 0, 280) : null);
            };
        }
        ChargeTrail.SizeChanged += (_, _) => DrawCharge();
        ChargeTrail.IsVisibleChanged += (_, _) => DrawCharge();
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
                Dispatcher.BeginInvoke(ApplyMotion);
        };
    }

    private void RevealBud(Image img)
    {
        if (!img.IsVisible || !Motion.Enabled || _livePair == null) return;
        var fly = _poses[img].fly;
        fly.BeginAnimation(TranslateTransform.XProperty, Tween(img == BudImgL ? -42 : img == BudImgR ? 42 : 0, 0, 510));
        fly.BeginAnimation(TranslateTransform.YProperty, Tween(15, 0, 420));
        img.BeginAnimation(OpacityProperty, Tween(0, 1, 260));
    }

    private void RefreshDrift(Image img)
    {
        var drift = _poses[img].drift;
        bool run = Motion.Enabled && img.IsVisible && _livePair != null;
        if (run == drift.HasAnimatedProperties) return;
        drift.BeginAnimation(TranslateTransform.YProperty, run ? new DoubleAnimation(0, img == BudImgR ? 4 : -4,
            TimeSpan.FromSeconds(2.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } } : null);
    }

    internal void ApplyMotion()
    {
        UpdateMeter(AppSettings.Current.Widget);
        NowDisc.RefreshSpin();
        foreach (var img in _poses.Keys)
        {
            RefreshDrift(img);
            if (Motion.Enabled) continue;
            var pose = _poses[img];
            pose.tilt.BeginAnimation(RotateTransform.AngleProperty, null);
            pose.tilt.Angle = 0;
            pose.fly.BeginAnimation(TranslateTransform.XProperty, null);
            pose.fly.BeginAnimation(TranslateTransform.YProperty, null);
            img.BeginAnimation(OpacityProperty, null);
        }
        DrawCharge();
        if (!Motion.Enabled)
        {
            RadarWave.BeginAnimation(OpacityProperty, null);
            Shock.Children.Clear();
            foreach (var bar in new[] { BattBarL, BattBarR, BattBarCase })
                bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            foreach (var fill in new[] { EqFillBass, EqFillMid, EqFillTreble })
            {
                fill.BeginAnimation(HeightProperty, null);
                fill.BeginAnimation(MarginProperty, null);
            }
        }
    }

    private void SyncBudMotion(EarDevice? d, bool live)
    {
        if (_livePair != (live ? d?.Mac : null))
        {
            _livePair = live ? d?.Mac : null;
            _lastMode = null;
            foreach (var img in _poses.Keys) { RefreshDrift(img); RevealBud(img); }
        }
        var charging = (live && d!.ChargingLeft, live && d!.ChargingRight);
        if (_charging != charging) { _charging = charging; DrawCharge(); }
        if (!live || d == null) return;
        if (_lastMode != null && _lastMode != d.Anc && IsNcFamily(d.Anc) && Shock.IsVisible && Motion.Enabled)
            CollapseWaves();
        _lastMode = d.Anc;
    }

    private void DrawCharge()
    {
        ChargeTrail.Children.Clear();
        if (!Motion.Enabled || !ChargeTrail.IsVisible) return;
        for (int side = 0; side < 2; side++)
        {
            if (!(side == 0 ? _charging.left : _charging.right)) continue;
            for (int i = 0; i < 6; i++)
            {
                var dot = new Ellipse { Width = 3, Height = 3, Fill = Brushes.White, Opacity = 0 };
                Canvas.SetLeft(dot, ChargeTrail.ActualWidth * (.25 + side * .5) + (i % 3 - 1) * 12);
                Canvas.SetTop(dot, ChargeTrail.ActualHeight - 5);
                ChargeTrail.Children.Add(dot);
                var shift = new TranslateTransform();
                dot.RenderTransform = shift;
                var delay = TimeSpan.FromMilliseconds(200 * i);
                shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -75, TimeSpan.FromSeconds(1.2))
                    { BeginTime = delay, RepeatBehavior = RepeatBehavior.Forever });
                dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, .9, TimeSpan.FromSeconds(.6))
                    { BeginTime = delay, AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            }
        }
    }

    private void CollapseWaves()
    {
        Shock.Children.Clear();
        for (int i = 0; i < 3; i++)
        {
            var ring = new Ellipse { Width = 96, Height = 96, Stroke = FloatingWindow.Res("RedTextBrush"),
                StrokeThickness = 2, RenderTransformOrigin = new Point(.5,.5), Opacity = 0 };
            var scale = new ScaleTransform();
            ring.RenderTransform = scale;
            Canvas.SetLeft(ring, Shock.ActualWidth / 6 - 48);
            Canvas.SetTop(ring, Shock.ActualHeight / 2 - 48);
            Shock.Children.Add(ring);
            var collapse = new DoubleAnimation(1, .12, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromMilliseconds(i*95) };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, collapse);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, collapse);
            var fade = new DoubleAnimation(.85, 0, collapse.Duration) { BeginTime = collapse.BeginTime };
            fade.Completed += (_, _) => Shock.Children.Remove(ring);
            ring.BeginAnimation(OpacityProperty, fade);
        }
    }

    private static void MoveFader(Border fill, double height, double top, bool dragging)
    {
        var margin = new Thickness(0, top, 0, 0);
        if (Equals(fill.GetAnimationBaseValue(HeightProperty), height) &&
            Equals(fill.GetAnimationBaseValue(MarginProperty), margin) && !dragging) return;
        double old = fill.Height;
        var start = fill.Margin;
        bool animate = Motion.Enabled && !dragging && fill.IsVisible && double.IsFinite(old);
        fill.Height = height;
        fill.Margin = margin;
        fill.BeginAnimation(HeightProperty, animate ? Tween(old, height, 290) : null);
        fill.BeginAnimation(MarginProperty, animate ? new ThicknessAnimation(start, margin, TimeSpan.FromMilliseconds(290))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop } : null);
    }
}
