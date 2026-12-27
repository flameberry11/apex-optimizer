using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Tweaks;

namespace Apex.Tests;

/// <summary>Settings that are a trade-off or a matter of taste.</summary>
public sealed class OptionalTweakLogicTests
{
    static readonly Lazy<List<TweakDefinition>> All = new(() => Catalog.Build(new HardwareInfo()));

    [Fact]
    public void Optional_settings_carry_a_note_and_are_never_suggested()
    {
        var optional = All.Value.Where(d => d.Optional).ToList();
        Assert.True(optional.Count >= 14, $"only {optional.Count}");
        Assert.All(optional, d => { Assert.NotEmpty(d.RecommendationNote); Assert.Equal(d.DefaultKey, d.RecommendedKey); });
        foreach (var o in Enumerable.Range(0, 2))
        {
            var f = Scanner.Analyse(new() { Hardware = new HardwareInfo(), Samples = [], Tweaks = optional.Select(d => new TweakStatus(d, d.Operation.Options[o].Key, "x", null, false)).ToList() });
            Assert.DoesNotContain(f, x => x.TweakId is not null);
        }
    }

    [Fact]
    public void Profiles_only_name_settings_and_options_that_exist()
    {
        foreach (var p in Profiles.BuiltIn)
            foreach (var (id, option) in p.Tweaks.Where(t => !t.Key.Contains('*') && t.Key != "pow.plan"))
            {
                var d = All.Value.FirstOrDefault(x => x.Id == id);
                Assert.True(d is not null, $"{p.Name}: {id}");
                Assert.True(d.Operation.Options.Any(o => o.Key == option), $"{p.Name}: {id}={option}");
            }
    }

    [Fact]
    public void Refresh_rates_offer_the_best_rate_and_the_scanner_reports_a_slow_display()
    {
        HardwareInfo Hw(int hz) => new() { Displays = [new(@"\\.\DISPLAY1", 1, 1920, 1080, hz, [60, 144])] };
        var d = Catalog.Build(Hw(60)).Single(x => x.Id == "dsp.refresh.1");
        Assert.Equal("144", d.RecommendedKey); Assert.Equal("60", d.DefaultKey);
        Assert.Throws<InvalidDataException>(() => d.Operation.ValidateState(new Dictionary<string, string?> { [@"\\.\DISPLAY1"] = "0" }));
        // A custom rate above the listed ones is kept, never "corrected" downwards.
        Assert.Equal("165", Catalog.Build(Hw(165)).Single(x => x.Id == "dsp.refresh.1").RecommendedKey);
        bool Told(int hz) => Scanner.Analyse(new() { Hardware = Hw(hz), Samples = [], Tweaks = [] }).Any(f => f.Area == "Display");
        Assert.True(Told(60)); Assert.False(Told(144)); Assert.False(Told(143)); Assert.False(Told(165));
    }

    [Fact]
    public void Pointer_and_shortcut_states_are_read_strictly()
    {
        var pointer = All.Value.Single(d => d.Id == "in.pointer").Operation;
        Dictionary<string, string?> P(string a, string b, string c) => new() { ["threshold1"] = a, ["threshold2"] = b, ["acceleration"] = c };
        Assert.Equal("on", pointer.Match(P("6", "10", "1"))); Assert.Equal("off", pointer.Match(P("0", "0", "0")));
        pointer.ValidateState(P("4", "12", "2"));
        Assert.Throws<InvalidDataException>(() => pointer.ValidateState(P("6", "10", "9")));
        Assert.Throws<InvalidDataException>(() => pointer.ValidateState(P("-1", "10", "1")));

        var keys = All.Value.Single(d => d.Id == "in.keyshortcuts").Operation;
        Dictionary<string, string?> K(string s, string f, string t) => new() { ["Sticky"] = s, ["Filter"] = f, ["Toggle"] = t };
        Assert.Equal("off", keys.Match(K("off", "off", "off"))); Assert.Null(keys.Match(K("off", "on", "on")));
        Assert.Throws<InvalidDataException>(() => keys.ValidateState(K("maybe", "on", "on")));
    }
}

/// <summary>Real Windows calls. Input settings are written back with the values they already have; power values go to a plan the test creates and deletes.</summary>
[Trait("Kind", "Live")]
public sealed class NewTweakLiveTests
{
    [Fact]
    public void Input_settings_can_be_read_and_written_back_unchanged()
    {
        foreach (var d in Catalog.Build(new HardwareInfo()).Where(d => d.Id.StartsWith("in.") || d.Id.StartsWith("ui.")))
        {
            var before = d.Operation.Capture();
            d.Operation.ValidateState(before);
            d.Operation.Restore(before);
            Assert.Equal(before, d.Operation.Capture());
        }
    }

    [Fact]
    public void Every_offered_refresh_rate_is_accepted_by_the_driver_without_switching()
    {
        foreach (var d in Display.Read())
        {
            Assert.All(d.Rates, r => Assert.True(Display.Accepts(d.Device, r), $"{d.Device} {r}"));
            Assert.False(Display.Accepts(d.Device, 7)); Assert.Equal(d.Hz, Display.GetRate(d.Device));
        }
    }

    [Fact]
    public void Wifi_scanning_pauses_and_returns()
    {
        if (Apex.Core.Network.Wifi.Scanning() is not true) return;
        using (var q = Apex.Core.Network.Wifi.Quiet()) { Assert.NotNull(q); Assert.False(Apex.Core.Network.Wifi.Scanning()); }
        Assert.True(Apex.Core.Network.Wifi.Scanning());
    }

    [Theory]
    [InlineData("0012ee47-9041-4b5d-9b77-535fba8b1442", "fc95af4d-40e7-4b6d-835a-56d131dbc80e", 0, 15, 100)]
    [InlineData("0012ee47-9041-4b5d-9b77-535fba8b1442", "0b2d69d7-a2a1-449c-9680-f91c70521c60", 0, 1, 2)]
    [InlineData("2a737441-1930-4402-8d77-b2bebba308a3", "d4e98f31-5ffe-4ce1-be31-1b38b384c009", 0, 2, 3)]
    [InlineData("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, 1, 3)]
    [InlineData("54533251-82be-4824-96c1-47b60b740d00", "94d3a615-a899-4ac5-ae2b-e4d8f634367f", 0, 1, 1)]
    [InlineData("54533251-82be-4824-96c1-47b60b740d00", "616cdaa5-695e-4545-97ad-97dc2d1bdd88", 50, 100, 50)]
    [InlineData("54533251-82be-4824-96c1-47b60b740d00", "616cdaa5-695e-4545-97ad-97dc2d1bdd89", 50, 100, 50)]
    [InlineData("54533251-82be-4824-96c1-47b60b740d00", "5d76a2ca-e8c0-402f-a133-2158492d58ad", 0, 1, 0)]
    public void New_power_values_are_accepted_by_a_temporary_plan(string sub, string setting, uint a, uint b, uint c)
    {
        Guid s = new(sub), g = new(setting); var active = Power.ActiveScheme();
        Assert.True(Power.TryRead(active, s, g, out var before));
        var plan = Power.Duplicate(active, Power.ApexPrefix + "test " + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            foreach (var v in new[] { a, b, c }) { Power.Write(plan, s, g, v); Assert.True(Power.TryRead(plan, s, g, out var now)); Assert.Equal(v, now); }
        }
        finally { Power.DeleteApexScheme(plan); }
        Assert.True(Power.TryRead(active, s, g, out var after)); Assert.Equal(before, after); Assert.Equal(active, Power.ActiveScheme());
    }
}
