using NothingBuds.Services;
using NothingBuds.Bluetooth;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using QRCoder;
using System.IO;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;

namespace NothingBuds;

public partial class MainWindow
{
    private readonly StudioAudio _audio = new();
    private StudioRemote? _remote;
    private readonly DispatcherTimer _studioTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Slider> _bands = [];
    private bool _studioDialog, _loadingMix;
    private static AppSettings Pref => AppSettings.Current;
    private EarDevice? Pair => _devices.ActiveDevice is { Connected: true, BaseModel: "B185" } d ? d : null;
    private CheckBox[] Effects => [Spatial, Loudness, SpeechBoost, NightMix, Podcast];
    private void InitStudio()
    {
        if (Pref.StudioBands?.Length != 10) Pref.StudioBands = new int[10];
        for (int i = 0; i < 10; i++)
        {
            int hz = StudioFilter.Hz[i];
            var panel = new DockPanel { Margin = new Thickness(0, 8, 14, 8) };
            var label = new TextBlock { Width = 42, Text = hz < 1000 ? $"{hz}" : $"{hz / 1000}k", VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Minimum = -8, Maximum = 8, IsSnapToTickEnabled = true, TickFrequency = 1, Value = Pref.StudioBands[i], AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
            System.Windows.Automation.AutomationProperties.SetName(slider, $"{hz} Hz");
            slider.ValueChanged += (_, _) => { if (!_loadingMix) UpdateMix(false); };
            slider.LostMouseCapture += (_, _) => Pref.Save();
            slider.KeyUp += (_, _) => Pref.Save();
            _bands.Add(slider);
            panel.Children.Add(label); panel.Children.Add(slider); BandsPanel.Children.Add(panel);
        }
        for (int i = 0; i < Effects.Length; i++) Effects[i].IsChecked = (Pref.StudioModes & 1 << i) != 0;
        UpdateMix(false);
        Skin.SelectedIndex = Pref.IslandSkin;
        LabIsland.IsVisibleChanged += (_, _) => { LabWidget.IsChecked = Pref.Widget; RefreshSaved(); };
        Ambient.IsChecked = Pref.AmbientVolume;
        Calls.IsChecked = Pref.CallWatch;
        SwitchLab(TabMixer);
        InitWidgetChoices();
        InitInsights();
        InitEngine();
        TheApp.SmartAnc.Level += (_, state) => Dispatcher.BeginInvoke(() => _ambientState = state);
        _studioTimer.Tick += StudioTick;
        _studioTimer.Start();
    }
    private void SwitchLab(Button button)
    {
        Grid[] pages = [LabMixer, LabEffects, LabIsland, LabSmart, LabInsights, LabPhone];
        Button[] tabs = [TabMixer, TabEffects, TabIsland, TabSmart, TabInsights, TabPhone];
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].Visibility = tabs[i] == button ? Visibility.Visible : Visibility.Collapsed;
            tabs[i].Style = (Style)FindResource(tabs[i] == button ? typeof(Button) : "SecondaryButton");
        }
    }
    private void UpdateMix(bool save)
    {
        Pref.StudioBands = _bands.Select(x => (int)x.Value).ToArray();
        var m = Effects.Select(x => x.IsChecked == true).ToArray();
        Pref.StudioModes = Enumerable.Range(0, m.Length).Sum(i => m[i] ? 1 << i : 0);
        _audio.Current = new(Pref.StudioBands, m[0], m[1], m[2], m[3], m[4]);
        if (save) Pref.Save();
    }
    private void SetBands(int[] values)
    {
        _loadingMix = true;
        for (int i = 0; i < 10; i++) _bands[i].Value = values[i];
        _loadingMix = false;
        UpdateMix(true);
    }
    private int _round;
    private int[] _profile = new int[10];
    private int[][] _choices = [];
    private void NextTrial()
    {
        if (_round == 3)
        {
            EndTrial(); SetBands(_profile); TrialText.Text = "Profile saved"; return;
        }
        int[][] ranges = [[0, 1, 2], [3, 4, 5, 6], [7, 8, 9]];
        int sign = Random.Shared.Next(2) == 0 ? 1 : -1;
        _choices = new[] { sign, -sign }.Select(s => _profile.Select((v, i) => ranges[_round].Contains(i) ? s * 3 : v).ToArray()).ToArray();
        TrialText.Text = $"Round {_round + 1} / 3";
        Trial.Visibility = Visibility.Visible;
        Blind.Content = "Cancel"; BandsPanel.IsEnabled = false;
        Hear(0);
    }
    private void Hear(int i)
    {
        _audio.Current = _audio.Current with { Bands = _choices[i] };
        TrialText.Text = $"Round {_round + 1} / 3   ·   {(i == 0 ? "A" : "B")}";
    }
    private void EndTrial()
    {
        Trial.Visibility = Visibility.Collapsed;
        BandsPanel.IsEnabled = true; Blind.Content = "Blind test"; TrialText.Text = "";
        UpdateMix(false);
    }
    private string? PickFile(string filter)
    {
        _studioDialog = true;
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = filter };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }
        finally { _studioDialog = false; }
    }
    private void StudioClick(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox box && Effects.Contains(box)) { EndTrial(); UpdateMix(true); return; }
        if (sender is Button tab && tab.Name.StartsWith("Tab")) { SwitchLab(tab); return; }
        switch (((FrameworkElement)sender).Name)
        {
            case nameof(FlatMix): EndTrial(); SetBands(new int[10]); break;
            case nameof(Blind):
                if (!BandsPanel.IsEnabled) { EndTrial(); break; }
                if (!_audio.Running) { TrialText.Text = "Start Studio audio first"; break; }
                _round = 0; _profile = new int[10]; NextTrial(); break;
            case nameof(HearA): case nameof(HearB): Hear(sender == HearA ? 0 : 1); break;
            case nameof(PickA): case nameof(PickB): _profile = _choices[sender == PickA ? 0 : 1]; _round++; NextTrial(); break;
            case nameof(LocalFile):
            case nameof(Cable):
                if (Pair == null || VolumeEndpoint() is not string id) { SourceText.Text = "Connect Buds 2a stereo"; break; }
                string? path = sender == Cable ? null : PickFile("Audio|*.wav;*.mp3;*.flac;*.m4a;*.aac;*.wma");
                if (sender == LocalFile && path == null) break;
                if (sender == Cable && StudioRoute.Active) { StopAudio(); break; }
                StopAudio();
                StartSource(id, path);
                break;
            case nameof(StopMix): StopAudio(); break;
            case nameof(PairPhone): TogglePhone(); break;
            case nameof(SignalScan): Radar_Click(sender, e); break;
            case nameof(SideIsland): Pref.DynamicIsland = SideIsland.IsChecked == true; Pref.Save(); break;
            case nameof(LabWidget): Pref.Widget = ((CheckBox)sender).IsChecked == true; Pref.Save(); break;
            case nameof(Calls): Pref.CallWatch = Calls.IsChecked == true; Pref.Save(); break;
            case nameof(Ambient): Pref.AmbientVolume = Ambient.IsChecked == true; _ambientState = ""; Pref.Save(); break;
            case nameof(VoiceOn): ToggleSpeech(); break;
            case nameof(FocusToggle): ToggleFocus(); break;
            case nameof(Lyrics): LoadLyrics(); break;
            case nameof(ClearLyrics): _lines.Clear(); LyricsText.Text = ""; break;
            case nameof(Forget): if (Loved.SelectedItem is string t) ToggleLoved(t); break;
            case nameof(Alerts): ToggleAlerts(); break;
        }
    }
    private void SkinChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Skin.SelectedIndex < 0 || Pref.IslandSkin == Skin.SelectedIndex) return;
        Pref.IslandSkin = Skin.SelectedIndex; Pref.Save();
    }
    private void TogglePhone()
    {
        if (_remote != null)
        {
            _remote.Dispose(); _remote = null; PhoneCode.Source = null; PairPhone.Content = "Start pairing"; PhoneStatus.Text = ""; return;
        }
        try
        {
            _remote = new StudioRemote(cmd => Dispatcher.BeginInvoke(() => RunCommand(cmd)));
            using var qr = QRCodeGenerator.GenerateQrCode(_remote.Link, QRCodeGenerator.ECCLevel.M);
            using var png = new PngByteQRCode(qr);
            using var ms = new MemoryStream(png.GetGraphic(6));
            var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.StreamSource = ms; img.EndInit();
            PhoneCode.Source = img; PairPhone.Content = "Stop pairing"; PhoneStatus.Text = $"Expires {DateTime.Now.AddMinutes(15):HH:mm}";
        }
        catch { if (_remote != null) TogglePhone(); PhoneStatus.Text = "Private network unavailable"; }
    }
    private void SetSystemMix(bool value)
    {
        if (Pref.SystemMix == value) return;
        Pref.SystemMix = value;
        Pref.Save();
    }

    private void StartSource(string id, string? path)
    {
        try
        {
            _audio.Volume = AudioDevices.GetVolume(id) ?? 1;
            _audio.Start(id, path);
            if (path == null)
            {
                StudioRoute.Begin(_audio.CableId!, id);
                SetSystemMix(true);
                Cable.Content = "All apps on";
            }
            SourceText.Text = Path.GetFileName(path) ?? "Windows audio to Buds 2a";
        }
        catch (Exception ex)
        {
            StopAudio();
            SourceText.Text = ex.Message;
            Log.Info($"Studio audio: {ex.Message}");
        }
    }

    private void StopAudio(bool waiting = false)
    {
        StudioRoute.End();
        _audio.Dispose();
        EndTrial();
        if (!waiting) SetSystemMix(false);
        Cable.Content = "All apps";
        SourceText.Text = waiting ? "Waiting for Buds 2a" : "Choose a source";
    }
    private int _seconds;
    private void StudioTick(object? sender, EventArgs e)
    {
        _seconds++;
        if (_remote?.Expired == true) TogglePhone();
        if (_audio.Target is string id)
        {
            if (Pair == null || VolumeEndpoint() != id) StopAudio(Pref.SystemMix);
            else if (!_audio.Running || StudioRoute.Active && !StudioRoute.Selected) StopAudio();
            else _audio.Volume = AudioDevices.GetVolume(id) ?? 1;
        }
        else if (Pref.SystemMix && _seconds % 3 == 0)
        {
            if (Pair != null && VolumeEndpoint() is string buds && AudioDevices.DefaultOutputId() == buds)
                StartSource(buds, null);
            else SourceText.Text = "Waiting for Buds 2a as output";
        }
        EngineTick();
        SmartTick();
        UpdateInsights();
        IslandTick?.Invoke();
    }
    internal void StopStudio()
    {
        StopSensors();
        _studioTimer.Stop(); StudioRoute.End(); _audio.Dispose(); _remote?.Dispose(); _speech?.Dispose(); _speech = null;
        RestoreVolume();
        if (Focusing) ToggleFocus();
    }
}
