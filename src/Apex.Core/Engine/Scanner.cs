using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Network;

namespace Apex.Core.Engine;

public enum Severity { Good, Info, Advice, Warning }

/// <summary>A finding is always backed by the evidence string: the value that was actually read.</summary>
public sealed record Finding(string Area, Severity Severity, string Title, string Evidence, string Advice, string? TweakId = null, string? Option = null);

public sealed record ScanInput
{
    public required HardwareInfo Hardware { get; init; }
    public required IReadOnlyList<Sample> Samples { get; init; }
    public GpuCaps? Gpu { get; init; }
    public IReadOnlyList<TweakStatus> Tweaks { get; init; } = [];
    public int StartupCount { get; init; }
    public int ProcessCount { get; init; }
    public WifiInfo? Wifi { get; init; }
    public LatencyStats? Router { get; init; }
    public LatencyStats? Internet { get; init; }
    public BufferbloatResult? Bloat { get; init; }
    public IReadOnlyList<(string Drive, double FreePercent, bool System)> Volumes { get; init; } = [];
    public IReadOnlyList<ProcessRow> Processes { get; init; } = [];
    public string ActivePlan { get; init; } = "";
    /// <summary>GPU share per process id while the scan watched.</summary>
    public IReadOnlyDictionary<int, double> GpuUsers { get; init; } = new Dictionary<int, double>();
    public bool OnBattery { get; init; }
    public DateTime Now { get; init; } = DateTime.Now;
}

/// <summary>Rules over measured facts. No rule fires on an assumption about the hardware.</summary>
public static class Scanner
{
    const double GB = 1L << 30;

