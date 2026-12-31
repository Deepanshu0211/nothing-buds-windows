using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Dsp;
using NAudio.Wave.SampleProviders;

namespace NothingBuds.Services;

internal sealed record Mix(int[] Bands, bool Space, bool Dialogue, bool Night, bool Podcast, bool Bass);
internal sealed class StudioFilter(ISampleProvider source, Func<Mix> settings, Func<float> volume, EngineState? state = null) : ISampleProvider
{
    internal static readonly int[] Hz = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    public WaveFormat WaveFormat => source.WaveFormat;
    private readonly SoundEngine engine = new(source.WaveFormat.SampleRate, state ?? new());
    private Mix? last;
    private BiQuadFilter[][] filters = [[], []];
    private readonly float[] delay = new float[Math.Max(2, source.WaveFormat.SampleRate / 1600 * 2)];
    private int cursor, boost = -1;
    private float envelope;
    public int Read(float[] buffer, int offset, int count)
    {
        int n = source.Read(buffer, offset, count);
        var mix = settings();
        int bass = mix.Bass ? (int)Math.Round(5 * (1 - volume())) : 0;
        int rate = WaveFormat.SampleRate;
        if (last != mix || bass != boost)
        {
            last = mix;
            boost = bass;
            for (int c = 0; c < 2; c++)
            {
                var bank = new List<BiQuadFilter>();
                for (int i = 0; i < Hz.Length; i++)
                {
                    int gain = mix.Bands[i] + (i == 1 ? bass : 0)
                        + (mix.Dialogue && i is 5 or 6 ? 3 : 0)
                        + (mix.Podcast ? i switch { 1 => -5, 3 => -2, 6 => 3, 9 => -3, _ => 0 } : 0);
                    if (gain != 0 && Hz[i] < rate * .48) bank.Add(BiQuadFilter.PeakingEQ(rate, Hz[i], 1.4f, gain));
                }
                filters[c] = bank.ToArray();
            }
        }
        float release = MathF.Exp(-1f / (rate * .18f));
        for (int j = offset; j < offset + n - 1; j += 2)
        {
            float l = buffer[j], r = buffer[j + 1];
            foreach (var f in filters[0]) l = f.Transform(l);
            foreach (var f in filters[1]) r = f.Transform(r);
            if (mix.Space || state?.Tracking == true)
            {
                float side = (l - r) * .18f;
                (l, r) = (l + side + .17f * delay[cursor + 1], r - side + .17f * delay[cursor]);
                delay[cursor] = buffer[j]; delay[cursor + 1] = buffer[j + 1];
                cursor = (cursor + 2) % delay.Length;
            }
            if (mix.Dialogue || mix.Podcast)
            {
                float mid = (l + r) * .5f;
                float side = (l - r) * (mix.Podcast ? .12f : .29f);
                l = mid + side; r = mid - side;
            }
            envelope = Math.Max(envelope * release, Math.Max(Math.Abs(l), Math.Abs(r)));
            float scale = mix.Night || mix.Podcast ? .72f / MathF.Pow(Math.Max(1, envelope / .12f), .65f) : .65f;
            buffer[j] = Math.Clamp(l * scale, -.98f, .98f);
            buffer[j + 1] = Math.Clamp(r * scale, -.98f, .98f);
        }
        engine.Process(buffer, offset, n);
        return n;
    }
}

internal sealed class StudioAudio : IDisposable
{
    private WasapiOut? output;
    private WasapiLoopbackCapture? capture;
    private AudioFileReader? file;
    private MMDevice? endpoint, input;
    private volatile bool captureFailed;
    internal string? CableId => input?.ID;
    internal volatile Mix Current = new(new int[10], false, false, false, false, false);
    internal readonly EngineState Engine = new();
    internal volatile float Volume = 1;
    internal string? Target { get; private set; }
    internal bool Running => !captureFailed && output?.PlaybackState == PlaybackState.Playing;

    internal void Start(string id, string? path)
    {
        Dispose();
        using var devices = new MMDeviceEnumerator();
        endpoint = devices.GetDevice(id);
        ISampleProvider source;
        if (path != null) source = file = new AudioFileReader(path);
        else
        {
            input = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                .FirstOrDefault(x => x.ID != id && x.FriendlyName.StartsWith("CABLE Input (VB-Audio", StringComparison.OrdinalIgnoreCase));
            if (input == null) throw new InvalidOperationException("VB-CABLE input missing");
            capture = new WasapiLoopbackCapture(input);
            var current = capture;
            captureFailed = false;
            capture.RecordingStopped += (_, _) => { if (capture == current) captureFailed = true; };
            var queue = new BufferedWaveProvider(capture.WaveFormat) { BufferDuration = TimeSpan.FromMilliseconds(250), DiscardOnBufferOverflow = true };
            capture.DataAvailable += (_, e) => queue.AddSamples(e.Buffer, 0, e.BytesRecorded);
            source = queue.ToSampleProvider();
        }
        if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
        if (source.WaveFormat.Channels != 2) throw new InvalidOperationException("Choose stereo audio");
        output = new WasapiOut(endpoint, AudioClientShareMode.Shared, true, path == null ? 35 : 65);
        output.Init(new StudioFilter(source, () => Current, () => Volume, Engine).ToWaveProvider());
        capture?.StartRecording();
        output.Play();
        Target = id;
    }
    public void Dispose()
    {
        Target = null;
        Engine.Scene = "Waiting";
        output?.Dispose(); output = null;
        var old = capture; capture = null; old?.Dispose(); captureFailed = false;
        file?.Dispose(); file = null;
        endpoint?.Dispose(); endpoint = null;
        input?.Dispose(); input = null;
        Array.Clear(Engine.Spectrum); Array.Clear(Engine.Wave);
    }
}
