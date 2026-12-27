using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Privileged;
using Microsoft.Win32;

namespace Apex.Core.Gaming;

/// <summary>Per-game configuration. Everything is off until the user turns it on.</summary>
public sealed record GameProfile
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public string? PowerPlan { get; init; }
    public uint? Priority { get; init; }
    public CoreChoice Cores { get; init; }
    public GpuSettings? Gpu { get; init; }
    public string[] Restrict { get; init; } = [];
    public bool PauseDownloads { get; init; }
    public bool QuietWifi { get; init; }
    /// <summary>Optional optimization profile applied for the session and undone afterwards.</summary>
    public string? Profile { get; init; }
    public string Exe => System.IO.Path.GetFileName(Path);
}

public static class GameLibrary
{
    /// <summary>Reads Steam and Epic manifests on disk. No account, network or launcher access.</summary>
    public static List<(string Name, string Folder)> Installed()
    {
        var list = new List<(string, string)>();
        try { list.AddRange(Steam()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("steam", e); }
        try { list.AddRange(Epic()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("epic", e); }
        return list.Where(g => Directory.Exists(g.Item2)).DistinctBy(g => g.Item2.ToLowerInvariant()).OrderBy(g => g.Item1).ToList();
    }

    static IEnumerable<(string, string)> Steam()
    {
        if (HardwareDetector.Reg(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath") is not string root) yield break;
        var vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (var lib in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).Append(root).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var f in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var t = File.ReadAllText(f);
                string V(string k) => Regex.Match(t, $"\"{k}\"\\s+\"([^\"]*)\"").Groups[1].Value;
                if (V("appid") != "228980") yield return (V("name"), Path.Combine(apps, "common", V("installdir")));
            }
        }
    }

    static IEnumerable<(string, string)> Epic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            string? n = null, p = null;
            try { using var j = JsonDocument.Parse(File.ReadAllText(f)); n = j.RootElement.GetProperty("DisplayName").GetString(); p = j.RootElement.GetProperty("InstallLocation").GetString(); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException) { }
            if (n is not null && p is not null) yield return (n, p);
        }
    }

    /// <summary>Fullscreen-optimizations flag from the Compatibility tab, for one executable.</summary>
    const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", Flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
    public static bool FullscreenOptimizationsDisabled(string exe) => (HardwareDetector.Reg(Registry.CurrentUser, Layers, exe) as string)?.Contains(Flag) == true;
    public static void SetFullscreenOptimizations(string exe, bool disabled)
    {
        var parts = ((HardwareDetector.Reg(Registry.CurrentUser, Layers, exe) as string) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => p is not ("~" or Flag)).ToList();
        if (disabled) parts.Add(Flag);
        using var k = Registry.CurrentUser.CreateSubKey(Layers);
        if (parts.Count == 0) k.DeleteValue(exe, false); else k.SetValue(exe, "~ " + string.Join(' ', parts));
    }
}

/// <summary>Which graphics chip Windows gives one program, as on the Settings > Display > Graphics page.</summary>
public static class GpuChoice
{
    const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences", Pair = "GpuPreference";
    public static string Edit(string? current, bool fast) => string.Concat((current ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(Pair + "=")).Concat(fast ? [Pair + "=2"] : Array.Empty<string>()).Select(p => p + ";"));
    public static bool IsFast(string exe) => (HardwareDetector.Reg(Registry.CurrentUser, Key, exe) as string)?.Contains(Pair + "=2;") == true;
    public static void Set(string exe, bool fast)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key); var v = Edit(k.GetValue(exe) as string, fast);
        if (v.Length == 0) k.DeleteValue(exe, false); else k.SetValue(exe, v);
    }
}

/// <summary>Detects configured games, applies their profile, and restores everything when they exit.</summary>
public sealed class GameSession(TweakEngine engine, HardwareInfo hw, BrokerClient broker, Store store)
{
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly List<(int Pid, long Created, uint Priority)> _lowered = [];
    bool _gpu;
    IDisposable? _wifi;

    public GameProfile? Active { get; private set; }
    public int Pid { get; private set; }
    public bool Enabled { get; set; } = store.Get("gaming.enabled", false);
    public List<GameProfile> Games { get; private set; } = store.Get("games", new List<GameProfile>());
    public event Action<string>? Activity;
    public event Action? Changed;
    /// <summary>Resolves a saved optimization profile name to tweak choices.</summary>
    public Func<string, IEnumerable<(string, string)>>? ProfileChanges { get; set; }

