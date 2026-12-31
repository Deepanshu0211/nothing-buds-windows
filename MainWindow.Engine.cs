using NothingBuds.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using System.Windows.Threading;

namespace NothingBuds;

public partial class MainWindow
{
    private bool _engineReady;
    private CameraControls? _camera;
    private DateTime _lastFrame;
    private Window? _subtitles;
    private DateTime _clearCaption;
    internal EngineState Engine => _audio.Engine;
    private void InitEngine()
    {
        ShowPreview.IsChecked = Pref.CameraPreviewEnabled;
        LabSmart.IsVisibleChanged += (_, _) => { if (LabSmart.IsVisible) LoadCameras(); SyncPreview(); };
        StudioSpectrum.Source = Engine;
        AutoSound.IsChecked = Pref.AutoSound;
        DeepBass.IsChecked = Pref.DeepBass;
        SmartLevel.IsChecked = Pref.SmartLevel;
        RoomChoice.SelectedIndex = Math.Clamp(Pref.EnvironmentIndex, 0, 4);
        GameChoice.SelectedIndex = Math.Clamp(Pref.ArenaIndex, 0, 2);
        CaptionChoice.SelectedIndex = 0;
        HideFullscreen.IsChecked = Pref.IslandFullscreen;
        _engineReady = true;
        SaveEngine(false);
        EngineStatus.Text = "Start audio in Mixer";
    }
    private void SaveEngine(bool save = true)
    {
        if (!_engineReady) return;
        Pref.AutoSound = AutoSound.IsChecked == true;
        Pref.DeepBass = DeepBass.IsChecked == true;
        Pref.SmartLevel = SmartLevel.IsChecked == true;
        Pref.IslandFullscreen = HideFullscreen.IsChecked == true;
        Pref.EnvironmentIndex = RoomChoice.SelectedIndex;
        Pref.ArenaIndex = GameChoice.SelectedIndex;
        Engine.Options = new(Pref.AutoSound, Pref.DeepBass, Pref.SmartLevel, Pref.EnvironmentIndex, Pref.ArenaIndex);
        if (save) Pref.Save();
    }
    private void EngineClick(object sender, RoutedEventArgs e)
    {
        if (sender == CaptionStart) { ToggleCaptions(); return; }
        if (sender == TrackHead || sender == HandControl) { StartCamera(); return; }
        SaveEngine();
    }
    private void EngineSelection(object sender, SelectionChangedEventArgs e)
    {
        if (sender != CaptionChoice) SaveEngine();
    }
    private void EngineTick()
    {
        Engine.FullscreenGame = Pref.AutoSound && GameMode.IsForegroundFullScreen() && !GameMode.NotAGame(App.ForegroundProcess());
        EngineStatus.Text = !_audio.Running ? "Start audio in Mixer" : Pref.ArenaIndex > 0 || Engine.FullscreenGame ? "Gaming" : Pref.AutoSound ? Engine.Scene : "Manual";
        if (!_audio.Running && Engine.Captions != null) StopCaptions();
        if (_subtitles != null && DateTime.UtcNow > _clearCaption) _subtitles.Hide();
        if (_camera != null && (Pair == null || (TrackHead.IsChecked == true && !_audio.Running) || DateTime.UtcNow - _lastFrame > TimeSpan.FromMinutes(2)))
            StopCamera("Camera stopped");
    }
    private sealed record CameraChoice(string Id, string Name, string Label, bool Available = true)
    {
        public override string ToString() => Label;
    }

    private int _cameraRequest;
    private bool _loadingCameras;
    private void RefreshCameras(object sender, RoutedEventArgs e) => LoadCameras();

    private async void LoadCameras()
    {
        int request = ++_cameraRequest;
        var choices = new List<CameraChoice> { new("", "", "System default") };
        try
        {
            var devices = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(
                Windows.Devices.Enumeration.DeviceClass.VideoCapture);
            if (request != _cameraRequest) return;
            foreach (var group in devices.Where(d => d.IsEnabled).GroupBy(d => d.Name))
            {
                int number = 0;
                foreach (var device in group)
                    choices.Add(new(device.Id, device.Name, group.Count() == 1 ? device.Name : $"{device.Name} ({++number})"));
            }
        }
        catch { if (request != _cameraRequest) return; CameraState.Text = "Camera list unavailable"; }
        if (!choices.Any(c => c.Id == Pref.CameraDevice))
            choices.Add(new(Pref.CameraDevice, Pref.CameraName, Pref.CameraName + " (offline)", false));
        _loadingCameras = true;
        try
        {
            CameraPicker.ItemsSource = choices;
            CameraPicker.SelectedItem = choices.First(c => c.Id == Pref.CameraDevice);
        }
        finally { _loadingCameras = false; }
    }

