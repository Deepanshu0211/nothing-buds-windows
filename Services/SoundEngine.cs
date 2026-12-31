using NAudio.Dsp;

namespace NothingBuds.Services;

internal sealed record EngineOptions(bool Auto = false, bool Harmonics = false, bool Level = false, int Room = 0, int Game = 0);
internal sealed class EngineState
{
    internal volatile EngineOptions Options = new();
    internal volatile float Yaw;
    internal volatile bool Tracking, FullscreenGame;
    internal volatile string Scene = "Waiting";
    internal volatile CaptionStream? Captions;
    internal readonly float[] Wave = new float[128];
    internal readonly float[] Spectrum = new float[16];
}

// Classify short stereo windows using stereo width, low-frequency energy,
// crest factor and silence fraction. Smooth decisions over consecutive windows.
internal sealed class SoundEngine
{
    private readonly EngineState state;
    private readonly int rate;
    private readonly BiQuadFilter low, dc, focusL, focusR;
    private readonly float[] left, right;
    private readonly float[] fftWindow = new float[1024];
    private readonly Complex[] fft = new Complex[1024];
    private readonly float[] earL = new float[256], earR = new float[256];
    private int earIndex;
    private int pos, elapsed, quiet, fftIndex, frames;
    private double energy, sideEnergy, bassEnergy;
    private float peak, gain = 1, rms, angle, voiceWeight, musicWeight, gameWeight, smoothedPeak;
    private string candidate = "";
    private int votes, room;
    private static readonly (string scene, double width, double bass, double crest, double silence)[] Profiles = [
        ("Voice",0,.05,5,.25),("Voice",.04,.13,4,.12),("Voice",.01,.02,8,.52),
        ("Music",.19,.24,3,.01),("Music",.06,.4,3,.02),("Music",.25,.09,4,.01),
        ("Cinema",.25,.16,7,.22),("Cinema",.35,.35,8,.13),("Cinema",.10,.08,6,.10)
    ];
    internal SoundEngine(int rate, EngineState state)
    {
        this.rate = rate; this.state = state;
        low = BiQuadFilter.LowPassFilter(rate, 105, .707f);
        dc = BiQuadFilter.HighPassFilter(rate, 70, .707f);
        focusL = BiQuadFilter.PeakingEQ(rate, 2600, 1.1f, 4);
        focusR = BiQuadFilter.PeakingEQ(rate, 2600, 1.1f, 4);
        left = new float[rate / 4]; right = new float[left.Length];
    }
    private void Classify(float l, float r, float bass)
    {
        float power = (l * l + r * r) * .5f;
        energy += power; sideEnergy += (l - r) * (l - r) * .25f; bassEnergy += bass * bass;
        peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
        if (power < .000005f) quiet++;
        if (++elapsed < rate) return;
        if (energy > .00001 * rate)
        {
            double w = sideEnergy / energy, b = bassEnergy / energy, c = peak / Math.Sqrt(energy / rate), s = (double)quiet / rate;
            double best = double.MaxValue;
            string next = "Music";
            foreach (var p in Profiles)
            {
                double distance = Math.Pow((p.width - w) * 6, 2) + Math.Pow((p.bass - b) * 3, 2) + Math.Pow((p.crest - c) * .32, 2) + Math.Pow((p.silence - s) * 3, 2);
                if (distance < best) { best = distance; next = p.scene; }
            }
            if (candidate != next) { candidate = next; votes = 0; }
            if (++votes >= 2) state.Scene = next;
        }
        else { votes = 0; state.Scene = "Waiting"; }
        energy = sideEnergy = bassEnergy = peak = quiet = elapsed = 0;
    }
    private void Measure(float mid)
    {
        fftWindow[fftIndex++] = mid;
        if (fftIndex < 1024) return;
        fftIndex = 0;
        if (++frames < Math.Max(1, rate / 24000)) return;
        frames = 0;
        for (int i = 0; i < 128; i++) state.Wave[i] = fftWindow[8 * i];
        for (int i = 0; i < 1024; i++) fft[i] = new Complex { X = fftWindow[i] * (float)FastFourierTransform.HannWindow(i, 1024) };
        FastFourierTransform.FFT(true, 10, fft);
        int start = 1;
        for (int i = 0; i < 16; i++)
        {
            int end = Math.Max(start + 1, (int)Math.Pow(512, (i + 1) / 16.0));
            float power = 0;
            for (; start < end; start++) power = Math.Max(power, fft[start].X * fft[start].X + fft[start].Y * fft[start].Y);
            state.Spectrum[i] = Math.Clamp((MathF.Log10(power + 1e-10f) + 8) / 6, 0, 1);
        }
    }
    internal void Process(float[] data, int offset, int count)
    {
        var opt = state.Options;
        var captions = state.Captions;
        bool gaming = opt.Game > 0 || (opt.Auto && state.FullscreenGame);
        float g = gaming ? 1 : 0, v = !gaming && opt.Auto && state.Scene == "Voice" ? 1 : 0;
        float m = !gaming && opt.Auto && state.Scene == "Music" ? 1 : 0;
        int environment = gaming ? 0 : opt.Room == 0 && opt.Auto && state.Scene == "Cinema" ? 2 : opt.Room;
        if (room != environment) { Array.Clear(left); Array.Clear(right); room = environment; }
        (int ms, float tail, float wet) = room switch { 1 => (13, .22f, .13f), 2 => (34, .39f, .21f), 3 => (61, .61f, .27f), 4 => (90, .78f, .31f), _ => (0, 0f, 0f) };
        int delay = rate * ms / 1000;
        float follow = 1f / (rate * .08f), release = MathF.Exp(-1f / (rate * .13f));
        bool bypass = !opt.Auto && !opt.Harmonics && !opt.Level && !gaming && room == 0 && !state.Tracking && Math.Abs(angle) < .001f && gain is > .999f and < 1.001f && gameWeight + voiceWeight + musicWeight < .001f;
        for (int i = offset; i < offset + count - 1; i += 2)
        {
            float l = data[i], r = data[i + 1], mid = (l + r) * .5f, side = (l - r) * .5f;
            captions?.Push(mid, rate);
            Measure(mid);
            if (bypass) continue;
            float bass = low.Transform(mid);
            if (opt.Auto) Classify(l, r, bass);
            voiceWeight += (v - voiceWeight) * follow; musicWeight += (m - musicWeight) * follow; gameWeight += (g - gameWeight) * follow;
            float harmonic = dc.Transform(Math.Abs(bass));
            if (opt.Harmonics) mid += .48f * harmonic + .14f * bass;
            mid += bass * (musicWeight * .14f - gameWeight * .32f);
            side *= 1 - .4f * voiceWeight + .08f * musicWeight + .16f * gameWeight;
            l = mid + side; r = mid - side;
            float clarity = Math.Min(1, voiceWeight * .65f + gameWeight);
            l += (focusL.Transform(l) - l) * clarity; r += (focusR.Transform(r) - r) * clarity;
            if (room != 0)
            {
                float a = left[(pos + left.Length - delay) % left.Length], b = right[(pos + right.Length - delay * 11 / 10) % right.Length];
                left[pos] = l + tail * (.67f * a + .33f * b); right[pos] = r + tail * (.67f * b - .33f * a);
                pos = (pos + 1) % left.Length;
                l += wet * (a + .24f * b); r += wet * (b - .24f * a);
            }
            angle += ((state.Tracking ? state.Yaw : 0) - angle) * follow;
            earL[earIndex] = l; earR[earIndex] = r;
            float lag = Math.Min(250, Math.Abs(angle) * rate * .00056f);
            int recent = (earIndex - (int)lag) & 255, older = (recent - 1) & 255;
            float fraction = lag - (int)lag;
            if (angle > 0) l = earL[recent] * (1 - fraction) + earL[older] * fraction;
            else r = earR[recent] * (1 - fraction) + earR[older] * fraction;
            earIndex = (earIndex + 1) & 255;
            l *= 1 - .32f * angle; r *= 1 + .32f * angle;
            rms += ((l * l + r * r) * .5f - rms) * follow;
            smoothedPeak = Math.Max(smoothedPeak * release, Math.Max(Math.Abs(l), Math.Abs(r)));
            float target = opt.Level && rms > .00002f ? Math.Clamp(.14f / MathF.Sqrt(rms), .28f, 1.35f) : 1;
            gain += (target - gain) * (target < gain ? follow * 4 : follow * .1f);
            float scale = gain;
            if (gaming) scale /= MathF.Sqrt(Math.Max(1, smoothedPeak / (opt.Game == 2 ? .22f : .42f)));
            data[i] = Math.Clamp(l * scale, -.98f, .98f); data[i + 1] = Math.Clamp(r * scale, -.98f, .98f);
        }
    }
}
