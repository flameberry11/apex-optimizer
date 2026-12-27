using System.Text.Json;
using Apex.Core.Bench;
using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Network;
using Apex.Core.Privileged;
using Apex.Core.Tweaks;

namespace Apex.Tests;

public sealed class LogicTests
{
    [Theory]
    [InlineData(new double[] { 100, 101, 99, 100, 100 }, new double[] { 110, 111, 109, 110, 110 }, true, Verdict.Improved)]
    [InlineData(new double[] { 100, 101, 99, 100, 100 }, new double[] { 110, 111, 109, 110, 110 }, false, Verdict.Degraded)]
    [InlineData(new double[] { 100, 100.2, 99.8, 100, 100 }, new double[] { 100.1, 100, 99.9, 100.2, 100 }, true, Verdict.NoDifference)]
    [InlineData(new double[] { 100, 60, 140, 90 }, new double[] { 105, 150, 70, 100 }, true, Verdict.Inconclusive)]
    [InlineData(new double[] { 100 }, new double[] { 200 }, true, Verdict.Inconclusive)]
    [InlineData(new double[] { 0, 0, 0 }, new double[] { 1, 1, 1 }, false, Verdict.Inconclusive)]
    public void Verdicts(double[] a, double[] b, bool higher, Verdict v) => Assert.Equal(v, Stats.Compare(a, b, higher).Verdict);

    [Fact]
    public void Consistent_but_tiny_change_is_not_called_an_improvement() =>
        Assert.Equal(Verdict.NoDifference, Stats.Compare([100, 100.01, 99.99, 100], [100.3, 100.31, 100.29, 100.3], true).Verdict);

    [Fact]
    public void Frame_statistics()
    {
        var f = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToArray();
        var s = FrameStats.From(new(f, f.Select(x => x * .98).ToArray()));
        Assert.Equal(1000 / 10.4, s.AvgFps, 3);
        Assert.Equal(20, s.Low1Fps, 3);
        Assert.StartsWith("GPU-limited", s.Bottleneck);
        Assert.Throws<InvalidOperationException>(() => FrameStats.From(new([1, 2], [])));
    }

    [Fact]
    public void PresentMon_output_is_parsed_and_the_busiest_swap_chain_wins()
    {
        const string csv = "warning: text\nApplication,ProcessID,SwapChainAddress,FrameTime,GPUBusy\r\ng.exe,1,0xA,8.0,7.5\r\ng.exe,1,0xB,100,1\r\ng.exe,1,0xA,9.0,NA\r\ng.exe,1,0xA,bad,1\r\n";
        Assert.Equal([8.0, 9.0], PresentMonCsv.Parse(csv).FrameMs);
        Assert.Equal([8.0, 9.0], PresentMonCsv.Parse("\uFEFF" + string.Join("\0", csv.ToCharArray())).FrameMs);
        Assert.Empty(PresentMonCsv.Parse("nothing").FrameMs);
    }

    [Fact]
    public void Latency_statistics()
    {
        var s = LatencyStats.From([10, 12, null, 10, 14]);
        Assert.Equal(20, s.LossPercent);
        Assert.Equal((2 + 2 + 4) / 3.0, s.Jitter, 6);
        Assert.Equal(100, LatencyStats.From([null, null]).LossPercent);
        Assert.True(NetDiagnostics.StabilityScore(LatencyStats.From([10, 10, 10, 10])) == 100);
        Assert.Equal(0, NetDiagnostics.StabilityScore(LatencyStats.From([null])));
    }

    [Fact]
    public void Bufferbloat_grades_added_latency_not_distance()
    {
        static LatencyStats L(double m) => new(10, 0, m, m, m, m, m, 0);
        Assert.Equal("A+", new BufferbloatResult(L(150), L(152), L(153), 1, 1).Grade);
        var bad = new BufferbloatResult(L(10), L(20), L(260), 1, 1);
        Assert.Equal("D", bad.Grade);
        Assert.Contains("CAKE", bad.Advice);
    }

    [Fact]
    public void Dns_query_and_answer()
    {
        var q = NetDiagnostics.BuildQuery(0x1234, "a.bc");
        Assert.Equal(new byte[] { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1, 97, 2, 98, 99, 0, 0, 1, 0, 1 }, q);
        q[2] = 0x81;
        Assert.True(NetDiagnostics.IsAnswer(q, 0x1234));
        Assert.False(NetDiagnostics.IsAnswer(q, 0x1235));
    }

