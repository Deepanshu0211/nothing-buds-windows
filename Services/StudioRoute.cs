using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace NothingBuds.Services;

// One lease per Windows user. Never undo a later manual device selection.
internal static class StudioRoute
{
    private sealed record Lease(string Cable, string Console, string Media, string Buds, Guid Token);
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NothingBuds", "studio-route.json");
    private static Lease? owner;
    internal static bool Active => owner != null;
    internal static bool Selected => owner is {} route &&
        AudioDevices.DefaultOutputId(0) == route.Cable && AudioDevices.DefaultOutputId(1) == route.Cable;

    internal static void Begin(string cable, string buds)
    {
        if (Active || cable == buds) throw new InvalidOperationException("Invalid audio route");
        Recover();
        if (File.Exists(PathName)) throw new InvalidOperationException("Check Windows output");
        string Previous(int role) => AudioDevices.DefaultOutputId(role) is string id && id != cable ? id : buds;
        var lease = new Lease(cable, Previous(0), Previous(1), buds, Guid.NewGuid());
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName + ".new", JsonSerializer.Serialize(lease));
        File.Move(PathName + ".new", PathName);
        owner = lease;
        try
        {
            // The helper restores sound even if the mixer process crashes.
            using var helper = Process.Start(new ProcessStartInfo(Environment.ProcessPath!,
                $"--watch-mix {Environment.ProcessId} {lease.Token}") { UseShellExecute = false, CreateNoWindow = true });
            if (helper == null || !AudioDevices.SetDefaultOutput(cable) || !Selected)
                throw new InvalidOperationException("Windows could not route audio");
        }
        catch { End(); throw; }
    }

    internal static void End()
    {
        if (owner is not {} lease) return;
        owner = null;
        Recover(lease.Token);
    }

    internal static void Watch(int pid, Guid token)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            while (!process.WaitForExit(750))
                if (Read()?.Token != token) return;
        }
        catch (ArgumentException) { }
        Recover(token);
    }

    private static Lease? Read()
    {
        try { return JsonSerializer.Deserialize<Lease>(File.ReadAllText(PathName)); }
        catch (IOException) { return null; }
    }

    internal static void Recover(Guid? token = null)
    {
        try
        {
            if (!File.Exists(PathName) || Read() is not {} lease || token.HasValue && lease.Token != token) return;
            var outputs = AudioDevices.Outputs().Where(x => x.Active && x.Id != lease.Cable &&
                !x.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)).ToList();
            bool Restore(int role, string original)
            {
                if (AudioDevices.DefaultOutputId(role) != lease.Cable) return true;
                string? target = outputs.FirstOrDefault(x => x.Id == original)?.Id ??
                    outputs.FirstOrDefault(x => x.Id == lease.Buds)?.Id ??
                    outputs.FirstOrDefault(x => x.Name.StartsWith("Speakers", StringComparison.OrdinalIgnoreCase))?.Id ??
                    outputs.FirstOrDefault()?.Id;
                return target != null && AudioDevices.SetDefaultOutput(target, role);
            }
            if ((Restore(0, lease.Console) & Restore(1, lease.Media)) && Read()?.Token == lease.Token)
                File.Delete(PathName);
        }
        catch (Exception ex) { Log.Info($"Studio recovery: {ex.Message}"); }
    }
}
