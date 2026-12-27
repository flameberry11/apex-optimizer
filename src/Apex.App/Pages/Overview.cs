using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Apex.App.Controls;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Network;
using Apex.Core.WindowsTools;

namespace Apex.App.Pages;

public sealed class DashboardPage : Page, ISkinned
{
    readonly Tile _cpu = new("CPU", big: true), _gpu = new("GPU", big: true), _ram = new("Memory", red: 90), _vram = new("Video memory", red: 92), _temp = new("GPU temperature", color: "Warn", red: 82), _power = new("GPU power", max: null), _disk = new("Busiest disk"), _ping = new("Ping to 1.1.1.1", max: null);
    readonly Graph _load = new(170, 100, "%"), _net = new(170, null, " MB/s"); readonly TextBlock[] _limits = [.. Enumerable.Range(0, 4).Select(_ => Ui.Text("-", 14, bold: true))];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) }; readonly List<double> _pings = []; bool _pinging;

    public DashboardPage()
    {
        SizeChanged += (_, _) => Restyle(); Skin.Follow(this); Restyle();
        var h = S.Hardware;
        Add(_main, _rest, Ui.Columns([1, 1], Ui.Card("Load, last 5 minutes", _load, Graph.Legend(("CPU", "Accent"), ("GPU", "Good"), ("Memory", "Warn")).Gap(top: 8)).Gap(right: 14, bottom: 14), Ui.Card("Network, last 5 minutes", _net, Graph.Legend(("Download", "Accent"), ("Upload", "Good")).Gap(top: 8))),
            Ui.Card("Current limits", Ui.Columns([1, 1, 1, 1], [.. new[] { "Processor", "Graphics", "PCIe link", "Hard faults" }.Select((n, i) => { _limits[i].VerticalAlignment = VerticalAlignment.Top; return Ui.Stack(Ui.Dim(n, 12), _limits[i].Gap(top: 2)).Gap(right: 14); })])),
            Ui.Card("This PC", Ui.Facts(
                ("Processor", $"{h.Cpu.Name}, {h.Cpu.Cores} cores / {h.Cpu.Threads} threads" + (h.Cpu.IsHybrid ? $" ({h.Cpu.PCores} performance, {h.Cpu.ECores} efficiency)" : "")),
                ("Graphics", string.Join("\n", h.Gpus.Select(g => $"{g.Name}, driver {g.Driver}")) + ((h.MainGpu?.ResizableBar ?? S.Gpu?.ResizableBar) is { } b ? $", Resizable BAR {(b ? "on" : "off")}" : "")),
                ("Memory", $"{h.TotalRam / (1L << 30)} GB: " + string.Join(", ", h.Memory.Select(m => $"{m.Bytes / (1L << 30)} GB {m.Part} at {m.ConfiguredMhz} MT/s")) + $" ({h.Memory.Count} of {h.MemorySlots} slots)"),
                ("Storage", string.Join("\n", h.Disks.Select(d => $"{d.Name}, {d.Bus} {d.Media}, {Ui.Bytes(d.Bytes)} {d.Letters}"))), ("Network", string.Join("\n", h.Nics.Select(n => $"{n.Description}{(n.Up ? $", {n.BitsPerSecond / 1e6:0} Mbit/s" : ", not connected")}"))),
                ("Mainboard", $"{h.Board}, BIOS {h.Bios}"), ("Windows", $"{h.WindowsName}, build {h.WindowsBuild}"))));
        _timer.Tick += async (_, _) => await Ping();
    }

    readonly UniformGrid _main = new() { Columns = 2, Margin = new(0, 0, -12, 0) }, _rest = new() { Margin = new(0, 0, -12, 2) };
    /// <summary>Themes with main instruments put CPU and GPU in a row of their own.</summary>
    public void Restyle()
    {
        var hero = Skin.Current.Hero; var narrow = ActualWidth is > 0 and < 820; _rest.Columns = narrow ? 2 : hero ? 3 : 4;
        if (_main.Children.Count == (hero ? 2 : 0) && _rest.Children.Count > 0) return;
        _main.Children.Clear(); _rest.Children.Clear(); foreach (var t in new[] { _cpu, _gpu, _ram, _vram, _temp, _power, _disk, _ping }) (hero && (t == _cpu || t == _gpu) ? _main : _rest).Children.Add(t);
    }

    public override void Shown(string? a) { S.Telemetry.Updated += On; _timer.Start(); Draw(S.Telemetry.Latest); _ = Ping(); }
    public override void Hidden() { S.Telemetry.Updated -= On; _timer.Stop(); }
    void On(Sample s) => Dispatcher.InvokeAsync(() => Draw(s), DispatcherPriority.Background);

    async Task Ping()
    {
        if (_pinging) return;
        _pinging = true;
        var ms = await NetDiagnostics.PingOnce(IPAddress.Parse("1.1.1.1")); _pings.Add(ms ?? double.NaN); if (_pings.Count > 150) _pings.RemoveAt(0);
        var ok = _pings.Where(double.IsFinite).ToArray();
        _ping.Set(ms is null ? "No reply" : $"{ms:0} ms", ok.Length > 1 ? $"Range {ok.Min():0}-{ok.Max():0} ms, {_pings.Count - ok.Length} lost" : "", [.. _pings], ms is null ? "Bad" : null);
        _pinging = false;
    }

    void Draw(Sample s)
    {
        if (s.RamTotal == 0) return;
        var h = S.Telemetry.History(); double[] H(Func<Sample, double?> f) => h.Select(x => f(x) ?? double.NaN).ToArray();
        _cpu.Set($"{s.Cpu:0}%", s.CpuMhz is { } m ? $"{m / 1000:0.00} GHz average" : "", H(x => x.Cpu));
        _ram.Set($"{s.RamUsed / s.RamTotal:P0}", $"{Ui.Bytes(s.RamUsed)} of {Ui.Bytes(s.RamTotal)}", H(x => 100 * x.RamUsed / x.RamTotal), s.RamUsed / s.RamTotal > .9 ? "Warn" : null);
        _disk.Set($"{s.DiskActive:0}%", $"Read {Ui.Rate(s.DiskRead)}, write {Ui.Rate(s.DiskWrite)}", H(x => x.DiskActive));
        var g = s.Gpu;
        _gpu.Set(g is null ? "-" : $"{g.Load:0}%", g?.CoreMhz is { } c ? $"{c} MHz" + (g.MemoryMhz is { } mm ? $", memory {mm} MHz" : "") + (g.PState is { } ps ? $", P{ps}" : "") : "Clock not available", H(x => x.Gpu?.Load));
        _vram.Set(g is null ? "-" : g.VramTotal > 0 ? $"{g.VramUsed / g.VramTotal:P0}" : Ui.Bytes(g.VramUsed), g is { VramTotal: > 0 } ? $"{Ui.Bytes(g.VramUsed)} of {Ui.Bytes(g.VramTotal)}" : "", H(x => x.Gpu is { VramTotal: > 0 } v ? 100 * v.VramUsed / v.VramTotal : null));
        _temp.Set(g?.Temp is { } t ? $"{t} °C" : "-", g?.FanPercent is { } f ? $"Fan {f}%" : "Not reported by this GPU", H(x => x.Gpu?.Temp), g?.Temp > 82 ? "Bad" : null);
        _power.Set(g?.Watts is { } w ? $"{w:0} W" : "-", g?.LimitWatts is { } l ? $"Limit {l:0} W" : "Not reported by this GPU", H(x => x.Gpu?.Watts), max: g?.LimitWatts);
        _load.Set(("CPU", "Accent", H(x => x.Cpu)), ("GPU", "Good", H(x => x.Gpu?.Load)), ("Memory", "Warn", H(x => 100 * x.RamUsed / x.RamTotal)));
        _net.Set(("Down", "Accent", H(x => x.NetDown / 1e6)), ("Up", "Good", H(x => x.NetUp / 1e6)));
        _limits[0].Text = s.CpuLimitPercent is < 99 and var p ? $"Firmware holds clocks to {p:0}%" : "No firmware limit"; _limits[1].Text = g?.Limiter is { } r ? r == "None" ? "No limit active" : r : "Not reported";
        _limits[2].Text = g?.Pcie ?? "Not reported"; _limits[3].Text = $"{s.HardFaults:0}/s";
    }
}