    [Fact]
    public void Fan_curves()
    {
        var r = new GpuRange(30, 100);
        Assert.Null(FanCurve.Validate(FanCurve.Default, r));
        Assert.Equal(30, FanCurve.At(FanCurve.Default, 20));
        Assert.Equal(70, FanCurve.At(FanCurve.Default, 70));
        Assert.Equal(100, FanCurve.At(FanCurve.Default, 99));
        Assert.NotNull(FanCurve.Validate([new(40, 30), new(90, 40)], r)); // too quiet when hot
        Assert.NotNull(FanCurve.Validate([new(40, 80), new(60, 50), new(80, 100)], r)); // falls with heat
        Assert.NotNull(FanCurve.Validate([new(40, 10), new(80, 100)], r)); // below the card's minimum
    }

    [Fact]
    public void Gpu_settings_stay_inside_driver_and_app_limits()
    {
        var c = new GpuCaps { CoreOffset = new(-1000, 1000), MemoryOffset = new(-2000, 6000), PowerWatts = new(100, 170), DefaultPowerWatts = 170, TempLimit = new(65, 90) };
        Assert.Null(new GpuSettings { CoreOffset = 100, MemoryOffset = 500, PowerWatts = 150, TempLimit = 80 }.Validate(c));
        Assert.NotNull(new GpuSettings { CoreOffset = 900 }.Validate(c));
        Assert.NotNull(new GpuSettings { MemoryOffset = 5000 }.Validate(c));
        Assert.NotNull(new GpuSettings { PowerWatts = 200 }.Validate(c));
        Assert.NotNull(new GpuSettings { ClockCap = 1800 }.Validate(c)); // not supported by this card
        Assert.NotNull(new GpuSettings { CoreOffset = 10 }.Validate(new GpuCaps()));
    }

    [Fact]
    public void Balancer_only_targets_busy_background_apps()
    {
        var s = new BalancerSettings { Enabled = true }; var none = new HashSet<string>();
        static ProcessRow P(string n, double cpu, int pid = 5, int session = 1) => new(pid, n, cpu, 0, 0, 0, 1, session, 1);
        Assert.True(Balancer.ShouldRestrain(P("encoder.exe", 40), 95, 9, s, none));
        Assert.False(Balancer.ShouldRestrain(P("encoder.exe", 40), 50, 9, s, none));
        Assert.False(Balancer.ShouldRestrain(P("encoder.exe", 40, 9), 95, 9, s, none));
        Assert.False(Balancer.ShouldRestrain(P("dwm.exe", 40), 95, 9, s, none));
        Assert.False(Balancer.ShouldRestrain(P("service.exe", 40, session: 0), 95, 9, s, none));
        Assert.False(Balancer.ShouldRestrain(P("encoder.exe", 40), 95, 9, s, new HashSet<string> { "encoder.exe" }));
    }

    [Fact]
    public void Real_time_priority_is_refused() => Assert.Throws<ArgumentException>(() => Core.Native.Win32.SetPriority(Environment.ProcessId, 0x100));

    [Fact]
    public void Leak_detection_needs_steady_growth()
    {
        ProcessRow P(int i, bool leak) => new(leak ? 1 : 2, leak ? "leaky" : "stable", 0, 0, (long)((leak ? 200 + i * 10 : 500 + i % 2 * 40) * 1048576L), 0, 1, 1, 1);
        var d = new LeakDetector(); var t = DateTime.Now;
        for (var i = 0; i < 30; i++) d.Add([P(i, true), P(i, false)], t.AddSeconds(31 * i));
        Assert.Equal("leaky", Assert.Single(d.Suspects()).Name);
    }

    static HardwareInfo Pc => new()
    {
        Memory = [new("A1", 16L << 30, 3200, 3200, "X", "Y")], MemorySlots = 2, Cpu = new("C", 4, 8, 3000, []),
        Nics = [new("Wi-Fi", "USB NIC", Guid.NewGuid(), 1, true, true, 1, "", @"USB\X"), new("Ethernet", "NIC", Guid.NewGuid(), 2, false, false, 0, "", @"PCI\X")]
    };

