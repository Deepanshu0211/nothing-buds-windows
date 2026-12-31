using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NothingBuds;

public partial class MainWindow
{
    private static bool MotionEnabled => Motion.Enabled;

    private static DoubleAnimation Tween(double from, double to, int ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms))
        {

            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private void InitMotion()
    {
        foreach (var page in new[] { PageOverview, PageSound, PageControls, PageAuto, PageHealth, PageDevices })
        {
            page.IsVisibleChanged += (_, e) =>
            {
                if (!(bool)e.NewValue || !MotionEnabled) return;
                foreach (UIElement card in page.Children)
                {
                    if (card.Visibility != Visibility.Visible) continue;
                    int delay = Math.Min(90, 16 * Grid.GetColumn(card) + 9 * Grid.GetRow(card));
                    var slide = new TranslateTransform();
                    card.RenderTransform = slide;
                    slide.BeginAnimation(TranslateTransform.YProperty, Tween(12, 0, 240 + delay));
                    // Start fading immediately so slower columns never flash at full opacity.
                    card.BeginAnimation(OpacityProperty, Tween(0, card.Opacity, 175 + delay));
                }
            };
        }

        SetupEffects();

        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (!MotionEnabled || e.OriginalSource is not ButtonBase button ||
                button is not (System.Windows.Controls.Button or System.Windows.Controls.RadioButton)) return;
            if (button.RenderTransform != Transform.Identity && button.RenderTransform is not ScaleTransform) return;
            var scale = new ScaleTransform();
            button.RenderTransformOrigin = new System.Windows.Point(.5, .5);
            button.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(.96, 1, 170));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(.96, 1, 170));
        }), true);
    }

    private static void AnimateBattery(System.Windows.Controls.ProgressBar bar, int? level)
    {
        double target = level ?? 0;
        if ((double)bar.GetAnimationBaseValue(RangeBase.ValueProperty) == target) return;
        double current = bar.Value;
        bar.Value = target;
        bar.BeginAnimation(RangeBase.ValueProperty, MotionEnabled && bar.IsVisible && level.HasValue
            ? Tween(current, target, 480) : null);
    }

    private void PulseRadar()
    {
        if (!MotionEnabled || !RadarWave.IsVisible || !TheApp.Radar.Running) return;
        var expand = new DoubleAnimation(.18, 1, TimeSpan.FromMilliseconds(960)) { FillBehavior = FillBehavior.Stop };
        WaveScale.BeginAnimation(ScaleTransform.ScaleXProperty, expand);
        WaveScale.BeginAnimation(ScaleTransform.ScaleYProperty, expand);
        RadarWave.BeginAnimation(OpacityProperty, new DoubleAnimation(.65, 0, TimeSpan.FromMilliseconds(960))
            { FillBehavior = FillBehavior.Stop });
    }
}