/// <summary>Scan first, then change only what the user ticks.</summary>
public sealed class QuickPage : Page
{
    readonly StackPanel _out = new(); readonly TextBlock _status = Ui.Dim("The scan reads settings, watches load for 6 seconds and pings your router. It changes nothing.");
    readonly CheckBox _bloat = Ui.Toggle("Include a bufferbloat test (downloads and uploads test data at Cloudflare for about 30 seconds)", false, _ => { });

    public QuickPage() => Add(Ui.Card(null, _status, _bloat.Gap(10, 0, 12), Ui.Row(Ui.Button("Scan this PC", Scan, "Primary"))), _out);
    public override void Shown(string? arg) { }

    void Say(string s) => _status.Text = s;

    public static async Task<ScanInput> Collect(Action<string> say, bool bloat, AppState S)
    {
        say("Reading settings");
        var tweaks = await Task.Run(() => S.Engine.StatusAll());
        say("Watching system load");
        var router = NetDiagnostics.Gateway() is { } g ? NetDiagnostics.Measure(g, 40, 100) : null; var net = NetDiagnostics.Measure(IPAddress.Parse("1.1.1.1"), 40, 100);
        using var gpuUsers = new Telemetry.GpuUsers();
        await Task.Delay(6000); var users = await Task.Run(gpuUsers.Read);
        WifiInfo? wifi = null; try { wifi = await Task.Run(Wifi.Read); } catch (Exception e) when (e is UnauthorizedAccessException or InvalidOperationException) { }
        var samples = S.Telemetry.History().TakeLast(30).ToList(); var r = router is null ? null : await router; var i = await net;
        BufferbloatResult? b = null;
        if (bloat) try { b = await NetDiagnostics.Bufferbloat(new Progress<string>(say)); } catch (InvalidOperationException e) { MainWindow.Toast(e.Message, "Warn"); }
        var active = Power.ActiveScheme();
        return new()
        {
            Hardware = S.Hardware, Samples = samples, Gpu = S.Gpu, Tweaks = tweaks, StartupCount = Startup.All().Count(x => x.Enabled), ProcessCount = S.Processes.Count, Processes = S.Processes, Wifi = wifi, Router = r, Internet = i, Bloat = b, GpuUsers = users, OnBattery = SystemParameters.PowerLineStatus == PowerLineStatus.Offline,
            ActivePlan = Power.Schemes().FirstOrDefault(p => p.Id == active)?.Name ?? "",
            Volumes = DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).Select(d => (d.Name[..2], 100.0 * d.AvailableFreeSpace / d.TotalSize, Environment.SystemDirectory.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase))).ToList()
        };
    }

    async Task Scan(Button _)
    {
        _out.Children.Clear();
        var x = await Collect(Say, _bloat.IsChecked == true, S);
        var f = Scanner.Analyse(x);
        var picks = new List<(CheckBox Box, Finding F)>();
        var fix = Ui.Card("Settings to change"); var look = Ui.Card("What the scan found");
        foreach (var a in f)
        {
            var color = a.Severity switch { Severity.Warning => "Bad", Severity.Advice => "Warn", Severity.Good => "Good", _ => "Dim" };
            var body = Ui.Stack(Ui.Wrap(Ui.Text(a.Title, 13.5, bold: true).Gap(right: 10), Ui.Chip(a.Area, "Dim"), Ui.Chip(a.Severity switch { Severity.Warning => "Problem", Severity.Advice => "Worth fixing", Severity.Good => "Good", _ => "Optional" }, color)), Ui.Dim(a.Evidence).Gap(top: 3), Ui.Text(a.Advice, 12.5).Gap(top: 3));
            if (a.TweakId is not null) { var c = new CheckBox { Content = body, IsChecked = a.Severity >= Severity.Advice, Margin = new(0, 9, 0, 9) }; picks.Add((c, a)); ((StackPanel)fix.Child).Children.Add(c); }
            else ((StackPanel)look.Child).Children.Add(body.Gap(9, 0, 9));
        }
        if (((StackPanel)look.Child).Children.Count > 1) _out.Children.Add(look);
        if (picks.Count > 0)
        {
            ((StackPanel)fix.Child).Children.Add(Ui.Row(Ui.Button("Apply selected", async _ =>
            {
                var chosen = picks.Where(p => p.Box.IsChecked == true).Select(p => (p.F.TweakId!, p.F.Option!)).ToList();
                if (chosen.Count == 0) { MainWindow.Toast("Tick at least one setting.", "Warn"); return; }
                var r = await S.Engine.ApplyAsync(chosen);
                Dialog.Tell("Result", string.Join("\n", r.Select(x => $"{(x.Success ? "Done" : "Not changed")}: {x.Name}. {x.Message}")) + (r.Any(x => x is { Success: true, Restart: RestartNeed.Reboot }) ? "\n\nRestart Windows to finish." : ""));
                await Scan(null!);
            }, "Primary"), Ui.Dim("Original values are saved and can be restored in Backup & Recovery.")).Gap(top: 10));
            _out.Children.Add(fix);
        }
        Say($"Scanned at {DateTime.Now:t}. {f.Count(a => a.Severity >= Severity.Advice)} things worth fixing, {picks.Count} can be changed here.");
    }
}

public sealed class WindowsPage : Page
{
    public WindowsPage() => Add(new TweakList(d => Core.Tweaks.Catalog.PackIds.Contains(d.Id) || d.Category is Categories.Windows or Categories.Ai or Categories.Privacy or Categories.Services or Categories.Tasks or Categories.Features, true, true, ("From the iGust pack", Core.Tweaks.Catalog.PackIds)));
}
