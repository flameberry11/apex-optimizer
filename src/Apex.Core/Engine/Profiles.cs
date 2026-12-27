using System.Text.Json;
using Apex.Core.Tweaks;

namespace Apex.Core.Engine;

/// <summary>
/// A shareable set of choices. NIC-specific ids contain a device id, so exports store them as "net.nic.*.slug"
/// and they resolve to whatever adapter is active on the importing PC.
/// </summary>
public sealed record OptimizationProfile
{
    public int Format { get; init; } = 1;
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public Dictionary<string, string> Tweaks { get; init; } = [];
    public string? Warning { get; init; }
    public bool BuiltIn { get; init; }
}

public static class Profiles
{
    const string Plan = "pow.plan";

    /// <summary>"performance" is resolved to the installed High performance plan when present.</summary>
    static readonly string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Saver = "a1841308-3541-4fab-bc81-f71556f20b4a", Balanced = Native.Power.Balanced.ToString();

    static Dictionary<string, string> D(params (string, string)[] x) => x.ToDictionary(a => a.Item1, a => a.Item2);

    public static readonly OptimizationProfile[] BuiltIn =
    [
        new() { BuiltIn = true, Name = "Balanced", Description = "Conservative choices for everyday use.", Tweaks = D(("win.gamemode", "on"), ("win.gamedvr.capture", "off"), ("sto.trim", "on"), ("net.do.mode", "http"), (Plan, Balanced), ("net.tcp.autotuning", "normal")) },
        new() { BuiltIn = true, Name = "Competitive Gaming", Description = "Steady frame times, a responsive foreground game and a quiet network.",
            Tweaks = D(("in.keyshortcuts", "off"), ("pow.wifi", "0"), ("pow.cooling", "1"), ("win.gamemode", "on"), ("win.gamedvr.capture", "off"), ("win.windowed", "1"), ("net.do.mode", "http"), ("net.do.background", "10"), (Plan, High), ("pow.parking", "100"), ("pow.parking1", "100"), ("pow.epp", "0"), ("pow.epp1", "0"), ("pow.usb", "off"), ("net.nic.*.eee", "0"), ("net.nic.*.green", "0"), ("net.nic.*.psm", "0")) },
        new() { BuiltIn = true, Name = "Maximum Performance", Description = "Performance over power use, within normal thermal and hardware limits.",
            Tweaks = D(("pow.cooling", "1"), ("pow.nvme", "0"), ("pow.sata", "0"), ("win.gamemode", "on"), ("win.gamedvr.capture", "off"), (Plan, High), ("pow.min", "100"), ("pow.max", "100"), ("pow.boost", "2"), ("pow.epp", "0"), ("pow.epp1", "0"), ("pow.parking", "100"), ("pow.parking1", "100"), ("pow.aspm", "0"), ("pow.disk", "0")) },
        new() { BuiltIn = true, Name = "Low Latency", Description = "Settings that affect input, network and wake-up delay. Benchmark before and after.",
            Tweaks = D(("pow.wifi", "0"), ("pow.nvme", "0"), ("pow.inputwake", "100"), ("pow.inputwake1", "100"), ("win.windowed", "1"), ("win.gamedvr.capture", "off"), ("net.do.mode", "http"), ("net.do.background", "10"), ("pow.epp", "0"), ("pow.epp1", "0"), ("pow.parking", "100"), ("pow.parking1", "100"), ("pow.aspm", "0"), ("pow.usb", "off"), ("net.nic.*.eee", "0"), ("net.nic.*.green", "0"), ("net.nic.*.psm", "0")) },
        new() { BuiltIn = true, Name = "Low-End PC", Description = "Reduces background work and desktop effects.",
            Tweaks = D(("win.gamemode", "on"), ("win.gamedvr.capture", "off"), ("win.animations", "off"), ("win.transparency", "off"), ("win.backgroundapps", "deny"), ("win.widgets", "blocked"), ("priv.suggestedapps", "off"), ("ui.taskbaranim", "off"), ("net.do.mode", "http"), ("mem.pagefile", "auto")) },
        new() { BuiltIn = true, Name = "Silent", Description = "Lower power use, heat and fan noise.", Tweaks = D((Plan, Balanced), ("pow.max", "99"), ("pow.boost", "0"), ("pow.epp", "80"), ("pow.epp1", "80"), ("pow.parking", "10"), ("pow.parking1", "10"), ("pow.aspm", "2")) },
        new() { BuiltIn = true, Name = "Aggressive", Description = "Everything in Maximum Performance plus settings whose benefit depends on your system.", Warning = "Includes medium-risk settings that may not help and can reduce performance in some games. Benchmark, and undo anything that does not improve.",
            Tweaks = D(("win.gamemode", "on"), ("win.gamedvr.capture", "off"), ("win.gamedvr.policy", "blocked"), ("win.windowed", "1"), ("win.mmcss.responsiveness", "10"), ("win.backgroundapps", "deny"), ("win.widgets", "blocked"), (Plan, High), ("pow.min", "100"), ("pow.epp", "0"), ("pow.epp1", "0"), ("pow.parking", "100"), ("pow.parking1", "100"), ("pow.aspm", "0"), ("pow.usb", "off"), ("net.do.mode", "http"), ("net.do.background", "10"), ("net.nic.*.im", "0"), ("net.nic.*.eee", "0"), ("net.nic.*.green", "0"), ("svc.diagtrack", "disabled")) },
        new() { BuiltIn = true, Name = "Network: Ethernet FPS", Description = "Competitive preset for a wired connection.", Tweaks = D(("net.do.mode", "http"), ("net.do.background", "10"), ("net.tcp.autotuning", "normal"), ("net.nic.*.eee", "0"), ("net.nic.*.green", "0"), ("net.nic.*.psm", "0"), ("net.nic.*.im", "0")) },
        new() { BuiltIn = true, Name = "Network: Wi-Fi", Description = "Keeps a wireless adapter awake and the link quiet.", Tweaks = D(("pow.wifi", "0"), ("net.do.mode", "http"), ("net.do.background", "10"), ("pow.usb", "off"), ("net.tcp.autotuning", "normal")) },
        new() { BuiltIn = true, Name = "Network: Low bandwidth", Description = "Stops Windows from filling a slow line.", Tweaks = D(("net.do.mode", "http"), ("net.do.background", "10"), ("net.tcp.autotuning", "restricted")) },
        new() { BuiltIn = true, Name = "Network: General gaming", Description = "Safe defaults with peer uploads off.", Tweaks = D(("net.do.mode", "http"), ("net.do.background", "25"), ("net.tcp.autotuning", "normal")) },
    ];

