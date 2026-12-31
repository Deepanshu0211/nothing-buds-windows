using NothingBuds.Bluetooth;
using NothingBuds.Services;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CheckBox = System.Windows.Controls.CheckBox;
using Point = System.Windows.Point;

namespace NothingBuds;

[Flags]
public enum WidgetParts
{
    Left = 1, Right = 2, Case = 4, Noise = 8, Volume = 16, Meter = 32, Track = 64, Artist = 128, Clock = 256, Link = 512,
    Standard = Left | Right | Noise | Meter | Link
}

public partial class MainWindow
{
    private void InitWidgetChoices()
    {
        (WidgetParts part, string label)[] choices = [
            (WidgetParts.Left,"Left battery"),(WidgetParts.Right,"Right battery"),
            (WidgetParts.Case,"Case battery"),(WidgetParts.Noise,"Noise mode"),
            (WidgetParts.Volume,"Volume"),(WidgetParts.Meter,"Visualizer"),
            (WidgetParts.Track,"Track title"),(WidgetParts.Artist,"Artist"),
            (WidgetParts.Link,"Status dot"),(WidgetParts.Clock,"Clock")];
        foreach (var (part, label) in choices)
        {
            var check = new CheckBox { Content = label, Tag = part, Margin = new Thickness(0, 6, 12, 6), IsChecked = Pref.WidgetDetails.HasFlag(part) };
            check.Click += (_, _) =>
            {
                var flags = check.IsChecked == true ? Pref.WidgetDetails | part : Pref.WidgetDetails & ~part;
                if (flags == 0) { check.IsChecked = true; return; }
                Pref.WidgetDetails = flags;
                Pref.Save();
            };
            WidgetChoices.Children.Add(check);
        }
    }

    private void ResetWidgetDetails(object sender, RoutedEventArgs e)
    {
        Pref.WidgetDetails = WidgetParts.Standard;
        foreach (CheckBox box in WidgetChoices.Children)
            box.IsChecked = Pref.WidgetDetails.HasFlag((WidgetParts)box.Tag);
        Pref.Save();
    }
}

public partial class BudsWidget
{
    private WidgetParts _parts;
    private double _compactWidth = 300;
    private Point _anchor, _grab;
    private bool _placed;
    private readonly TranslateTransform _pillShift = new();
    private bool Has(WidgetParts flag) => (_parts & flag) != 0;

    private void ApplyDetails(EarDevice? device)
    {
        var parts = AppSettings.Current.WidgetDetails;
        if (parts == 0) parts = WidgetParts.Standard;
        if (parts != _parts)
        {
            _parts = parts;
            _compactWidth = Strip.Configure(parts);
            Width = Math.Max(356, _compactWidth);
            Pill.BeginAnimation(WidthProperty, null);
            Pill.Width = _expanded ? Width : _compactWidth;
            Pill.RenderTransform = _pillShift;
            if (_placed) Place(_anchor);
            RefreshCompactTrack();
            RefreshCompactValues();
        }
        Grip.Cursor = AppSettings.Current.WidgetLocked ? Cursors.Hand : Cursors.SizeAll;
        Strip.ShowBattery(device);
    }

    private void RefreshCompactTrack() => Strip.SetTrack(_dashboard);
    private void RefreshCompactValues()
    {
        if (Has(WidgetParts.Clock)) CompactClock.Text = DateTime.Now.ToString("HH:mm");
        if (Has(WidgetParts.Volume) && !_volume.IsEnabled)
            CompactVolume.Text = _dashboard.VolumeEndpoint() is string id && AudioDevices.GetVolume(id) is float v ? $"Vol {v:P0}" : "Vol --";
    }

    private void ArrangeWidget()
    {
        var s = AppSettings.Current;
        var area = SystemParameters.WorkArea;
        Place(new Point(s.WidgetLeft ?? area.Right - _compactWidth - 24, s.WidgetTop ?? area.Bottom - 66));
    }

    // The saved position belongs to the visible pill. Only the larger hover panel
    // needs to shift inward at the screen edges.
    private void Place(Point requested)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(
            (int)((requested.X + _compactWidth / 2) * dpi.DpiScaleX), (int)((requested.Y + 21) * dpi.DpiScaleY)));
        var bounds = screen.Bounds;
        double left = bounds.Left / dpi.DpiScaleX, right = bounds.Right / dpi.DpiScaleX;
        double top = bounds.Top / dpi.DpiScaleY, bottom = bounds.Bottom / dpi.DpiScaleY;
        _anchor = new Point(Math.Clamp(requested.X, left, Math.Max(left, right - _compactWidth)),
            Math.Clamp(requested.Y, top, Math.Max(top, bottom - 42)));
        bool down = _anchor.Y - top < Height - 42 && bottom - _anchor.Y >= Height;
        Grip.VerticalAlignment = Pill.VerticalAlignment = Details.VerticalAlignment = down ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Details.Margin = down ? new Thickness(18, 46, 18, 0) : new Thickness(18, 0, 18, 46);
        Left = Math.Clamp(_anchor.X - (Width - _compactWidth) / 2, left, Math.Max(left, right - Width));
        Top = _anchor.Y - (down ? 0 : Height - 42);
        _placed = true;
        OffsetPill();
    }

    private void OffsetPill()
    {
        if (!_placed) return;
        double gap = Width - _compactWidth;
        _pillShift.X = gap <= 0 ? 0 : (_anchor.X - Left - gap / 2) * Math.Clamp((Width - Pill.ActualWidth) / gap, 0, 1);
    }

    private void BeginMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { OpenRequested?.Invoke(); return; }
        if (AppSettings.Current.WidgetLocked || !_placed || !Grip.CaptureMouse()) return;
        _dragging = true;
        _close.Stop();
        var p = e.GetPosition(this);
        _grab = new Point(Left + p.X - _anchor.X, Top + p.Y - _anchor.Y);
        e.Handled = true;
    }
    private void MoveWidget(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed) { Grip.ReleaseMouseCapture(); return; }
        var p = e.GetPosition(this);
        Place(new Point(Left + p.X - _grab.X, Top + p.Y - _grab.Y));
    }
    private void FinishMove()
    {
        if (!_dragging) return;
        _dragging = false;
        var s = AppSettings.Current;
        s.WidgetLeft = _anchor.X; s.WidgetTop = _anchor.Y;
        s.Save();
        _close.Start();
    }
}
