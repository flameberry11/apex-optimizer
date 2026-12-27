using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Tweaks;
using Xunit;

namespace Apex.Tests;

/// <summary>Every rule that depends on hardware, run against made-up Intel, AMD and NVIDIA PCs.</summary>
public class HardwareMatrixLogicTests
{
    public static TheoryData<string> Pcs => new(SimulatedPc.All.Keys);
    static HardwareInfo Pc(string n) => SimulatedPc.All[n];
    static List<Finding> Scan(HardwareInfo h, Func<ScanInput, ScanInput>? f = null) { var x = new ScanInput { Hardware = h, Samples = [new Sample { RamTotal = 100, RamUsed = 10, CommitLimit = 100, Cores = [5], Gpu = new() { Load = 5 } }] }; return Scanner.Analyse(f?.Invoke(x) ?? x); }

    [Theory, MemberData(nameof(Pcs))]
    public void Catalog_and_scan_work_on(string name)
    {
        var hw = Pc(name); var all = Catalog.Build(hw);
        Assert.Equal(all.Count, all.Select(d => d.Id).Distinct().Count());
        foreach (var d in all) { Assert.Contains(d.Operation.Options, o => o.Key == d.RecommendedKey); _ = d.Hardware?.Invoke(hw); }
        Assert.NotEmpty(Scan(hw)); Assert.NotEmpty(ProcessControl.Choices(hw.Cpu));
        foreach (var (_, c) in ProcessControl.Choices(hw.Cpu).Skip(1)) { var ids = ProcessControl.CpuSets(hw.Cpu, c); Assert.InRange(ids.Length, 1, hw.Cpu.Threads - 1); }
        Assert.Equal(hw.Cpu.IsHybrid, all.Single(d => d.Id == "pow.epp1").Hardware!(hw) is null);
    }

    [Theory]
    [InlineData("intel-hybrid+radeon", "AMD Radeon RX 7800 XT", false)] [InlineData("intel+arc", "Intel(R) Arc(TM) B580 Graphics", true)] [InlineData("x3d-dual+radeon", "AMD Radeon RX 9070 XT", true)]
    [InlineData("x3d-single+nvidia", "NVIDIA GeForce RTX 4070", true)] [InlineData("ryzen-old+polaris", "Radeon RX 580 Series", false)] [InlineData("amd-laptop", "NVIDIA GeForce RTX 4060 Laptop GPU", true)] [InlineData("intel-laptop-igpu", "Intel(R) Arc(TM) Graphics", null)]
    public void Picks_the_gaming_card_and_reads_resizable_bar(string pc, string card, bool? bar)
    {
        var h = Pc(pc); Assert.Equal(card, h.MainGpu!.Name); Assert.Equal(bar, h.MainGpu.ResizableBar);
        Assert.Equal(bar == false, Scan(h).Any(f => f.Title.Contains("Resizable BAR")));
    }

    [Theory]
    [InlineData("AMD", "AMD Radeon(TM) Graphics", true)] [InlineData("AMD", "AMD Radeon 780M Graphics", true)] [InlineData("AMD", "AMD Radeon(TM) Vega 8 Graphics", true)] [InlineData("AMD", "AMD Radeon 780M", true)]
    [InlineData("AMD", "AMD Radeon RX 6600M", false)] [InlineData("AMD", "AMD Radeon VII", false)] [InlineData("AMD", "AMD Radeon Pro W6600", false)] [InlineData("AMD", "AMD Radeon R9 200 Series", false)]
    [InlineData("Intel", "Intel(R) Iris(R) Xe Graphics", true)] [InlineData("Intel", "Intel(R) Arc(TM) 140V GPU (16GB)", true)] [InlineData("Intel", "Intel(R) Arc(TM) A770 Graphics", false)] [InlineData("Intel", "Intel(R) Arc(TM) A370M Graphics", false)] [InlineData("Intel", "Intel(R) Arc(TM) Pro A60 Graphics", false)]
    [InlineData("NVIDIA", "NVIDIA GeForce GTX 1060 6GB", false)]
    public void Tells_integrated_from_discrete(string vendor, string name, bool integrated) => Assert.Equal(integrated, GpuInfo.IsIntegrated(vendor, name));

