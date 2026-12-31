using NothingBuds.Services;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Storage.Streams;

namespace NothingBuds;

public partial class MainWindow
{
    internal event Action? MediaUpdated;
    internal event Action<float>? Peak;
    internal bool Playing { get; private set; }
    internal bool HasSession { get; private set; }
    internal BitmapSource? Cover { get; private set; }
    private string? AudioId { get; set; }
    private string? _trackKey;
    private int _mediaRequest;
    private AudioDevices.PeakReader? _reader;
    private string? _meterMac;
    private DateTime _nextMeterCheck;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(72) };

    internal void UpdateMeter(bool widget)
    {
        bool run = Motion.Enabled && (widget || NowMeter.IsVisible);
        if (run) _tick.Start();
        else
        {
            _tick.Stop();
            _reader?.Dispose();
            _reader = null;
            _nextMeterCheck = default;
            for (int i = 0; i < 11; i++) { NowMeter.Push(0); Peak?.Invoke(0); }
        }
    }

    private void MeterTick(object? sender, EventArgs e)
    {
        var d = _devices.ActiveDevice;
        string? mac = d?.Connected == true ? d.Mac : null;
        if (_meterMac != mac || DateTime.UtcNow >= _nextMeterCheck)
        {
            _meterMac = mac;
            _nextMeterCheck = DateTime.UtcNow.AddSeconds(5);
            var id = mac == null ? null : AudioDevices.BudsOutput(d!.Name) is { Active:true } ep ? ep.Id : null;
            if (AudioId != id || _reader == null)
            {
                _reader?.Dispose();
                AudioId = id;
                _reader = id == null ? null : new AudioDevices.PeakReader(id);
            }
        }
        float peak = _reader?.Read() ?? 0;
        NowMeter.Push(peak);
        Peak?.Invoke(peak);
    }

    internal string? VolumeEndpoint()
    {
        var d = _devices.ActiveDevice;
        return d?.Connected == true && AudioDevices.BudsOutput(d.Name) is { Active:true } ep ? ep.Id : null;
    }

    private async Task PublishTrack(string? key, IRandomAccessStreamReference? thumbnail, bool playing)
    {
        Playing = playing;
        HasSession = key != null;
        bool changed = key != _trackKey;
        _trackKey = key;
        if (changed) Cover = null;
        DisplayTrack();
        if (!changed || thumbnail == null) return;
        try
        {
            using var stream = await thumbnail.OpenReadAsync();
            if (stream.Size > 12 * 1024 * 1024 || stream.Size == 0) return;
            using var input = stream.AsStreamForRead();
            var art = new BitmapImage();
            art.BeginInit();
            art.CacheOption = BitmapCacheOption.OnLoad;
            art.DecodePixelWidth = 160;
            art.StreamSource = input;
            art.EndInit();
            if (_trackKey != key || art.PixelHeight > 1024) return;
            art.Freeze();
            Cover = art;
            DisplayTrack();
        }
        catch (Exception ex) { Log.Info($"Thumbnail unavailable: {ex.GetType().Name}"); }
    }

    private void DisplayTrack()
    {
        NowDisc.Set(Cover, Playing);
        NowPlayButton.Background = NowMeter.Ink = NowDisc.Accent;
        MediaUpdated?.Invoke();
    }

    internal async Task TransportAsync(int direction)
    {
        try
        {
            var s = MusicSession();
            if (s == null) return;
            if (direction < 0) await s.TrySkipPreviousAsync();
            else if (direction > 0) await s.TrySkipNextAsync();
            else await s.TryTogglePlayPauseAsync();
            RefreshNowPlaying();
        }
        catch (Exception ex) { Log.Info($"Playback control unavailable: {ex.GetType().Name}"); }
    }
}