    public static List<Finding> Analyse(ScanInput x)
    {
        var f = new List<Finding>();
        var h = x.Hardware;
        var s = x.Samples;
        void Add(string area, Severity sev, string title, string evidence, string advice, string? tweak = null, string? option = null) => f.Add(new(area, sev, title, evidence, advice, tweak, option));

        // Memory
        if (h.Memory.Count > 0)
        {
            var total = h.TotalRam / GB;
            if (total < 15) Add("Memory", Severity.Warning, "Low memory", $"{total:0} GB installed", "Many current games recommend 16 GB. Adding memory helps more than any tweak here.");
            if (h.Memory.Count == 1 && h.MemorySlots > 1 && h.Memory[0].ConfiguredMhz < 4800)
                Add("Memory", Severity.Warning, "Memory runs in single-channel mode", $"1 module in {h.MemorySlots} slots ({h.Memory[0].Part}, {h.Memory[0].ConfiguredMhz} MT/s)", "Add a matching second module. Dual channel doubles memory bandwidth, which raises frame rates in CPU-limited games more than any software tweak.");
            var slow = h.Memory.FirstOrDefault(m => m.RatedMhz > 0 && m.ConfiguredMhz > 0 && m.ConfiguredMhz < m.RatedMhz);
            if (slow is not null) Add("Memory", Severity.Warning, "Memory runs below its rated speed", $"{slow.ConfiguredMhz} of {slow.RatedMhz} MT/s", "Enable XMP or EXPO in the BIOS.");
        }
        if (s.Count > 0)
        {
            var ram = s.Average(a => a.RamUsed / a.RamTotal); var faults = s.Average(a => a.HardFaults);
            if (ram > .85) Add("Memory", Severity.Warning, "Memory pressure", $"{ram:P0} in use, {faults:0} hard faults/s", "Close memory-heavy apps: " + string.Join(", ", x.Processes.GroupBy(p => p.Name).Select(g => (g.Key, Mb: g.Sum(p => p.Private) / 1048576)).OrderByDescending(g => g.Mb).Take(3).Select(g => $"{g.Key} ({g.Mb:N0} MB)")));
            var commit = s.Average(a => a.Commit / Math.Max(1, a.CommitLimit));
            if (commit > .9) Add("Memory", Severity.Warning, "Close to the commit limit", $"{commit:P0} of commit used", "Programs may fail to allocate memory. Set the page file to system managed.", "mem.pagefile", "auto");

            // CPU and GPU
            var cpu = s.Average(a => a.Cpu);
            var limited = s.Count(a => a.CpuLimitPercent is < 99);
            if (limited > s.Count / 3 && cpu > 20) Add("CPU", Severity.Warning, "CPU clocks are being held down", $"Firmware limited the CPU in {limited} of {s.Count} samples", "Usually heat or a power limit. Clean the cooler, check its mounting and watch temperatures.");
            var g = s.Select(a => a.Gpu).OfType<GpuSample>().ToList();
            if (g.Count > 0)
            {
                if (g.Count(a => a.ThermalLimited) is var hot && hot > g.Count / 4) Add("GPU", Severity.Warning, "GPU is limited by temperature", $"Thermal limit active in {hot} of {g.Count} samples, peak {g.Max(a => a.Temp)} °C", "Improve case airflow or use a steeper fan curve.");
                if (g[^1].VramTotal > 0 && g.Average(a => a.VramUsed / a.VramTotal) > .92) Add("GPU", Severity.Warning, "Video memory is nearly full", $"{g[^1].VramUsed / GB:0.0} of {g[^1].VramTotal / GB:0.0} GB", "Lower texture quality; overflowing VRAM causes stutter.");
                var load = g.Average(a => a.Load); var peakCore = s.Average(a => a.Cores.Length > 0 ? a.Cores.Max() : 0);
                if (load > 95) Add("GPU", Severity.Info, "GPU is the current limit", $"{load:0}% average load", "Lower GPU-heavy settings for more frame rate. CPU tweaks will not help this workload.");
                else if (load is > 25 and < 85 && peakCore > 92) Add("CPU", Severity.Info, "CPU is the current limit", $"Busiest core {peakCore:0}%, GPU {load:0}%", "One thread is the bottleneck. Lower CPU-heavy settings such as view distance.");
            }
            if (s.Average(a => a.DiskActive) > 80 && s.Average(a => a.DiskLatencyMs) > 20) Add("Storage", Severity.Warning, "Storage bottleneck", $"{s.Average(a => a.DiskActive):0}% active, {s.Average(a => a.DiskLatencyMs):0} ms per operation", "A drive is saturated. Move games and Windows to an SSD.");
        }
        if (h.MainGpu is { } card && (card.ResizableBar ?? x.Gpu?.ResizableBar) == false)
            Add("GPU", card.Vendor == "Intel" ? Severity.Warning : Severity.Advice, (card.Vendor == "AMD" ? "Smart Access Memory (Resizable BAR)" : "Resizable BAR") + " is off", $"{card.Name} exposes a {(card.Window > 0 ? card.Window >> 20 : 256)} MB window",
                "Enable 'Above 4G decoding' and 'Resizable BAR' in the BIOS if the board and card support them." + (card.Vendor == "Intel" ? " Intel says Arc cards need it for best performance." : ""));
        foreach (var d in h.Gpus.Where(d => d.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)))
            Add("GPU", Severity.Warning, "No graphics driver is installed", $"Windows uses its fallback driver ({d.Vendor} card)", $"Install the driver from {d.Vendor}. Games run very slowly without it.");
        if (!h.IsLaptop && h.MainGpu is { Integrated: false } fast)
            foreach (var d in h.Displays.Where(d => h.Gpus.Any(g => g.Integrated && g.Name == d.Adapter) && !h.Gpus.Any(g => !g.Integrated && g.Name == d.Adapter)))
                Add("Display", Severity.Warning, $"Display {d.Number} is plugged into the mainboard", $"It runs from {d.Adapter}, not {fast.Name}", "Move the cable to a port on the graphics card. Frames otherwise have to be copied between the two, which costs frame rate and latency.");
        var users = x.Processes.Where(p => p.Name is not ("dwm.exe" or "Apex.exe") && x.GpuUsers.GetValueOrDefault(p.Pid) >= 10).Select(p => (p.Name, Load: x.GpuUsers[p.Pid])).OrderByDescending(p => p.Load).Take(3).ToList();
        if (users.Count > 0) Add("Background", Severity.Advice, "Programs are using the graphics card", string.Join(", ", users.Select(u => $"{u.Name} {u.Load:0}%")), "Close them, or turn off their hardware acceleration, before playing. They take frame rate from the game.");
        if (h.MemoryIntegrity == true) Add("Security", Severity.Info, "Memory Integrity is on", "Reported by Windows", "It protects against malicious drivers, and Microsoft says it can lower game performance on some PCs. APEX never turns it off. The switch is in Windows Security, Device security, if you accept the risk.");
        if (h.Cpu.ParkingManaged) Add("CPU", Severity.Info, "This CPU relies on core parking in games", h.Cpu.Name, "Use the Balanced plan, keep Game Mode and Xbox Game Bar on, and install AMD's chipset driver. Together they hold games on the faster chiplet.");
        foreach (var d in h.Gpus.Where(d => d.DriverDate is { } t && x.Now - t > TimeSpan.FromDays(270)))
            Add("GPU", Severity.Advice, "Graphics driver is old", $"{d.Name}: {d.Driver} from {d.DriverDate:yyyy-MM-dd}", $"Get the current driver from {d.Vendor}. Recent games often need it.");

        // Power
        if (x.OnBattery) Add("Power", Severity.Advice, "Running on battery", "The charger is not connected", "Laptops limit the CPU and graphics chip on battery. Plug in before playing or benchmarking.");
        if (x.ActivePlan.Contains("saver", StringComparison.OrdinalIgnoreCase)) Add("Power", Severity.Warning, "Power saver plan is active", x.ActivePlan, "Switch to Balanced or a performance plan.", "pow.plan", Native.Power.Balanced.ToString());

