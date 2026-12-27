using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Network;
using Apex.Core.Tweaks;
using Xunit.Abstractions;

namespace Apex.Tests;

/// <summary>Needs a working connection. Checks that the diagnostics return coherent measurements, not particular speeds.</summary>
[Trait("Kind", "Internet")]
public sealed class InternetTests(ITestOutputHelper o)
{
    [Fact]
    public async Task Path_route_and_mtu()
    {
        var path = NetDiagnostics.AnalysePath("1.1.1.1"); var route = NetDiagnostics.Trace("1.1.1.1"); var mtu = NetDiagnostics.PathMtu("1.1.1.1");
        var p = await path; o.WriteLine(p.ToString());
        Assert.NotNull(p.Server); Assert.True(p.Server.Lost < p.Server.Sent); Assert.False(string.IsNullOrWhiteSpace(p.Diagnosis));
        var r = await route; foreach (var h in r) o.WriteLine(h.ToString());
        Assert.Equal("1.1.1.1", r[^1].Address);
        var m = await mtu; o.WriteLine($"MTU {m}"); Assert.True(m is null or (>= 576 and <= 1500));
    }

    [Fact]
    public async Task Dns_and_regions()
    {
        var dns = NetDiagnostics.BenchmarkDns(); var regions = NetDiagnostics.CompareRegions();
        var d = await dns; foreach (var x in d) o.WriteLine(x.ToString());
        Assert.Contains(d, x => x.MedianMs is > 0);
        var r = await regions; foreach (var x in r) o.WriteLine(x.ToString());
        Assert.Contains(r, x => x.Ms is > 0);
    }
}

/// <summary>Separate class so it can run alone: it saturates the connection.</summary>
[Trait("Kind", "Internet")]
public sealed class BufferbloatTests(ITestOutputHelper o)
{
    [Fact]
    public async Task Bufferbloat_measures_all_three_phases()
    {
        var b = await NetDiagnostics.Bufferbloat(seconds: 4); o.WriteLine(b.ToString());
        Assert.True(b.DownMbps > 0 && b.UpMbps > 0 && b.Idle.Sent > 0 && b.Down.Sent > 0 && b.Up.Sent > 0);
    }
}

public sealed class RecommendationLogicTests
{
    [Fact]
    public void Scanner_never_suggests_a_network_value_it_has_not_measured()
    {
        var hw = new HardwareInfo { Nics = [new("Wi-Fi", "NIC", Guid.NewGuid(), 1, true, true, 1, "", @"USB\X")] };
        var tweaks = Catalog.Build(hw).Where(d => d.Id.StartsWith("net.mtu.") || d.Id.StartsWith("net.dns.")).ToList();
        Assert.Equal(2, tweaks.Count); Assert.All(tweaks, d => Assert.True(d.MeasureFirst));
        var f = Scanner.Analyse(new() { Hardware = hw, Samples = [], Tweaks = tweaks.Select(d => new TweakStatus(d, d.Operation.Options[2].Key, "x", null, false)).ToList() });
        Assert.DoesNotContain(f, x => x.TweakId is not null);
    }
}
