using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Apex.Core.Bench;
using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Network;
using Apex.Core.Privileged;
using Apex.Core.WindowsTools;
using Xunit.Abstractions;

namespace Apex.Tests;

/// <summary>Exercise real Windows and driver APIs. They read, or change only processes and files they create.</summary>
[Trait("Kind", "Live")]
public sealed class LiveTests(ITestOutputHelper o)
{
    [Fact]
    public void Telemetry_produces_plausible_samples()
    {
        using var t = new Telemetry(HardwareDetector.Detect());
        Sample? s = null; var n = 0; using var e = new ManualResetEventSlim();
        t.Updated += x => { s = x; if (++n == 3) e.Set(); };
        Assert.True(e.Wait(10000));
        o.WriteLine($"{s} cores={s!.Cores.Length}");
        Assert.Equal(Environment.ProcessorCount, s.Cores.Length);
        Assert.InRange(s.CpuMhz!.Value, 300, 8000);
        Assert.True(s.RamUsed > 0 && s.RamUsed < s.RamTotal && s.Standby > 0);
    }

    [Fact]
    public void Nvidia_capabilities_and_profiles_read()
    {
        using var n = Nvml.Open();
        if (n is null) return; // no NVIDIA card
        var c = n.Caps(); var s = n.Read(); var cur = n.Current(c);
        o.WriteLine($"{c}\n{s}\n{cur}");
        Assert.InRange(s.Temp!.Value, 10, 100);
        Assert.Null((cur with { ClockCap = null }).Validate(c));
        using var p = new NvidiaProfiles();
        foreach (var (id, v) in p.Read(null)) o.WriteLine($"{id:X8} = {v:X}");
        Assert.Equal(NvidiaProfiles.Settings.Length, p.Read("cs2.exe").Count);
    }

    [Fact]
    public void Gpu_compute_is_deterministic()
    {
        using var g = new GpuCompute();
        var r = g.Reference();
        Assert.Equal(r, g.Reference());
        var s = g.Stress(TimeSpan.FromSeconds(2), r);
        o.WriteLine($"{s} {g.Measure(TimeSpan.FromSeconds(1)):N0} GFLOP/s");
        Assert.True(s.Passed, s.Message);
        Assert.False(g.Stress(TimeSpan.FromSeconds(1), r ^ 1).Passed);
    }

    [Fact]
    public void Process_sampler_sees_this_process()
    {
        // Compare with the CPU time Windows recorded, because a busy PC may not give this test a full core.
        using var p = Process.GetCurrentProcess(); var s = new ProcessSampler(); s.Sample();
        var sw = Stopwatch.StartNew(); var start = p.TotalProcessorTime; var used = TimeSpan.Zero;
        while (sw.ElapsedMilliseconds < 400 || used.TotalMilliseconds < 300 && sw.ElapsedMilliseconds < 10000) { p.Refresh(); used = p.TotalProcessorTime - start; }
        var me = s.Sample().Single(p => p.Pid == Environment.ProcessId);
        var expected = 100 * used.TotalMilliseconds / sw.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
        o.WriteLine($"{me}, expected {expected:0.00}%"); p.Refresh();
        Assert.InRange(me.WorkingSet, p.WorkingSet64 / 2, p.WorkingSet64 * 2);
        Assert.InRange(me.Cpu, expected * .7, expected * 1.3); Assert.True(me.Cpu > 0);
    }

    [Fact]
    public void Process_rules_apply_to_a_child_process()
    {
        using var p = Process.Start(new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var cpu = HardwareDetector.Detect().Cpu;
            ProcessControl.Apply(p.Id, new("ping.exe", Win32.BelowNormal, CoreChoice.EfficiencyCores, true), cpu);
            Assert.Equal(Win32.BelowNormal, Win32.GetPriority(p.Id));
            Assert.Equal(ProcessControl.CpuSets(cpu, CoreChoice.EfficiencyCores).Order(), Win32.GetCpuSets(p.Id).Order());
            if (cpu.IsHybrid) Assert.True(cpu.PCores > 0 && cpu.ECores > 0 && (cpu.PerformanceMask & cpu.EfficiencyMask) == 0);
            Win32.SetCpuSets(p.Id, []); Win32.SetEfficiency(p.Id, null); Win32.SetAffinity(p.Id, 1);
            Assert.Equal(1UL, Win32.GetAffinity(p.Id));
        }
        finally { p.Kill(); }
    }

