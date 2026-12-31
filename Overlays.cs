// Floating windows that live outside the dashboard:
//  - ChangeOverlay: a Nothing-style dot-matrix pop-up when the noise mode or
//    EQ changes while the dashboard isn't in front (a tap, the hotkey, smart
//    ANC, a profile). Never takes focus, clicks pass through, fades by itself.
//  - BudsWidget: a tiny always-on-top pill with L / R battery and the noise
//    mode. Drag it anywhere; double-click opens the dashboard.

using NothingBuds.Bluetooth;
using NothingBuds.Services;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Application = System.Windows.Application;
using Orientation = System.Windows.Controls.Orientation;

namespace NothingBuds;

internal static class FloatingWindow
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x80, WsExNoActivate = 0x08000000, WsExTransparent = 0x20;

    /// <summary>No taskbar/Alt-Tab entry, never steals focus; optionally click-through.</summary>
    public static void Apply(Window w, bool clickThrough)
    {
        var h = new WindowInteropHelper(w).Handle;
        int ex = GetWindowLong(h, GwlExStyle) | WsExToolWindow | WsExNoActivate;
        if (clickThrough) ex |= WsExTransparent;
        SetWindowLong(h, GwlExStyle, ex);
    }

    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    public static FontFamily Font(string key) => (FontFamily)Application.Current.FindResource(key);

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
}

public sealed class ChangeOverlay : Window
{
    private readonly TextBlock _big = new(), _small = new();
    private readonly System.Windows.Threading.DispatcherTimer _hold = new() { Interval = TimeSpan.FromSeconds(1.6) };

    public ChangeOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Opacity = 0;

        _big.FontFamily = FloatingWindow.Font("NDot");
        _big.FontSize = 26;
        _big.Foreground = Brushes.White;
        _small.FontFamily = FloatingWindow.Font("Inter");
        _small.FontSize = 12;
        _small.Foreground = FloatingWindow.Res("FaintBrush");
        _small.Margin = new Thickness(0, 4, 0, 0);

        var dot = new Ellipse { Width = 9, Height = 9, Fill = FloatingWindow.Res("RedBrush"),
                                Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel();
        text.Children.Add(_big);
        text.Children.Add(_small);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(text);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)),
            CornerRadius = new CornerRadius(26),
            Padding = new Thickness(26, 16, 30, 16),
            Child = row,
        };
        SourceInitialized += (_, _) => FloatingWindow.Apply(this, clickThrough: true);
        _hold.Tick += (_, _) => { _hold.Stop(); Fade(0, 260, hideAfter: true); };
    }

    /// <summary>Show e.g. ("ANC · HIGH", "CMF Buds 2a") near the bottom centre of the cursor's screen.</summary>
    public void Flash(string big, string small)
    {
        _big.Text = big;
        _small.Text = small;
        if (!IsVisible) Show();
        UpdateLayout();
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var src = PresentationSource.FromVisual(this);
        double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1, sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1;
        Left = area.Left / sx + (area.Width / sx - ActualWidth) / 2;
        Top = area.Top / sy + area.Height / sy * 0.80 - ActualHeight / 2;
        Fade(1, 140, hideAfter: false);
        _hold.Stop();
        _hold.Start();
    }

    private void Fade(double to, int ms, bool hideAfter)
    {
        if (!Motion.Enabled)
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = to;
            if (hideAfter) Hide();
            return;
        }
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
        if (hideAfter) a.Completed += (_, _) => { if (Opacity == 0) Hide(); };
        BeginAnimation(OpacityProperty, a);
    }
}