    [Fact]
    public void Two_chiplet_x3d_keeps_core_parking()
    {
        Assert.Equal(["x3d-dual+radeon"], SimulatedPc.All.Where(p => p.Value.Cpu.ParkingManaged).Select(p => p.Key));
        var hw = Pc("x3d-dual+radeon"); var all = Catalog.Build(hw); Assert.Equal("10", all.Single(d => d.Id == "pow.parking").RecommendedKey);
        Assert.Equal("100", Catalog.Build(Pc("x3d-single+nvidia")).Single(d => d.Id == "pow.parking").RecommendedKey);
        Assert.Equal(16, ProcessControl.CpuSets(hw.Cpu, CoreChoice.CacheCores).Length); Assert.Empty(ProcessControl.CpuSets(hw.Cpu, CoreChoice.PerformanceCores));
        var db = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            var e = new TweakEngine(new Store(db), hw, all, new LocalHost(), new LocalHost());
            foreach (var p in Profiles.BuiltIn) { var r = Profiles.Resolve(p, e, hw); Assert.DoesNotContain(r, t => t.Id.StartsWith("pow.parking") && t.Option == "100"); Assert.DoesNotContain(r, t => t.Id == "pow.plan" && t.Option.StartsWith("8c5e7fda")); }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    [Fact]
    public void Hags_is_offered_only_where_the_driver_supports_it()
    {
        string? Why(string pc) => Catalog.Build(Pc(pc)).Single(d => d.Id == "win.hags").Hardware!(Pc(pc));
        Assert.Null(Why("intel+arc")); Assert.NotNull(Why("ryzen-old+polaris")); Assert.NotNull(Why("no-gpu"));
    }

    [Fact]
    public void Finds_mainboard_cable_battery_and_background_gpu_use()
    {
        var h = Pc("x3d-dual+radeon"); var wrong = h with { Displays = [h.Displays[0] with { Adapter = "AMD Radeon(TM) Graphics" }] };
        Assert.Contains(Scan(wrong), f => f.Title.Contains("mainboard")); Assert.DoesNotContain(Scan(wrong with { IsLaptop = true }), f => f.Title.Contains("mainboard"));
        Assert.DoesNotContain(Scan(h with { Displays = [h.Displays[0] with { Adapter = "AMD Radeon RX 9070 XT" }] }), f => f.Title.Contains("mainboard"));
        Assert.Contains(Scan(h, x => x with { OnBattery = true }), f => f.Title == "Running on battery");
        var m = Scan(h with { MemoryIntegrity = true }).Single(f => f.Title.StartsWith("Memory Integrity")); Assert.Null(m.TweakId); Assert.Equal(Severity.Info, m.Severity);
        Assert.Contains(Scan(h with { Gpus = [h.Gpus[0] with { Name = "Microsoft Basic Display Adapter" }] }), f => f.Title.StartsWith("No graphics driver"));
    }

    [Fact]
    public void Gpu_counters_are_split_by_adapter_and_process()
    {
        (string, double)[] c = [("pid_10_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 30), ("pid_11_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 20), ("pid_10_luid_0x0_0xB_phys_0_eng_0_engtype_3D", 40), ("pid_10_luid_0x0_0xA_phys_0_eng_3_engtype_VideoDecode", 90)];
        Assert.Equal(50, Telemetry.Busiest(c)); Assert.Equal(0, Telemetry.Busiest([]));
        var p = Telemetry.GpuUsers.ByProcess(c); Assert.Equal(90, p[10]); Assert.Equal(20, p[11]);
    }

    [Fact]
    public void Vendor_sensors_fill_the_sample_and_gaps_stay_empty()
    {
        List<SensorReading> r = [new("AMD Radeon RX 7800 XT", "GPU Core", "Temperature", 61), new("AMD Radeon RX 7800 XT", "GPU Core", "Clock", 2400), new("AMD Radeon RX 7800 XT", "GPU Package", "Power", 210), new("Intel UHD", "GPU Core", "Clock", 300)];
        var s = Telemetry.Merge(new() { Load = 9 }, r, "AMD Radeon RX 7800 XT"); Assert.Equal((61, 2400, 210.0, 9.0), (s.Temp!.Value, s.CoreMhz!.Value, s.Watts!.Value, s.Load)); Assert.Null(s.FanPercent); Assert.Null(s.MemoryMhz);
        Assert.Null(Telemetry.Merge(new(), [], "x").Temp); Assert.Null(Telemetry.Merge(new(), r, "Other card").Temp); Assert.Equal(61, Telemetry.Merge(new(), r, "Other spelling", true).Temp);
        Assert.Equal(300, Telemetry.Merge(new(), [new("Intel(R) Arc(TM) B580", "GPU Core", "Clock", 300)], "Intel Arc B580").CoreMhz);
    }

    [Theory]
    [InlineData(null, true, "GpuPreference=2;")] [InlineData("SwapEffectUpgradeEnable=1;", true, "SwapEffectUpgradeEnable=1;GpuPreference=2;")] [InlineData("GpuPreference=1;AutoHDREnable=0;", true, "AutoHDREnable=0;GpuPreference=2;")] [InlineData("GpuPreference=2;", false, "")]
    public void Gpu_choice_keeps_other_values(string? before, bool fast, string after) => Assert.Equal(after, GpuChoice.Edit(before, fast));
}

public class HardwareMatrixLiveTests
{
    [Fact]
    public void This_pc_reports_vendor_neutral_gpu_facts()
    {
        var h = HardwareDetector.Detect(); Assert.NotNull(h.Scheduling); Assert.All(h.Cpu.Sets, s => Assert.True(s.L3 > 0));
        foreach (var g in h.Gpus) { Assert.True(g.Window > 0); if (!g.Integrated) Assert.True(g.Vram > 0); }
        Assert.All(h.Displays, d => Assert.NotEmpty(d.Adapter));
    }

    /// <summary>The path AMD and Intel cards use, exercised here without NVIDIA's library.</summary>
    [Fact]
    public async Task Telemetry_works_without_a_vendor_library()
    {
        using var t = new Telemetry(HardwareDetector.Detect(), false); await Task.Delay(5000);
        Assert.Null(t.Nvml); var g = t.Latest.Gpu; Assert.NotNull(g); Assert.InRange(g.Load, 0, 100); Assert.True(g.VramUsed > 0); Assert.NotNull(g.Temp); Assert.NotNull(g.CoreMhz);
        using var users = new Telemetry.GpuUsers(); await Task.Delay(1500); Assert.All(users.Read(), u => { Assert.True(u.Key >= 0); Assert.True(u.Value >= 0); });
    }
}