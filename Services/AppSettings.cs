// App-level preferences (not per-device), stored in %AppData%\NothingBuds\settings.json.

using System.IO;
using System.Text.Json;

namespace NothingBuds.Services;

/// <summary>One per-app sound profile. Null fields mean "don't change".</summary>
public sealed class AppProfileRule
{
    public string Process { get; set; } = "";   // process name without .exe, e.g. "Spotify"
    public string? Anc { get; set; }            // "NC" | "Transparency" | "Off"
    public int? Eq { get; set; }                // EQ option value (EarDevice.EqOptions)
    public string? EqLabel { get; set; }
    public bool? Latency { get; set; }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Anc != null) parts.Add(Anc == "NC" ? "ANC" : Anc);
        if (Eq != null) parts.Add($"EQ {EqLabel}");
        if (Latency != null) parts.Add(Latency.Value ? "Low lag on" : "Low lag off");
        return $"{Process}  →  {(parts.Count == 0 ? "no changes" : string.Join(" · ", parts))}";
    }
}

/// <summary>A one-click preset. Null fields mean "don't change".</summary>
public sealed class Scene
{
    public string Name { get; set; } = "";
    public string? Anc { get; set; }        // "NC" | "Transparency" | "Off"
    public string? EqLabel { get; set; }    // matched against the device's EQ option labels
    public int? Bass { get; set; }          // 0 = off, 1..5
    public bool? Latency { get; set; }

    public static List<Scene> Defaults() => new()
    {
        new() { Name = "Commute", Anc = "NC", EqLabel = "Rock", Bass = 3, Latency = false },
        new() { Name = "Focus", Anc = "NC", EqLabel = "Dirac OPTEO", Bass = 0, Latency = false },
        new() { Name = "Outdoors", Anc = "Transparency", EqLabel = "Pop", Bass = 2, Latency = false },
        new() { Name = "Gaming", Anc = "NC", EqLabel = "Electronic", Bass = 4, Latency = true },
    };

    public string Summary()
    {
        var p = new List<string>();
        if (Anc != null) p.Add(Anc == "NC" ? "ANC" : Anc);
        if (EqLabel != null) p.Add(EqLabel);
        if (Bass != null) p.Add(Bass == 0 ? "bass off" : $"bass {Bass}");
        if (Latency == true) p.Add("low lag");
        return string.Join(" · ", p);
    }
}

/// <summary>Where and when a pair was last connected, for the Find card.</summary>
public sealed class LastSeenInfo
{
    public DateTime Time { get; set; }
    public bool Connected { get; set; }
    public string? Network { get; set; }
    public int? Left { get; set; }
    public int? Right { get; set; }
}

public sealed class AppSettings
{
    public bool TrayBattery { get; set; } = true;
    public bool LowBatteryAlert { get; set; } = true;
    public bool AncHotkey { get; set; } = true;
    public bool AutoSwitchAudio { get; set; } = true;
    public bool WalkAwayLock { get; set; }
    public bool SmartAnc { get; set; }
    public double SmartAncThreshold { get; set; } = -45; // dBFS noise floor that counts as "loud"
    public bool RemoteMode { get; set; }
    /// <summary>Media key (VK as decimal string) -> MediaRemote action key.</summary>
    public Dictionary<string, string> RemoteMap { get; set; } = new();
    public List<AppProfileRule> AppProfiles { get; set; } = new();
    public bool Overlay { get; set; } = true;          // dot-matrix pop-up on ANC / EQ changes
    public bool Animations { get; set; } = true;
    public int IslandSkin { get; set; }
    public bool CallWatch { get; set; }
    public bool AmbientVolume { get; set; }
    public List<string> Favorites { get; set; } = new();
    public int[] StudioBands { get; set; } = new int[10];
    public bool SystemMix {get;set;}
    public bool CameraPreviewEnabled { get; set; } = true;
    public string CameraDevice { get; set; } = "";
    public string CameraName { get; set; } = "";
    public bool AutoSound {get;set;}
    public bool DeepBass {get;set;}
    public bool SmartLevel {get;set;}
    public int EnvironmentIndex {get;set;}
    public int ArenaIndex {get;set;}
    public bool IslandFullscreen {get;set;}
    public int StudioModes { get; set; }
    public List<string> Drops { get; set; } = new();
    public bool DynamicIsland { get; set; } = true;
    public bool WidgetLocked { get; set; }
    public WidgetParts WidgetDetails { get; set; } = WidgetParts.Standard;
    public bool Widget { get; set; }                   // always-on-top battery pill
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public bool HearingGuard { get; set; } = true;
    public double MaxSpl { get; set; } = 100;          // dB SPL the buds reach at full volume (estimate)
    public bool WeeklyReport { get; set; } = true;
    public string? LastReportWeek { get; set; }        // ISO week the Sunday notice was shown
    public bool GameMode { get; set; }
    public bool Voice { get; set; } = true;            // chimes for connect, noise mode, battery
    public bool SpeakBattery { get; set; }             // also say the battery level (softer voice)
    public bool Conversation { get; set; }             // conversation awareness (PC mic)
    public int SleepMinutes { get; set; } = 30;
    public int[]? HearingEq { get; set; }              // bass, mid, treble from the hearing test
    public DateTime? HearingEqDate { get; set; }
    public Dictionary<string, LastSeenInfo> LastSeen { get; set; } = new();
    public bool PauseOnRemove { get; set; } = true;    // pause all media when buds go in the case / disconnect
    public bool BalanceResetDone { get; set; }         // one-time: undo the head-tracking test's L/R balance
    public List<Scene> Scenes { get; set; } = Scene.Defaults();

    private static readonly string File_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NothingBuds", "settings.json");

    public static AppSettings Current { get; } = Load();

    /// <summary>Raised after Save so the tray, hotkey and profile watcher can pick up changes.</summary>
    public static event Action? Changed;

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(File_))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(File_)) ?? new();
        }
        catch (Exception ex) { Log.Info($"Settings load failed: {ex.Message}"); }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Info($"Settings save failed: {ex.Message}"); }
        Changed?.Invoke();
    }
}
