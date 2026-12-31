// "Premium" features that make a budget pair feel like a flagship, all done on
// the PC side: spoken announcements, pause-all, a sleep timer, tuned EQ curves,
// tone generation for the hearing test, and "last seen" for the Find card.

using NothingBuds.Bluetooth;
using System.IO;
using Windows.Media.Control;

namespace NothingBuds.Services;

/// <summary>A voice in the buds: "Connected. Left 80 percent, right 90 percent."</summary>
public static class Voice
{
    private static Windows.Media.SpeechSynthesis.SpeechSynthesizer? _tts;
    private static Windows.Media.Playback.MediaPlayer? _player;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _last = DateTime.MinValue;
    private static string _lastText = "";

    public static async Task SayAsync(string text, bool force = false)
    {
        if (!force && !AppSettings.Current.Voice) return;
        // Never repeat the same line within 4 s (several triggers can fire at once).
        if (text == _lastText && DateTime.UtcNow - _last < TimeSpan.FromSeconds(4)) return;
        _last = DateTime.UtcNow; _lastText = text;
        await Gate.WaitAsync();
        try
        {
            if (_tts == null)
            {
                _tts = new Windows.Media.SpeechSynthesis.SpeechSynthesizer();
                var soft = Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices
                    .FirstOrDefault(v => v.DisplayName.Contains("Zira") || v.DisplayName.Contains("Aria") || v.DisplayName.Contains("Jenny"));
                if (soft != null) _tts.Voice = soft;
                _tts.Options.SpeakingRate = 0.92;
                _tts.Options.AudioVolume = 0.75;
            }
            _player ??= new Windows.Media.Playback.MediaPlayer { Volume = 0.9 };
            var stream = await _tts.SynthesizeTextToStreamAsync(text);
            _player.Source = Windows.Media.Core.MediaSource.CreateFromStream(stream, stream.ContentType);
            _player.Play();
            Log.Info($"Voice: {text}");
            await Task.Delay(400);
        }
        catch (Exception ex) { Log.Info($"Voice failed: {ex.Message}"); }
        finally { Gate.Release(); }
    }

    public static string Anc(AncMode m) => m switch
    {
        AncMode.Transparency => "Transparency",
        AncMode.Off => "Noise control off",
        AncMode.Adaptive => "Adaptive noise cancelling",
        _ => "Noise cancelling",
    };
}

/// <summary>Pause or play every Windows media session (our own remote session excluded).</summary>
public static class MediaControl
{
    private static GlobalSystemMediaTransportControlsSessionManager? _m;
    private static async Task<GlobalSystemMediaTransportControlsSessionManager> M() =>
        _m ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

    private static bool Ours(GlobalSystemMediaTransportControlsSession s) =>
        s.SourceAppUserModelId.Contains("NothingBuds", StringComparison.OrdinalIgnoreCase);

    /// <summary>Pauses whatever is playing; returns the app ids it paused.</summary>
    public static async Task<List<string>> PauseAllAsync()
    {
        var paused = new List<string>();
        try
        {
            foreach (var s in (await M()).GetSessions())
                if (!Ours(s) && s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    && await s.TryPauseAsync())
                    paused.Add(s.SourceAppUserModelId);
        }
        catch (Exception ex) { Log.Info($"Pause all: {ex.Message}"); }
        return paused;
    }

    public static async Task<bool> AnyPlayingAsync()
    {
        try
        {
            return (await M()).GetSessions().Any(s => !Ours(s) &&
                s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        }
        catch { return false; }
    }
}

/// <summary>Fades the music out, pauses everything and leaves the buds on ANC.</summary>
public sealed class SleepTimer
{
    private readonly DeviceManager _devices;
    private CancellationTokenSource? _cts;
    public DateTime? EndsAt { get; private set; }
    public event Action? Changed;

    public SleepTimer(DeviceManager devices) => _devices = devices;

    public bool Running => EndsAt != null;

    public void Start(int minutes)
    {
        Cancel(silent: true);
        var cts = _cts = new CancellationTokenSource();
        EndsAt = DateTime.Now.AddMinutes(minutes);
        Log.Info($"Sleep timer: {minutes} min");
        Announce.Sleep(start: true);
        Changed?.Invoke();
        _ = RunAsync(minutes, cts.Token);
    }

    public void Cancel(bool silent = false)
    {
        if (_cts == null) return;
        _cts.Cancel(); _cts = null;
        EndsAt = null;
        if (!silent) { Log.Info("Sleep timer cancelled"); Announce.Blip(); }
        Changed?.Invoke();
    }

