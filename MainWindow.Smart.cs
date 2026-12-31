using NothingBuds.Services;
using NothingBuds.Bluetooth;
using System.Speech.Recognition;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System.Windows.Automation;
using System.Diagnostics;

namespace NothingBuds;

public partial class MainWindow
{
    private SpeechRecognitionEngine? _speech;
    private DateTime _focusEnd;
    private EarDevice? _focused;
    private AncMode _previousMode;
    internal bool Focusing => _focused != null;
    private void ToggleFocus()
    {
        if (_focused is { } old)
        {
            _focused = null;
            if (old.Connected && old.Anc == AncMode.High) _ = old.SetAncAsync(_previousMode);
            FocusToggle.Content = "Start focus"; FocusClock.Text = "25:00";
            return;
        }
        if (Pair is not { } d) { FocusHint.Text = "Connect Buds 2a"; return; }
        _focused = d; _previousMode = d.Anc; _focusEnd = DateTime.UtcNow.AddMinutes(25);
        _ = d.SetAncAsync(AncMode.High);
        FocusHint.Text = "High ANC · silence app alerts";
        FocusToggle.Content = "End focus";
    }
    private async void RunCommand(string command)
    {
        if (Pair is not { } d) return;
        try
        {
            switch (command)
            {
                case "next": await TransportAsync(1); break;
                case "prev": await TransportAsync(-1); break;
                case "play": await TransportAsync(0); break;
                case "pause": if (MusicSession() is { } s) await s.TryPauseAsync(); break;
                case "battery":
                    static string Percent(int? amount) => amount is int v ? $"{v} percent" : "unknown";
                    await Voice.SayAsync($"Left {Percent(d.BatteryLeft)}. Right {Percent(d.BatteryRight)}.", true); break;
                case "aware": await d.SetAncAsync(AncMode.Transparency); break;
                case "off": await d.SetAncAsync(AncMode.Off); break;
                case "A N C": case "anc": await d.SetAncAsync(AncMode.High); break;
            }
        }
        catch (Exception ex) { Log.Info(ex.GetType().Name); }
    }
    private void ToggleSpeech()
    {
        _speech?.Dispose(); _speech = null;
        if (VoiceOn.IsChecked != true) return;
        try
        {
            var lang = SpeechRecognitionEngine.InstalledRecognizers().First(r => r.Culture.TwoLetterISOLanguageName == "en");
            var engine = _speech = new SpeechRecognitionEngine(lang);
            var grammar = new GrammarBuilder { Culture = lang.Culture };
            grammar.Append("Buds"); grammar.Append(new Choices("next", "pause", "battery", "aware", "A N C"));
            engine.LoadGrammar(new Grammar(grammar));
            engine.SpeechRecognized += (_, e) => Dispatcher.BeginInvoke(() =>
            {
                if (engine == _speech && e.Result.Confidence >= .78) RunCommand(e.Result.Text[5..]);
            });
            engine.SetInputToDefaultAudioDevice(); engine.RecognizeAsync(RecognizeMode.Multiple);
            VoiceText.Text = "Say “Buds” + next, pause, battery, ANC or aware";
        }
        catch { _speech?.Dispose(); _speech = null; VoiceOn.IsChecked = false; VoiceText.Text = "English speech or microphone unavailable"; }
    }
    private string _ambientState = "";
    private string? _lowered;
    private float _baseline, _quiet;
    private void RestoreVolume()
    {
        if (!TheApp.Sleep.Running && _lowered is string id && AudioDevices.GetVolume(id) is float v && Math.Abs(v - _quiet) < .006f)
            AudioDevices.SetVolume(id, _baseline);
        _lowered = null;
    }
    private void AdjustVolume()
    {
        string? id = Pref.AmbientVolume && Pair != null && !TheApp.Sleep.Running && !InCall ? VolumeEndpoint() : null;
        if (id != _lowered || _ambientState != "quiet") RestoreVolume();
        if (id == null || _ambientState != "quiet" || AudioDevices.GetVolume(id) is not float v) return;
        if (_lowered != null)
        {
            if (Math.Abs(v - _quiet) > .006f) { _baseline = _quiet = v; }
            return;
        }
        _baseline = v; _quiet = v * .85f;
        if (AudioDevices.SetVolume(id, _quiet)) _lowered = id;
    }
    internal bool InCall { get; private set; }
    private static bool HasCall()
    {
        using var devices = new MMDeviceEnumerator();
        foreach (var mic in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (mic)
            {
                var sessions = mic.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var session = sessions[i];
                    if (session.State != AudioSessionState.AudioSessionStateActive || session.GetProcessID == 0) continue;
                    using var process = Process.GetProcessById((int)session.GetProcessID);
                    if (process.ProcessName.ToLowerInvariant() is "ms-teams" or "teams" or "zoom" or "discord" or "slack" or "webex" or "chrome" or "msedge" or "firefox") return true;
                }
            }
        return false;
    }
    private string[] _allowed = [];
    private string _lastToast = "";
    private DateTime _toastEnd;
    internal string? Notice => !Focusing && DateTime.UtcNow < _toastEnd ? _lastToast : null;
    private void ToggleAlerts()
    {
        _allowed = _allowed.Length > 0 ? [] : AlertApps.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Alerts.Content = _allowed.Length > 0 ? "Stop alerts" : "Enable alerts";
        AlertApps.IsEnabled = _allowed.Length == 0;
        _lastToast = "";
        AlertLabel.Text = _allowed.Length > 0 ? "Visible Windows alerts" : "App alerts · comma separated";
    }
    private static string ReadToast(string[] apps)
    {
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Windows.UI.Core.CoreWindow"));
        foreach (AutomationElement w in windows)
        {
            using var p = Process.GetProcessById(w.Current.ProcessId);
            if (p.ProcessName != "ShellExperienceHost" || w.Current.IsOffscreen) continue;
            var toast = w.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ToastView"));
            if (toast == null) continue;
            var words = toast.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                .Cast<AutomationElement>().Select(x => x.Current.Name).Where(x => x.Length > 0).ToArray();
            string? match = words.FirstOrDefault(w => apps.Contains(w, StringComparer.OrdinalIgnoreCase));
            if (match != null) return match + " · " + words.FirstOrDefault(w => w != match);
        }
        return "";
    }
    private bool _checking;
    private async void SmartTick()
    {
        if (Focusing)
        {
            var left = _focusEnd - DateTime.UtcNow;
            if (left.TotalSeconds <= 0 || Pair != _focused) ToggleFocus();
            else FocusClock.Text = left.ToString(@"mm\:ss");
        }
        if (_seconds % 4 == 0 && (Pref.AmbientVolume || _lowered != null)) AdjustVolume();
        if (!Pref.DynamicIsland || !Pref.Widget) { InCall = false; return; }
        if (!Pref.CallWatch) InCall = false;
        if (_checking) return;
        _checking = true;
        try
        {
            if (Pref.CallWatch && _seconds % 3 == 0) InCall = await Task.Run(HasCall);
            var apps = _allowed;
            if (apps.Length == 0 || Focusing || !Pref.Widget) return;
            string msg = await Task.Run(() => ReadToast(apps));
            if (apps != _allowed) return;
            if (msg != "" && msg != _lastToast) { _lastToast = msg; _toastEnd = DateTime.UtcNow.AddSeconds(6); }
            if (msg == "" && Notice == null) _lastToast = "";
        }
        catch { InCall = false; }
        finally { _checking = false; }
    }
}