    [Fact]
    public async Task Loopback_ping_and_route()
    {
        var s = await NetDiagnostics.Measure(IPAddress.Loopback, 5, 20);
        Assert.Equal(0, s.Lost);
        Assert.InRange(s.Median, 0, 20);
        Assert.Single(await NetDiagnostics.Trace("127.0.0.1", 1));
    }

    [Fact]
    public void Storage_benchmark_cleans_up_after_itself()
    {
        var dir = Directory.CreateTempSubdirectory("apex-st").FullName;
        try
        {
            foreach (var m in Benchmarks.Storage(dir, 1, null, default)) { o.WriteLine($"{m.Name}: {m.Trials[0]:N1} {m.Unit}"); Assert.True(m.Trials[0] > 0); }
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir); }
    }

    [Fact]
    public void Cleaner_removes_only_old_files_and_ignores_links()
    {
        var root = Directory.CreateTempSubdirectory("apex-cl").FullName; var outside = Directory.CreateTempSubdirectory("apex-out").FullName;
        try
        {
            string F(string p, bool old) { File.WriteAllText(p, "x"); if (old) { File.SetCreationTime(p, DateTime.Now.AddDays(-3)); File.SetLastWriteTime(p, DateTime.Now.AddDays(-3)); } return p; }
            string a = F(Path.Combine(root, "old"), true), b = F(Path.Combine(root, "new"), false), c = F(Path.Combine(outside, "keep"), true);
            using var mk = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(root, "link")}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false })!; mk.WaitForExit();
            Assert.True(Directory.Exists(Path.Combine(root, "link")));
            Assert.Equal(1, Cleaner.Clean(new("t", "", [root], true)).Files);
            Assert.True(!File.Exists(a) && File.Exists(b) && File.Exists(c));
        }
        finally { Directory.Delete(Path.Combine(root, "link")); Directory.Delete(root, true); Directory.Delete(outside, true); }
    }

    [Fact]
    public void Installed_apps_startup_and_games_read()
    {
        o.WriteLine(string.Join("\n", Debloater.Installed().Select(b => $"{b.App.Level} {b.App.Name} {b.Family}")));
        o.WriteLine(string.Join("\n", Startup.All().Select(s => $"{s.Enabled} {s.Name} [{s.Source}]")));
        o.WriteLine(string.Join("\n", GameLibrary.Installed().Select(s => $"{s.Name} -> {s.Folder}")));
        Assert.DoesNotContain(Debloater.List, b => new[] { "WindowsStore", "DesktopAppInstaller", "GamingServices", "VCLibs", "WebExperience", "SecHealthUI", "XboxIdentityProvider", "HEVC" }.Any(x => b.Package.Contains(x, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Wifi_details_read_or_explain()
    {
        try { var w = Wifi.Read(); o.WriteLine(w is null ? "no wifi" : (w with { Ssid = "(hidden)" }).ToString()); if (w is not null) Assert.InRange(w.SignalPercent, 1, 100); }
        catch (UnauthorizedAccessException e) { o.WriteLine(e.Message); }
    }

    [Fact]
    public void Bundled_PresentMon_matches_the_pinned_hash()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory); while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "tools"))) d = d.Parent;
        using var f = File.OpenRead(Path.Combine(d!.FullName, "tools", PrivilegedOperations.PresentMonFile));
        Assert.Equal(PrivilegedOperations.PresentMonHash, Convert.ToHexString(SHA256.HashData(f)));
    }
}

[Trait("Kind", "Live")]
public sealed class HeavyTests(ITestOutputHelper o)
{
    [Theory]
    [InlineData(BenchmarkKind.Cpu)]
    [InlineData(BenchmarkKind.Memory)]
    [InlineData(BenchmarkKind.Background)]
    public async Task Benchmarks_run(BenchmarkKind k)
    {
        foreach (var m in await Benchmarks.Run(k, 3, null, default)) { o.WriteLine($"{m.Name}: {m.Trials.Average():N1} {m.Unit}, variation {Stats.Cv(m.Trials):0.0}%"); Assert.Equal(3, m.Trials.Length); }
    }
}
