// Designed notification sounds ("earcons"), synthesised in code: short, soft,
// glassy bell tones instead of a robot voice. Each note is a sine with a few
// quiet overtones, a 4 ms attack and an exponential decay, so it rings and
// fades rather than beeps. Peaks stay around -14 dBFS: present, never loud.

using System.IO;

namespace NothingBuds.Services;

public enum Chime { Connected, Disconnected, Anc, Transparency, Off, LowBattery, Blip, SleepStart, SleepEnd }

public static class Chimes
{
    private const int Rate = 44100;
    private static readonly Dictionary<Chime, byte[]> Cache = new();
    private static System.Media.SoundPlayer? _player;

    // (frequency Hz, start s, length s, level 0..1)
    private static (double f, double t, double len, double lvl)[] Notes(Chime c) => c switch
    {
        Chime.Connected    => new[] { (659.3, 0.00, 0.45, 0.9), (987.8, 0.11, 0.70, 1.0) },          // E5 -> B5, rising
        Chime.Disconnected => new[] { (987.8, 0.00, 0.45, 0.9), (659.3, 0.11, 0.70, 0.9) },          // B5 -> E5, falling
        Chime.Anc          => new[] { (440.0, 0.00, 0.80, 0.8), (659.3, 0.03, 0.80, 0.55), (329.6, 0.06, 0.90, 0.5) }, // low, closing
        Chime.Transparency => new[] { (1046.5, 0.00, 0.60, 0.8), (1568.0, 0.06, 0.70, 0.6) },        // high, open
        Chime.Off          => new[] { (587.3, 0.00, 0.22, 0.8) },                                     // one soft tick
        Chime.LowBattery   => new[] { (783.99, 0.00, 0.40, 0.9), (587.3, 0.22, 0.65, 0.9) },          // G5 -> D5, gentle fall
        Chime.Blip         => new[] { (880.0, 0.00, 0.18, 0.7) },
        Chime.SleepStart   => new[] { (659.3, 0.00, 0.6, 0.7), (523.3, 0.25, 0.7, 0.65), (392.0, 0.50, 1.0, 0.6) },
        Chime.SleepEnd     => new[] { (523.3, 0.00, 0.8, 0.6), (392.0, 0.35, 1.2, 0.5) },
        _ => Array.Empty<(double, double, double, double)>(),
    };

    public static void Play(Chime c)
    {
        try
        {
            if (!Cache.TryGetValue(c, out var wav)) Cache[c] = wav = Render(Notes(c));
            _player?.Stop();
            _player = new System.Media.SoundPlayer(new MemoryStream(wav));
            _player.Play();
        }
        catch (Exception ex) { Log.Info($"Chime failed: {ex.Message}"); }
    }

    private static byte[] Render((double f, double t, double len, double lvl)[] notes)
    {
        double total = notes.Length == 0 ? 0.1 : notes.Max(n => n.t + n.len) + 0.05;
        int n = (int)(total * Rate);
        var buf = new double[n];
        // Bell-ish timbre: fundamental + soft 2nd and 3rd partials that fade faster.
        var partials = new (double mult, double amp, double decayMul)[] { (1, 1.0, 1.0), (2.0, 0.22, 1.8), (3.01, 0.07, 2.6) };
        foreach (var (f, t, len, lvl) in notes)
        {
            int start = (int)(t * Rate), count = (int)(len * Rate);
            double tau = len / 4.5; // ~-39 dB at the note's end
            for (int i = 0; i < count && start + i < n; i++)
            {
                double s = i / (double)Rate;
                double attack = Math.Min(1, s / 0.004);
                double v = 0;
                foreach (var (mult, amp, dm) in partials)
                    v += amp * Math.Exp(-s * dm / tau) * Math.Sin(2 * Math.PI * f * mult * s);
                buf[start + i] += v * attack * lvl;
            }
        }
        // Normalise to a calm -14 dBFS peak.
        double peak = buf.Length == 0 ? 1 : buf.Max(Math.Abs);
        double gain = peak > 0 ? Math.Pow(10, -14 / 20.0) / peak : 0;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int bytes = n * 4;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var x in buf)
        {
            short v = (short)Math.Clamp(x * gain * 32767, -32768, 32767);
            w.Write(v); w.Write(v);
        }
        return ms.ToArray();
    }
}

/// <summary>What the user hears for each event: a chime always (when sounds are on),
/// plus a short spoken battery line only if they asked for speech.</summary>
public static class Announce
{
    private static bool On => AppSettings.Current.Voice;

    public static void Connected(int? left, int? right)
    {
        if (!On) return;
        Chimes.Play(Chime.Connected);
        if (AppSettings.Current.SpeakBattery && (left.HasValue || right.HasValue))
            _ = SpeakLater(left.HasValue && right.HasValue
                ? $"Left {left} percent. Right {right} percent."
                : $"Battery {left ?? right} percent.");
    }

    public static void Anc(NothingBuds.Bluetooth.AncMode m)
    {
        if (!On) return;
        Chimes.Play(m switch
        {
            NothingBuds.Bluetooth.AncMode.Transparency => Chime.Transparency,
            NothingBuds.Bluetooth.AncMode.Off => Chime.Off,
            _ => Chime.Anc,
        });
    }

    public static void LowBattery(string side, int level)
    {
        if (!On) return;
        Chimes.Play(Chime.LowBattery);
        if (AppSettings.Current.SpeakBattery) _ = SpeakLater($"Battery low. {level} percent.");
    }

    public static void Blip() { if (On) Chimes.Play(Chime.Blip); }
    public static void Sleep(bool start) { if (On) Chimes.Play(start ? Chime.SleepStart : Chime.SleepEnd); }

    private static async Task SpeakLater(string text)
    {
        await Task.Delay(900); // after the chime has rung out
        await Voice.SayAsync(text, force: true);
    }
}