    private void SelectCamera(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingCameras || CameraPicker.SelectedItem is not CameraChoice choice || choice.Id == Pref.CameraDevice) return;
        Pref.CameraDevice = choice.Id;
        Pref.CameraName = choice.Name;
        Pref.Save();
        if (_camera != null) StartCamera();
        else CameraState.Text = "Camera off";
    }

    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        Pref.CameraPreviewEnabled = ShowPreview.IsChecked == true;
        SyncPreview();
        Pref.Save();
    }

    private void SyncPreview()
    {
        bool show = _camera != null && LabSmart.IsVisible && Pref.CameraPreviewEnabled;
        PreviewPanel.Visibility = _camera != null ? Visibility.Visible : Visibility.Collapsed;
        CameraFrame.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) CameraPreview.Source = null;
        _camera?.SetPreview(show);
    }

    private void RenderPreview(string jpeg)
    {
        if (!CameraFrame.IsVisible || jpeg.Length > 250000) return;
        try
        {
            using var bytes = new System.IO.MemoryStream(Convert.FromBase64String(jpeg));
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.StreamSource = bytes;
            image.EndInit();
            image.Freeze();
            CameraPreview.Source = image;
        }
        catch (Exception) { CameraPreview.Source = null; }
    }

    private void StopCamera(string text)
    {
        var camera = _camera; _camera = null;
        camera?.Dispose(); SyncPreview(); Engine.Yaw = 0; Engine.Tracking = false;
        TrackHead.IsChecked = HandControl.IsChecked = false;
        CameraState.Text = text;
    }
    private async void StartCamera()
    {
        bool head = TrackHead.IsChecked == true, hand = HandControl.IsChecked == true;
        _camera?.Dispose(); _camera = null; SyncPreview(); Engine.Tracking = false; Engine.Yaw = 0;
        if (!head && !hand) { CameraState.Text = "Camera off"; return; }
        if (Pair == null) { StopCamera("Connect Buds 2a"); return; }
        if (head && !_audio.Running) { TrackHead.IsChecked = false; head = false; if (!hand) { CameraState.Text = "Start audio in Mixer"; return; } }
        var selected = CameraPicker.SelectedItem as CameraChoice;
        if (Pref.CameraDevice.Length > 0 && selected?.Available != true)
        {
            StopCamera("Camera offline · refresh the list");
            return;
        }
        _lastFrame = DateTime.UtcNow;
        var camera = _camera = new CameraControls();
        camera.Frame += RenderPreview;
        SyncPreview();
        CameraState.Text = "Preparing camera...";
        try
        {
            await camera.Start(new WindowInteropHelper(this).EnsureHandle(), head, hand, Pref.CameraName, Pref.CameraDevice, (angle, action) =>
            {
                if (camera != _camera) return;
                _lastFrame = DateTime.UtcNow;
                if (action == "missing") { StopCamera("Camera unavailable · refresh the list"); LoadCameras(); return; }
                if (action == "error") { StopCamera("Check camera access and WebView2"); return; }
                Engine.Yaw = angle ?? 0;
                Engine.Tracking = head && angle != null;
                if (hand && action is "next" or "prev" or "play") RunCommand(action);
                CameraState.Text = head && !_audio.Running ? "Start audio in Mixer" : head && angle == null ? "Face the camera" :
                    hand ? "Camera on · palm / two / one" : "Tracking · " + Math.Round(Engine.Yaw * 40) + "°";
            });
        }
        catch (Exception ex) { if (camera == _camera) { Log.Info($"Camera: {ex.GetType().Name}"); StopCamera("Camera or model unavailable"); } }
    }
    private void StopCaptions()
    {
        var old = Engine.Captions; Engine.Captions = null; old?.Dispose();
        _subtitles?.Close(); _subtitles = null;
        CaptionStart.Content = "Start captions"; CaptionChoice.IsEnabled = true; CaptionState.Text = "Off";
    }
    private async void ToggleCaptions()
    {
        if (Engine.Captions != null) { StopCaptions(); return; }
        if (!_audio.Running) { CaptionState.Text = "Start audio in Mixer"; return; }
        bool english = CaptionChoice.SelectedIndex == 1;
        CaptionChoice.IsEnabled = false; CaptionStart.Content = "Stop captions";
        CaptionState.Text = "Preparing local model...";
        var stream = Engine.Captions = new CaptionStream();
        try
        {
            await Task.Run(() => stream.Run(english, text => Dispatcher.BeginInvoke(() =>
            {
                if (Engine.Captions != stream) return;
                CaptionState.Text = "On · local";
                if (text == "Listening to Studio audio") return;
                if (_subtitles == null)
                {
                    var area = SystemParameters.WorkArea;
                    double width = Math.Min(820, area.Width * .78);
                    var label = new TextBlock { Foreground = Brushes.White, TextAlignment = TextAlignment.Center, FontSize = 21, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(16, 10, 16, 10) };
                    var window = _subtitles = new Window { Width = width, Height = 120, Left = area.Left + (area.Width - width) / 2, Top = area.Bottom - 155, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowActivated = false, ShowInTaskbar = false, Content = new Border { CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Black, Opacity = .93, Child = label } };
                    window.SourceInitialized += (_, _) => FloatingWindow.Apply(window, true);
                }
                ((TextBlock)((Border)_subtitles.Content).Child).Text = text;
                if (!_subtitles.IsVisible) _subtitles.Show();
                _clearCaption = DateTime.UtcNow.AddSeconds(7);
            })));
        }
        catch (Exception ex)
        {
            if (Engine.Captions == stream) { Log.Info($"Captions: {ex.GetType().Name}"); StopCaptions(); CaptionState.Text = "Model unavailable · retry"; }
        }
    }
    private void StopSensors() { StopCamera("Off"); StopCaptions(); }
    private void AskKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; AskStudio(sender, e); }
    }
    private void AskStudio(object sender, RoutedEventArgs e)
    {
        string text = sender is Button { Content: string title } && title != "Ask" ? title : Question.Text;
        string intent = StudioAssistant.Match(text);
        Question.Clear();
        if (intent == "battery")
        {
            string P(int? v) => v == null ? "--" : v + "%";
            Answer.Text = Pair is { } d ? $"L {P(d.BatteryLeft)}   R {P(d.BatteryRight)}   {BatteryTime()}" : "Connect Buds 2a"; return;
        }
        if (intent == "status")
        {
            Answer.Text = Pair is { } d ? $"{d.Name} · {d.Anc} · {EngineStatus.Text}" : "Connect Buds 2a"; return;
        }
        if (intent == "diagnose")
        {
            Answer.Text = Pair == null ? "Reconnect Buds 2a" : VolumeEndpoint() == null ? "Select stereo headphones in Windows" :
                !_audio.Running ? "Select All apps in Mixer" : InCall ? "A call may be using hands-free audio" : "Check the app uses Default output. Try Dry or turn off stacked effects."; return;
        }
        if (intent is "anc" or "aware" or "off")
        {
            if (Pair == null) { Answer.Text = "Connect Buds 2a"; return; }
            RunCommand(intent); Answer.Text = "Requested " + (intent == "aware" ? "Transparency" : intent.ToUpperInvariant()); return;
        }
        _engineReady = false;
        switch (intent)
        {
            case "bass": DeepBass.IsChecked = true; break;
            case "light": DeepBass.IsChecked = Loudness.IsChecked = false; break;
            case "game": GameChoice.SelectedIndex = 2; RoomChoice.SelectedIndex = 0; break;
            case "cinema": GameChoice.SelectedIndex = 0; RoomChoice.SelectedIndex = 2; SpeechBoost.IsChecked = true; break;
            case "voice": SpeechBoost.IsChecked = true; break;
            case "level": SmartLevel.IsChecked = true; break;
            case "auto": GameChoice.SelectedIndex = RoomChoice.SelectedIndex = 0; AutoSound.IsChecked = true; break;
            case "dry":
                AutoSound.IsChecked = SmartLevel.IsChecked = DeepBass.IsChecked = false;
                foreach (var effect in Effects) effect.IsChecked = false;
                RoomChoice.SelectedIndex = GameChoice.SelectedIndex = 0; break;
            default: _engineReady = true; Answer.Text = "Try “clearer voices”, “auto sound” or “check audio”."; return;
        }
        _engineReady = true; EndTrial(); UpdateMix(false); SaveEngine();
        Answer.Text = (_audio.Running ? "Applied · " : "Saved · start Mixer · ") + StudioAssistant.Label(intent);
    }
}