    public void Save(List<GameProfile> games) { Games = games; store.Set("games", games); Changed?.Invoke(); }
    public void SetEnabled(bool on) { Enabled = on; store.Set("gaming.enabled", on); }

    public async Task Step(IReadOnlyList<ProcessRow> rows)
    {
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            if (Active is not null)
            {
                if (!Enabled || rows.All(r => r.Pid != Pid)) await End();
                return;
            }
            if (!Enabled) return;
            foreach (var g in Games.Where(g => g.Enabled))
                foreach (var r in rows.Where(r => r.Name.Equals(g.Exe, StringComparison.OrdinalIgnoreCase)))
                    // Names are not unique, so the full path must match.
                    if (string.Equals(Win32.ImagePath(r.Pid), g.Path, StringComparison.OrdinalIgnoreCase)) { await Begin(g, r, rows); return; }
        }
        finally { _gate.Release(); }
    }

    async Task Begin(GameProfile g, ProcessRow r, IReadOnlyList<ProcessRow> rows)
    {
        (Active, Pid) = (g, r.Pid);
        Activity?.Invoke($"{g.Name} started");
        var changes = new List<(string, string)>();
        if (g.Profile is { } p && ProfileChanges is not null) changes.AddRange(ProfileChanges(p).Where(c => engine.Find(c.Item1) is { Restart: RestartNeed.None }));
        if (g.PowerPlan is { } plan) { changes.RemoveAll(c => c.Item1 == "pow.plan"); changes.Add(("pow.plan", plan)); }
        if (changes.Count > 0)
            foreach (var x in await engine.ApplyAsync(changes, temporary: true)) if (!x.Success) Activity?.Invoke($"{x.Name}: {x.Message}");
        Do("Game process", () => ProcessControl.Apply(r.Pid, new(g.Exe, g.Priority, g.Cores, false), hw.Cpu));
        foreach (var b in rows.Where(b => g.Restrict.Contains(b.Name, StringComparer.OrdinalIgnoreCase) && !ProcessControl.Protected.Contains(b.Name)))
            Do(b.Name, () =>
            {
                var old = Win32.GetPriority(b.Pid);
                Win32.SetPriority(b.Pid, Win32.BelowNormal); Win32.SetEfficiency(b.Pid, true);
                _lowered.Add((b.Pid, b.Created, old));
            });
        if (g.Gpu is { } gpu)
            try
            {
                // This profile was confirmed by the user in the GPU page, so it is applied and confirmed here.
                await broker.Call("gpu.apply", new GpuArgs(gpu, 30)); await broker.Call("gpu.confirm"); _gpu = true;
            }
            catch (Exception e) { Activity?.Invoke("GPU profile: " + e.Message); }
        if (g.QuietWifi && (_wifi = Network.Wifi.Quiet()) is null) Activity?.Invoke("Wi-Fi: no connected adapter could pause scanning.");
        if (g.PauseDownloads)
            try { await engine.ApplyAsync([("net.do.background", "10")], temporary: true); }
            catch (Exception e) { Activity?.Invoke("Download limit: " + e.Message); }
        Changed?.Invoke();
    }

    void Do(string what, Action a) { try { a(); } catch (Win32Exception e) { Activity?.Invoke($"{what}: {e.Message}"); } }

    public async Task End()
    {
        var g = Active;
        // A process id can be reused, so only restore processes that are still the same instance.
        var live = _lowered.Count == 0 ? [] : new ProcessSampler().Sample().Select(p => (p.Pid, p.Created)).ToHashSet();
        foreach (var (pid, _, old) in _lowered.Where(x => live.Contains((x.Pid, x.Created)))) try { Win32.SetPriority(pid, old); Win32.SetEfficiency(pid, null); } catch (Win32Exception) { }
        _lowered.Clear();
        _wifi?.Dispose(); _wifi = null;
        if (_gpu) { _gpu = false; try { await broker.Call("gpu.reset"); } catch (Exception e) { Activity?.Invoke("GPU reset: " + e.Message); } }
        foreach (var x in await engine.RollbackTemporaryAsync()) if (!x.Success) Activity?.Invoke($"{x.Name}: {x.Message}");
        (Active, Pid) = (null, 0);
        if (g is not null) Activity?.Invoke($"{g.Name} closed; settings restored");
        Changed?.Invoke();
    }
}