    /// <summary>Drops choices that do not exist or apply on this PC and expands adapter wildcards.</summary>
    public static List<(string Id, string Option)> Resolve(OptimizationProfile p, TweakEngine e, Hardware.HardwareInfo hw)
    {
        var list = new List<(string, string)>();
        // Built-in performance profiles stop core parking, which works against AMD's two-chiplet gaming CPUs.
        if (p.BuiltIn && hw.Cpu.ParkingManaged)
            p = p with { Tweaks = p.Tweaks.Where(t => t is not { Key: "pow.parking" or "pow.parking1", Value: "100" }).ToDictionary(t => t.Key, t => t.Key == Plan && t.Value == High ? Balanced : t.Value) };
        var nics = hw.Nics.Where(n => n.Up).DefaultIfEmpty(hw.Nics.FirstOrDefault()).OfType<Hardware.NicInfo>().Select(n => n.Id.ToString("N")[..8]).ToList();
        // The plan switch comes first: later power settings must land in the plan the profile selects.
        foreach (var (id, option) in p.Tweaks.OrderBy(t => t.Key == Plan ? 0 : 1))
            foreach (var real in id.Contains(".*.") ? nics.Select(n => id.Replace("*", n)) : [id])
                if (e.Find(real) is { } d && d.Operation.Options.Any(o => o.Key == option) && d.Incompatibility(hw) is null) list.Add((real, option));
        return list;
    }

    public static string Export(OptimizationProfile p) => JsonSerializer.Serialize(p with
    {
        BuiltIn = false,
        Tweaks = p.Tweaks.Where(t => t.Key != Plan || t.Value == High || t.Value == Balanced || t.Value == Saver)
            .GroupBy(t => System.Text.RegularExpressions.Regex.Replace(t.Key, @"^(net\.nic)\.[0-9a-f]{8}\.", "$1.*.")).ToDictionary(g => g.Key, g => g.First().Value)
    }, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Treats the file as untrusted: size-limited, strictly shaped, and only known ids with known options survive.</summary>
    public static (OptimizationProfile Profile, List<string> Skipped) Import(string json, IReadOnlyList<TweakDefinition> catalog)
    {
        if (json.Length > 200_000) throw new InvalidDataException("The file is too large to be an APEX profile.");
        OptimizationProfile p;
        try { p = JsonSerializer.Deserialize<OptimizationProfile>(json) ?? throw new InvalidDataException("The file is empty."); }
        catch (JsonException) { throw new InvalidDataException("This is not an APEX profile."); }
        if (p.Format != 1) throw new InvalidDataException("This profile was made by a newer version of APEX.");
        if (string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 60 || p.Name.Any(char.IsControl)) throw new InvalidDataException("The profile has no valid name.");
        var skipped = new List<string>(); var ok = new Dictionary<string, string>();
        foreach (var (id, option) in p.Tweaks ?? [])
        {
            var pattern = "^" + System.Text.RegularExpressions.Regex.Escape(id).Replace(@"\*", "[0-9a-f]{8}") + "$";
            if (id.Length < 80 && option is not null && catalog.Any(d => (d.Id == id || id.Contains(".*.") && System.Text.RegularExpressions.Regex.IsMatch(d.Id, pattern)) && d.Operation.Options.Any(o => o.Key == option))) ok[id] = option;
            else skipped.Add(id.Length < 80 ? id : id[..80]);
        }
        var text = new string((p.Description ?? "").Where(c => !char.IsControl(c)).Take(300).ToArray());
        return (new() { Name = p.Name.Trim(), Description = text, Tweaks = ok }, skipped);
    }
}
