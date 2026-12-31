using System.Windows;
using System.Windows.Media;
using System.Text.RegularExpressions;
using NothingBuds.Services;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace NothingBuds;
public partial class MainWindow
{
    internal event Action? IslandTick;
    internal string? TrackId => HasSession ? $"{NowTitle.Text} · {NowArtist.Text}" : null;
    private string? _lyricsFor;
    private readonly List<(double time, string line)> _lines = [];
    private void LoadLyrics()
    {
        string? key = _trackKey;
        if (key == null) { LyricsText.Text = "Start a Windows media track"; return; }
        if (PickFile("Timed lyrics|*.lrc") is not string path) return;
        try
        {
            if (new System.IO.FileInfo(path).Length > 1024 * 1024) throw new FormatException();
            _lines.Clear();
            foreach (var line in System.IO.File.ReadLines(path))
            {
                var matches = Regex.Matches(line, @"\[(\d{1,3}):([0-5]\d(?:\.\d{1,3})?)\]");
                foreach (Match m in matches)
                    _lines.Add((60 * int.Parse(m.Groups[1].Value) + double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), line[(line.LastIndexOf(']') + 1)..].Trim()));
            }
            _lines.Sort((a, b) => a.time.CompareTo(b.time)); _lyricsFor = key;
            LyricsText.Text = _lines.Count == 0 ? "No timestamps" : System.IO.Path.GetFileName(path);
        }
        catch { _lines.Clear(); LyricsText.Text = "Cannot read file"; }
    }
    internal void ToggleLoved(string id)
    {
        if (!Pref.Favorites.Remove(id)) Pref.Favorites.Insert(0, id);
        Pref.Save(); RefreshSaved();
    }
    private void RefreshSaved() => Loved.ItemsSource = Pref.Favorites.ToList();
    internal (double position, double end, bool seek, string? line) Timeline()
    {
        try
        {
            if (MusicSession() is { } session)
            {
                var t = session.GetTimelineProperties();
                double sec = t.Position.TotalSeconds + (Playing ? Math.Max(0, (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds) : 0);
                double end = Math.Max(0, t.EndTime.TotalSeconds);
                sec = Math.Clamp(sec, 0, end);
                return (sec, end, end > 0 && session.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled,
                    _lyricsFor == _trackKey ? _lines.LastOrDefault(x => x.time <= sec).line : null);
            }
        }
        catch { }
        return default;
    }
    internal async void SeekTo(double sec)
    {
        try { if (MusicSession() is { } session) await session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(sec).Ticks); }
        catch { }
    }
    private string _remaining = "";
    internal string BatteryTime()
    {
        if (Pair is not { } d) return _remaining = "";
        if (d.ChargingLeft || d.ChargingRight) { _remaining = ""; return $"Charging  {(d.ChargingLeft ? "L" : "")} {(d.ChargingRight ? "R" : "")}"; }
        if (_seconds % 30 != 0 && _remaining != "") return _remaining;
        int level = Math.Min(d.BatteryLeft ?? 101, d.BatteryRight ?? 101);
        if (level > 100) return "";
        var samples = TheApp.Usage.Snapshot().Battery.AsEnumerable().Reverse().TakeWhile(s => s.Mac == d.Mac && !s.ChgL && !s.ChgR);
        var time = DateTime.Now;
        int start = level;
        foreach (var sample in samples)
        {
            int pct = Math.Min(sample.L ?? 101, sample.R ?? 101);
            if (pct > 100 || pct < start || (time - sample.T).TotalMinutes > 100) break;
            time = sample.T; start = pct;
        }
        double mins = (DateTime.Now - time).TotalMinutes;
        if (start - level < 10 || mins < 10) return _remaining = "Estimating runtime";
        int left = (int)(mins * level / (start - level));
        return _remaining = $"~{left / 60}h {left % 60}m left";
    }
}
public partial class BudsWidget
{
    private int _skin = -1;
    private string? _notice;
    private bool _syncVolume;
    private void SwitchSpectrum(object sender, System.Windows.Input.MouseButtonEventArgs e) => IslandSpectrum.Waveform = !IslandSpectrum.Waveform;
    private void IslandVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncVolume && _expanded && _dashboard.VolumeEndpoint() is string id)
            AudioDevices.SetVolume(id, (float)e.NewValue);
    }
    private void RefreshIsland()
    {
        bool hidden = AppSettings.Current.IslandFullscreen && GameMode.IsForegroundFullScreen();
        Pill.Visibility = hidden ? Visibility.Hidden : Visibility.Visible;
        if (hidden) { Expand(false); return; }
        if (!IsVisible) return;
        RefreshCompactValues();
        int theme = AppSettings.Current.IslandSkin;
        if (theme != _skin)
        {
            _skin = theme;
            WidgetStrip.StylePill(Pill, theme);
            Strip.SetConnection(_live == true);
            UpdateTrack();
        }

        string? notice = AppSettings.Current.DynamicIsland ? _dashboard.Notice ?? (_dashboard.InCall ? "Call" : null) : null;
        if (notice != _notice || (!_volume.IsEnabled && notice != null)) Readout(Mode, notice ?? _mode, -4);
        _notice = notice;
        if (!_expanded) return;
        if (!IslandVolume.IsMouseCaptureWithin)
        {
            _syncVolume = true;
            float? volume = _dashboard.VolumeEndpoint() is string idVolume ? AudioDevices.GetVolume(idVolume) : null;
            IslandVolume.IsEnabled = volume != null;
            IslandVolume.Value = volume ?? 0;
            _syncVolume = false;
        }
        var t = _dashboard.Timeline();
        if (!Seek.IsMouseCaptureWithin)
        {
            Seek.Maximum = t.end; Seek.Value = t.position; Seek.IsEnabled = t.seek;
            Elapsed.Text = $"{(int)t.position / 60}:{(int)t.position % 60:00}";
        }
        CallMute.Visibility = _dashboard.InCall ? Visibility.Visible : Visibility.Collapsed;
        Like.IsEnabled = _dashboard.HasSession;
        Heart.Fill = _dashboard.TrackId is string id && AppSettings.Current.Favorites.Contains(id) ? Brushes.IndianRed : Brushes.Transparent;
        IslandLine.Text = _dashboard.Notice ?? (!string.IsNullOrEmpty(t.line) ? t.line : _dashboard.BatteryTime());
    }
    private void SeekEnd(object sender, System.Windows.Input.MouseButtonEventArgs e) => _dashboard.SeekTo(Seek.Value);
    private void LikeClick(object sender, RoutedEventArgs e)
    {
        if (_dashboard.TrackId is string id) _dashboard.ToggleLoved(id);
        RefreshIsland();
    }
    private void MuteClick(object sender, RoutedEventArgs e)
    {
        CallMute.Content = AudioDevices.ToggleMicMute() switch { true => "Muted", false => "Live", _ => "N/A" };
    }
}