    private async Task RunAsync(int minutes, CancellationToken ct)
    {
        try
        {
            var fade = TimeSpan.FromSeconds(Math.Min(60, minutes * 60 / 4));
            await Task.Delay(TimeSpan.FromMinutes(minutes) - fade, ct);
            var d = _devices.ActiveDevice;
            string? ep = d != null ? AudioDevices.BudsOutput(d.Name)?.Id : null;
            float? start = ep != null ? AudioDevices.GetVolume(ep) : null;
            // Gentle fade over the last minute, like falling asleep to a radio.
            for (int i = 1; i <= 20 && ep != null && start is float v0; i++)
            {
                await Task.Delay(fade / 20, ct);
                AudioDevices.SetVolume(ep, v0 * (1 - i / 20f));
            }
            await MediaControl.PauseAllAsync();
            if (ep != null && start is float v) { AudioDevices.SetVolume(ep, v * 0.5f); Announce.Sleep(start: false); }
            await Task.Delay(2500);
            if (ep != null && start is float v2) AudioDevices.SetVolume(ep, v2); // ready for tomorrow
            if (d?.Connected == true && d.Profile.HasAnc && d.Anc is AncMode.Transparency or AncMode.Off)
                await d.SetAncAsync(AncMode.High);
            Log.Info("Sleep timer: music paused");
        }
        catch (TaskCanceledException) { return; }
        finally { if (!ct.IsCancellationRequested) { EndsAt = null; _cts = null; Changed?.Invoke(); } }
    }
}

/// <summary>Tuned curves for the 3-band custom EQ (-6..+6 dB per band).</summary>
public static class TunedEq
{
    public sealed record Curve(string Name, string Note, int Bass, int Mid, int Treble);

    public static readonly Curve[] All =
    {
        new("Reference", "Close to the Harman target most listeners prefer", 3, 0, 2),
        new("Bass head", "Big low end, treble kept clean", 6, 0, -1),
        new("Warm", "Smooth and relaxed for long sessions", 2, 1, -2),
        new("Vocal", "Voices forward, for podcasts and calls", -2, 4, 1),
        new("Footsteps", "Games: lifts the range where steps and reloads live", -3, 1, 5),
        new("Bright", "More air and detail", -1, 0, 4),
        new("Late night", "Soft, no boom, no harsh edges", -3, 1, -3),
        new("Flat", "No change at all", 0, 0, 0),
    };

    public static async Task ApplyAsync(EarDevice d, int bass, int mid, int treble, string name)
    {
        if (!d.Connected || !d.CustomSupported) return;
        if (d.EqValue != d.CustomValue) await d.SetEqAsync(d.CustomValue);
        await d.SetCustomEqAsync(bass, mid, treble);
        await d.FireGetCustomEq();
        Log.Info($"EQ curve: {name} ({bass:+0;-0;0}/{mid:+0;-0;0}/{treble:+0;-0;0})");
        Announce.Blip();
    }
}

/// <summary>Sine tones as in-memory WAVs, for the hearing test.</summary>
public static class Tones
{
    /// <summary>An ascending ladder: one 0.6 s tone per step, from <paramref name="fromDb"/>
    /// up by <paramref name="stepDb"/> each second, in one ear only.</summary>
    public static MemoryStream Ladder(double hz, bool left, double fromDb, double stepDb, int steps)
    {
        const int rate = 44100;
        int perStep = rate; // 1 s per step
        var pcm = new short[perStep * steps * 2];
        for (int st = 0; st < steps; st++)
        {
            double amp = 32767 * Math.Pow(10, (fromDb + st * stepDb) / 20);
            int toneLen = (int)(rate * 0.6), ramp = rate / 50; // 20 ms fades, no clicks
            for (int i = 0; i < toneLen; i++)
            {
                double env = Math.Min(1, Math.Min(i, toneLen - i) / (double)ramp);
                short v = (short)(amp * env * Math.Sin(2 * Math.PI * hz * i / rate));
                int idx = (st * perStep + i) * 2;
                pcm[idx + (left ? 0 : 1)] = v;
            }
        }
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int bytes = pcm.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var s in pcm) w.Write(s);
        ms.Position = 0;
        return ms;
    }
}

/// <summary>Remembers when and on which network each pair was last connected.</summary>
public static class LastSeen
{
    public static void Record(EarDevice d, bool connected)
    {
        var s = AppSettings.Current;
        s.LastSeen[d.Mac] = new LastSeenInfo
        {
            Time = DateTime.Now, Connected = connected, Network = NetworkName(),
            Left = d.BatteryLeft, Right = d.BatteryRight,
        };
        s.Save();
    }

    private static string? NetworkName()
    {
        try
        {
            var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            return p?.ProfileName;
        }
        catch { return null; }
    }

    public static string Describe(LastSeenInfo? i)
    {
        if (i == null) return "Not seen yet";
        string when = i.Time.Date == DateTime.Today ? $"today {i.Time:HH:mm}"
                    : i.Time.Date == DateTime.Today.AddDays(-1) ? $"yesterday {i.Time:HH:mm}"
                    : i.Time.ToString("d MMM HH:mm");
        string where = string.IsNullOrWhiteSpace(i.Network) ? "" : $" on {i.Network}";
        string batt = i.Left.HasValue || i.Right.HasValue ? $", L {i.Left?.ToString() ?? "-"}% R {i.Right?.ToString() ?? "-"}%" : "";
        return $"Last seen {when}{where}{batt}";
    }
}