        // Network
        var active = h.Nics.Where(n => n.Up).ToList();
        if (active.Count > 0 && active.All(n => n.Wireless))
            Add("Network", Severity.Advice, "Connected over Wi-Fi", active[0].Description + (active[0].PnpId.StartsWith("USB") ? " (USB adapter)" : ""), h.Nics.Any(n => !n.Wireless) ? "This PC has an unused Ethernet port. A cable is the single best upgrade for steady ping." : "A wired connection gives steadier ping.");
        foreach (var n in active.Where(n => !n.Wireless && n.BitsPerSecond is > 0 and <= 100_000_000)) Add("Network", Severity.Warning, "Ethernet link is only 100 Mbit/s", n.Description, "Check the cable: a damaged or Cat 5 cable often causes this.");
        if (x.Wifi is { } w && (w.SignalPercent < 60 || w.Band == "2.4 GHz")) Add("Network", Severity.Advice, w.SignalPercent < 60 ? "Weak Wi-Fi signal" : "Wi-Fi uses the 2.4 GHz band", $"{w.SignalPercent}% signal, channel {w.Channel}, {w.Standard}", w.Advice);
        if (x.Router is { } r && r.Lost < r.Sent && (r.Jitter > 5 || r.LossPercent > 1)) Add("Network", Severity.Warning, "Unstable link to your router", $"{r.Median:0.0} ms, jitter {r.Jitter:0.0} ms, loss {r.LossPercent:0.#}%", "The problem is inside your home network. Use Ethernet or improve the Wi-Fi signal.");
        if (x.Internet is { } i && i.Lost < i.Sent && i.LossPercent > 1) Add("Network", Severity.Warning, "Packet loss", $"{i.LossPercent:0.#}% of {i.Sent} pings", "Run the path analysis on the Network page to see where packets are lost.");
        if (x.Bloat is { } b && b.Worst >= 30) Add("Network", Severity.Warning, $"Bufferbloat (grade {b.Grade})", $"+{b.AddedDown:0} ms downloading, +{b.AddedUp:0} ms uploading", b.Advice);

        // Storage
        foreach (var d in h.Disks.Where(d => d.Health is "Warning" or "Unhealthy")) Add("Storage", Severity.Warning, "Drive reports a health problem", $"{d.Name}: {d.Health}", "Back up this drive now and plan to replace it.");
        foreach (var v in x.Volumes.Where(v => v.FreePercent < 10)) Add("Storage", v.System ? Severity.Warning : Severity.Advice, $"Drive {v.Drive} is almost full", $"{v.FreePercent:0}% free", "SSDs slow down when nearly full. Use Storage to find large files.");
        if (h.Disks.FirstOrDefault(d => d.IsSystem) is { Media: "HDD" } sys) Add("Storage", Severity.Warning, "Windows runs from a hard disk", sys.Name, "Moving Windows to an SSD is the biggest upgrade for this PC.");

        // Display
        foreach (var d in h.Displays.Where(d => d.Hz + 1 < d.Best)) Add("Display", Severity.Advice, $"Display {d.Number} is not at its highest refresh rate", $"{d.Hz} Hz, {d.Best} Hz available", "A higher rate lowers latency and looks smoother. Change it on the GPU Tuning page.");

        // Startup and background
        if (x.StartupCount > 10) Add("Startup", Severity.Advice, "Many startup apps", $"{x.StartupCount} enabled", "Turn off those you do not need right after signing in (Debloater, Startup).");
        if (x.ProcessCount > 250) Add("Background", Severity.Info, "Many processes are running", $"{x.ProcessCount} processes", "Check the Process Manager for apps you do not need.");

        // Settings: only recommendations that apply to this PC and are not set yet. Defaults that are fine stay quiet.
        foreach (var t in x.Tweaks.Where(t => t.IsAvailable && !t.IsRecommended && t.CurrentKey is not null))
        {
            var d = t.Definition;
            if (d.MeasureFirst || d.Optional || d.Id is "pow.plan" || d.Id.EndsWith(".lastaccess") && t.CurrentKey == "systemoff") continue;
            // Worse-than-default values matter more than optional improvements.
            var changed = t.CurrentKey != d.DefaultKey && d.RecommendedKey == d.DefaultKey;
            if (d.Category is Categories.Services or Categories.Tasks or Categories.Features or Categories.Privacy && !changed) continue;
            if (changed && d.Evidence == EvidenceQuality.Situational && d.Category is not Categories.Network) continue;
            Add(d.Category, changed ? Severity.Advice : Severity.Info, d.Name, $"Currently {t.CurrentText}", $"Recommended: {d.Label(d.RecommendedKey)}. {d.ExpectedImpact}", d.Id, d.RecommendedKey);
        }
        foreach (var t in x.Tweaks.Where(t => t.IsAvailable)) foreach (var c in t.Definition.Conflicts)
                if (t.CurrentKey != t.Definition.DefaultKey && x.Tweaks.FirstOrDefault(o => o.Definition.Id == c) is { } o && o.CurrentKey != o.Definition.DefaultKey)
                    Add("Conflicts", Severity.Warning, $"{t.Definition.Name} conflicts with {o.Definition.Name}", "Both are changed", "Set one of them back to its default.");

        if (f.All(a => a.Severity < Severity.Advice)) Add("Summary", Severity.Good, "No problems found", $"{x.Tweaks.Count} settings checked", "This PC is already configured well.");
        return f.OrderByDescending(a => a.Severity).ThenBy(a => a.Area).ToList();
    }
}
