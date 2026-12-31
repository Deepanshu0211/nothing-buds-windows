// Hearing test -> personal EQ. For each ear, three tones (250 Hz, 1 kHz, 4 kHz:
// the 2a's bass, mid and treble bands) climb 5 dB a second; you click when you
// first hear one. Bands you hear later than the 1 kHz reference get boosted.
// Volume is pinned at 50% for the test so results are comparable, then restored.

using NothingBuds.Bluetooth;
using NothingBuds.Services;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using Application = System.Windows.Application;
using FontFamily = System.Windows.Media.FontFamily;

namespace NothingBuds;

public sealed class HearingTestWindow : Window
{
    private const double FromDb = -80, StepDb = 5;
    private const int Steps = 15; // -80 .. -10 dBFS

    private readonly EarDevice _dev;
    private readonly (double hz, bool left, string label)[] _trials =
    {
        (1000, true, "Left ear, middle tone"), (250, true, "Left ear, low tone"), (4000, true, "Left ear, high tone"),
        (1000, false, "Right ear, middle tone"), (250, false, "Right ear, low tone"), (4000, false, "Right ear, high tone"),
    };
    private readonly double[] _thr = new double[6];
    private int _i = -1;
    private readonly Stopwatch _sw = new();
    private System.Media.SoundPlayer? _player;
    private readonly System.Windows.Threading.DispatcherTimer _timeout = new();
    private string? _endpoint;
    private float? _volBefore;

    private readonly TextBlock _title = new(), _body = new(), _step = new(), _big = new();
    private readonly Button _main = new(), _second = new();
    private int[]? _result;

    public HearingTestWindow(EarDevice dev)
    {
        _dev = dev;
        Title = "Hearing test";
        Width = 560; Height = 430;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Black;
        Brush Res(string k) => (Brush)Application.Current.FindResource(k);

        _title.FontSize = 22; _title.FontWeight = FontWeights.SemiBold; _title.Foreground = Brushes.White;
        _body.FontSize = 14; _body.Foreground = Res("MutedBrush"); _body.TextWrapping = TextWrapping.Wrap;
        _body.Margin = new Thickness(0, 8, 0, 0); _body.LineHeight = 21;
        _big.FontFamily = (FontFamily)Application.Current.FindResource("NDot"); _big.FontSize = 40;
        _big.Foreground = Brushes.White; _big.Margin = new Thickness(0, 26, 0, 0);
        _step.Style = (Style)Application.Current.FindResource("Meta"); _step.Margin = new Thickness(0, 8, 0, 0);
        _main.Padding = new Thickness(26, 0, 26, 0); _main.MinHeight = 44;
        _second.Style = (Style)Application.Current.FindResource("SecondaryButton");
        _second.Padding = new Thickness(20, 0, 20, 0); _second.MinHeight = 44; _second.Margin = new Thickness(0, 0, 10, 0);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        buttons.Children.Add(_second); buttons.Children.Add(_main);
        var root = new DockPanel { Margin = new Thickness(36, 32, 36, 30) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var top = new StackPanel();
        top.Children.Add(_title); top.Children.Add(_body); top.Children.Add(_big); top.Children.Add(_step);
        root.Children.Add(top);
        Content = root;

        _main.Click += (_, _) => Main();
        _second.Click += (_, _) => Close();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Space && _i >= 0 && _i < _trials.Length) { e.Handled = true; Heard(); } };
        _timeout.Interval = TimeSpan.FromSeconds(Steps + 0.5);
        _timeout.Tick += (_, _) => { _timeout.Stop(); Record(0); }; // never heard it
        Closed += (_, _) => { StopTone(); RestoreVolume(); };
        ShowIntro();
    }

    private void ShowIntro()
    {
        _title.Text = "Tune the sound to your ears";
        _body.Text = "Find a quiet spot and wear both buds. You'll hear six short tones, one ear at a time, getting louder each second. Click \"I hear it\" (or press Space) the moment you hear each one. It takes about two minutes. Volume is set to 50% for the test and put back after.";
        _big.Text = "";
        _step.Text = "";
        _main.Content = "Start";
        _second.Content = "Cancel";
    }

    private void Main()
    {
        if (_i < 0) { Begin(); return; }
        if (_i < _trials.Length) { Heard(); return; }
        if (_result != null) _ = ApplyAsync();
    }

    private void Begin()
    {
        _endpoint = AudioDevices.BudsOutput(_dev.Name)?.Id;
        if (_endpoint != null) { _volBefore = AudioDevices.GetVolume(_endpoint); AudioDevices.SetVolume(_endpoint, 0.5f); }
        _ = MediaControl.PauseAllAsync(); // silence for the test
        _i = 0;
        _main.Content = "I hear it";
        _second.Content = "Stop test";
        PlayTrial();
    }

    private void PlayTrial()
    {
        var t = _trials[_i];
        _title.Text = t.label;
        _body.Text = "Click \"I hear it\" as soon as you hear the tone.";
        _big.Text = $"{_i + 1} / {_trials.Length}";
        _step.Text = t.hz >= 1000 ? $"{t.hz / 1000:0} kHz" : $"{t.hz:0} Hz";
        StopTone();
        _player = new System.Media.SoundPlayer(Tones.Ladder(t.hz, t.left, FromDb, StepDb, Steps));
        _player.Load();
        _player.Play();
        _sw.Restart();
        _timeout.Start();
    }

    private void Heard()
    {
        _timeout.Stop();
        int step = (int)Math.Min(Steps - 1, _sw.Elapsed.TotalSeconds);
        Record(FromDb + step * StepDb);
    }

    private void Record(double thresholdDb)
    {
        StopTone();
        _thr[_i] = thresholdDb == 0 ? FromDb + Steps * StepDb : thresholdDb;
        _i++;
        if (_i < _trials.Length) { PlayTrial(); return; }
        Finish();
    }

    private void Finish()
    {
        RestoreVolume();
        // Thresholds per band, both ears averaged; higher = needed louder = boost that band.
        double mid = (_thr[0] + _thr[3]) / 2, low = (_thr[1] + _thr[4]) / 2, high = (_thr[2] + _thr[5]) / 2;
        int Gain(double t) => (int)Math.Clamp(Math.Round((t - mid) / 2.5), -4, 6);
        _result = new[] { Gain(low), 0, Gain(high) };
        _title.Text = "Your sound is ready";
        _body.Text = $"Compared with the middle tone, you heard the low tone {Describe(low - mid)} and the high tone {Describe(high - mid)}. Your personal curve evens that out.";
        _big.Text = $"{Fmt(_result[0])}  {Fmt(_result[1])}  {Fmt(_result[2])}";
        _step.Text = "bass      mid      treble";
        _main.Content = "Use my sound";
        _second.Content = "Close";
    }

    private static string Describe(double d) =>
        Math.Abs(d) < 5 ? "about the same" : d > 0 ? $"{d:F0} dB later" : $"{-d:F0} dB earlier";
    private static string Fmt(int v) => v > 0 ? $"+{v}" : v.ToString();

    private async Task ApplyAsync()
    {
        var r = _result!;
        var s = AppSettings.Current;
        s.HearingEq = r; s.HearingEqDate = DateTime.Now; s.Save();
        await TunedEq.ApplyAsync(_dev, r[0], r[1], r[2], "Personal");
        Close();
    }

    private void StopTone() { try { _player?.Stop(); } catch { } _player?.Dispose(); _player = null; }

    private void RestoreVolume()
    {
        if (_endpoint != null && _volBefore is float v) { AudioDevices.SetVolume(_endpoint, v); _volBefore = null; }
    }
}