    [Fact]
    public void Scanner_reports_measured_problems()
    {
        var hot = new GpuSample { Load = 99, ThermalLimited = true, Temp = 88, VramTotal = 8, VramUsed = 1 };
        var f = Scanner.Analyse(new() { Hardware = Pc, Samples = Enumerable.Repeat(new Sample { RamTotal = 16, RamUsed = 15, Gpu = hot, CommitLimit = 10, Commit = 1 }, 10).ToList(), StartupCount = 20 });
        foreach (var t in new[] { "Memory runs in single-channel mode", "Memory pressure", "GPU is limited by temperature", "GPU is the current limit", "Connected over Wi-Fi", "Many startup apps" }) Assert.Contains(f, x => x.Title == t);
        Assert.All(f, x => Assert.False(string.IsNullOrWhiteSpace(x.Evidence)));
    }

    [Fact]
    public void Scanner_stays_quiet_on_a_healthy_pc()
    {
        var f = Scanner.Analyse(new() { Hardware = new HardwareInfo(), Samples = [new Sample { RamTotal = 32, RamUsed = 8, CommitLimit = 10 }] });
        Assert.Equal(Severity.Good, Assert.Single(f).Severity);
    }

    static readonly Lazy<List<TweakDefinition>> All = new(() => Catalog.Build(HardwareDetector.Detect()));

    [Fact]
    public void Built_in_profiles_only_use_known_choices()
    {
        foreach (var p in Profiles.BuiltIn)
            foreach (var (id, option) in p.Tweaks.Where(t => !t.Key.Contains('*') && t.Key != "pow.plan"))
            {
                var d = All.Value.FirstOrDefault(t => t.Id == id);
                Assert.True(d is not null, $"{p.Name}: {id}");
                Assert.True(d.Operation.Options.Any(o => o.Key == option), $"{p.Name}: {id}={option}");
            }
    }

    [Fact]
    public void Imported_profiles_are_sanitised()
    {
        var (p, skipped) = Profiles.Import("""{"Format":1,"Name":"Mine","Description":"x\u0007y","Tweaks":{"win.gamemode":"on","win.hags":"evil","../../x":"1"}}""", All.Value);
        Assert.Equal(["win.gamemode"], p.Tweaks.Keys);
        Assert.Equal(2, skipped.Count);
        Assert.Equal("xy", p.Description);
        Assert.Throws<InvalidDataException>(() => Profiles.Import("not json", All.Value));
        Assert.Throws<InvalidDataException>(() => Profiles.Import("""{"Format":9,"Name":"a"}""", All.Value));
        Assert.Throws<InvalidDataException>(() => Profiles.Import("""{"Format":1,"Name":""}""", All.Value));
        Assert.Equal("Balanced", Profiles.Import(Profiles.Export(Profiles.BuiltIn[0]), All.Value).Profile.Name);
    }

    [Theory]
    [InlineData("shell", "{}")]
    [InlineData("tweak.apply", """{"Id":"nope","Option":"on"}""")]
    [InlineData("tweak.apply", """{"Id":"win.gamemode","Option":"calc.exe"}""")]
    [InlineData("tweak.restore", """{"Id":"win.hags","State":{"HKLM\\SOFTWARE\\Evil":"dword:1"}}""")]
    [InlineData("qos.set", """{"Exe":"a.exe'; calc #.exe","KbitPerSecond":1000,"Dscp":-1}""")]
    [InlineData("qos.set", """{"Exe":"C:\\x\\a.exe","KbitPerSecond":1000,"Dscp":-1}""")]
    [InlineData("trim", """{"drive":"C: /D"}""")]
    [InlineData("drs.set", """{"Exe":"..\\a.exe","Id":274197361,"Value":1}""")]
    [InlineData("drs.set", """{"Exe":"a.exe","Id":1,"Value":1}""")]
    [InlineData("frames", """{"Pid":1,"Seconds":9999}""")]
    [InlineData("gpu.confirm", "{}")]
    public void Broker_refuses_anything_outside_its_contract(string op, string args)
    {
        using var ops = new PrivilegedOperations();
        Assert.ThrowsAny<Exception>(() => ops.Execute(op, JsonDocument.Parse(args).RootElement));
    }
}
