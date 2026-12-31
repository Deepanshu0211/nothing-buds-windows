using NothingBuds.Bluetooth;
using NothingBuds.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Point = System.Windows.Point;

namespace NothingBuds;

public partial class BudsWidget : Window
{
    private readonly MainWindow _dashboard;
    private readonly DispatcherTimer _close = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly DispatcherTimer _volume = new() { Interval = TimeSpan.FromSeconds(1.4) };
    private bool _expanded, _dragging;
    private bool? _live;
    private Point? _swipe;
    private string _mode = "";
    public event Action? OpenRequested;

    public BudsWidget(MainWindow dashboard)
    {
        _dashboard = dashboard;
        InitializeComponent();
        SourceInitialized += (_, _) => FloatingWindow.Apply(this, clickThrough: false);
        Loaded += (_, _) => ArrangeWidget();
        Pill.SizeChanged += (_, _) => OffsetPill();
        _close.Tick += (_, _) =>
        {
            if (_dragging || Track.IsMouseCaptured || IslandVolume.IsMouseCaptureWithin || Seek.IsMouseCaptureWithin) return;
            _close.Stop();
            if (!Pill.IsMouseOver) Expand(false);
        };
        _volume.Tick += (_, _) => { _volume.Stop(); Readout(Mode, _mode, -5); };
        Pill.MouseEnter += (_, _) => { _close.Stop(); Expand(true); };
        Pill.MouseLeave += (_, _) => _close.Start();
        InitWidgetMenu();
        Grip.MouseLeftButtonDown += BeginMove;
        Grip.MouseMove += MoveWidget;
        Grip.MouseLeftButtonUp += (_, _) => Grip.ReleaseMouseCapture();
        Grip.LostMouseCapture += (_, _) => FinishMove();
        Track.MouseLeftButtonDown += (_, e) =>
        {
            if (Track.CaptureMouse()) _swipe = e.GetPosition(this);
        };
        Track.MouseLeftButtonUp += (_, e) =>
        {
            var start = _swipe;
            Track.ReleaseMouseCapture();
            if (start == null) return;
            var delta = e.GetPosition(this) - start.Value;
            if (Math.Abs(delta.X) > Math.Max(42, Math.Abs(delta.Y)))
                _ = _dashboard.TransportAsync(delta.X < 0 ? 1 : -1);
        };
        Track.LostMouseCapture += (_, _) => _swipe = null;
        Pill.MouseWheel += (_, e) =>
        {
            if (e.Delta == 0 || _dashboard.VolumeEndpoint() is not string id || AudioDevices.GetVolume(id) is not float current) return;
            float next = Math.Clamp(current + Math.Sign(e.Delta) * .02f, 0, 1);
            if (!AudioDevices.SetVolume(id, next)) return;
            CompactVolume.Text = $"Vol {next:P0}";
            Readout(Mode, $"Volume {next:P0}", -5);
            _volume.Stop();
            _volume.Start();
            e.Handled = true;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _close.Stop(); _volume.Stop(); Mode.Text = _mode; Expand(false); return; }
            if (Motion.Enabled)
            {
                Pill.BeginAnimation(OpacityProperty, Motion.Tween(0, 1, 200));
                Pulse();
            }
            _dashboard.RefreshNowPlaying();
        };
        IslandSpectrum.Source = _dashboard.Engine;
        _dashboard.MediaUpdated += UpdateTrack;
        _dashboard.IslandTick += RefreshIsland;
        _dashboard.Peak += Meter.Push;
        UpdateTrack();
    }

    internal void ApplyMotion()
    {
        Disc.RefreshSpin();
        if (Motion.Enabled) return;
        foreach (var dp in new[] { WidthProperty, HeightProperty, OpacityProperty }) Pill.BeginAnimation(dp, null);
        Details.BeginAnimation(OpacityProperty, null);
        Wave.BeginAnimation(OpacityProperty, null);
        foreach (var label in new[] { Mode })
        {
            label.BeginAnimation(OpacityProperty, null);
            label.RenderTransform = Transform.Identity;
        }
    }

    internal void ApplyIslandMode()
    {
        if (AppSettings.Current.DynamicIsland) return;
        _close.Stop();
        Expand(false);
        _notice = null;
        if (!_volume.IsEnabled) Mode.Text = _mode;
    }

    private void Expand(bool open)
    {
        if (open && (_dragging || !AppSettings.Current.DynamicIsland)) return;
        if (_expanded == open) return;
        _expanded = open;
        if (open) RefreshIsland();
        double w = Pill.Width, h = Pill.Height;
        Pill.Width = open ? Width : _compactWidth;
        Pill.Height = open ? Height : 42;
        bool animate = Motion.Enabled && IsVisible;
        Pill.BeginAnimation(WidthProperty, animate ? Motion.Tween(w, open ? Width : _compactWidth, 220) : null);
        Pill.BeginAnimation(HeightProperty, animate ? Motion.Tween(h, open ? Height : 42, 260) : null);
        Details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            if (animate) Details.BeginAnimation(OpacityProperty, Motion.Tween(0, 1, 320));
            Pulse();
            _dashboard.RefreshNowPlaying();
        }
    }

    private void Pulse()
    {
        if (!IsVisible || !Motion.Enabled) return;
        Wave.Stroke = Dot.Fill;
        WaveScale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.Tween(.4, 1, 600));
        WaveScale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.Tween(.4, 1, 600));
        Wave.BeginAnimation(OpacityProperty, Motion.Tween(1, 0, 600));
    }

    private void Readout(TextBlock label, string value, double offset)
    {
        if (label.Text == value) return;
        label.Text = value;
        if (!Motion.Enabled || !IsVisible) return;
        var shift = new TranslateTransform();
        label.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.YProperty, Motion.Tween(offset, 0, 240));
        label.BeginAnimation(OpacityProperty, Motion.Tween(.25, 1, 180));
    }

    private void TransportClick(object sender, RoutedEventArgs e) =>
        _ = _dashboard.TransportAsync(int.Parse((string)((FrameworkElement)sender).Tag));

    private void UpdateTrack()
    {
        RefreshCompactTrack();
        TitleLine.Text = _dashboard.NowTitle.Text;
        ArtistLine.Text = _dashboard.NowArtist.Text;
        PlayIcon.Data = Geometry.Parse(_dashboard.Playing ? "M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z" : "M0,0 L12,7 0,14 Z");
        Transport.IsEnabled = _dashboard.HasSession;
        Disc.Set(_dashboard.Cover, _dashboard.Playing);
        IslandSpectrum.Ink = Play.Background = Meter.Ink = _skin == 3 ? System.Windows.Media.Brushes.White : Disc.Accent;
    }

    public void Update(EarDevice? d)
    {
        bool live = d?.Connected == true;
        Strip.SetConnection(live);
        if (_live != live) { _live = live; Pulse(); }
        ApplyDetails(d);
        _mode = WidgetStrip.ModeLabel(d);
        if (!_volume.IsEnabled) Readout(Mode, _notice ?? _mode, -6);
    }
}
