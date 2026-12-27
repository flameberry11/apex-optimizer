using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Tweaks;

namespace Apex.Tests;

/// <summary>The settings taken from the reviewed pack, and the on/off switches.</summary>
public sealed class PackLogicTests
{
    static readonly Lazy<List<TweakDefinition>> All = new(() => Catalog.Build(new HardwareInfo()));

    [Fact]
    public void Every_pack_setting_exists_and_is_an_on_off_switch()
    {
        foreach (var id in Catalog.PackIds)
        {
            var d = All.Value.SingleOrDefault(x => x.Id == id);
            Assert.True(d is not null, id);
            Assert.True(d.Switch is not null, id + " has no switch");
        }
    }

    [Fact]
    public void A_switch_only_uses_options_that_exist_and_reaches_the_windows_default()
    {
        foreach (var d in All.Value)
        {
            if (d.Switch is not { } s) continue;
            var keys = d.Operation.Options.Select(o => o.Key).ToList();
            Assert.True(keys.Contains(s.On) && keys.Contains(s.Off) && s.On != s.Off, d.Id);
            Assert.True(d.DefaultKey == s.On || d.DefaultKey == s.Off, d.Id + " default");
        }
    }

    [Fact]
    public void Settings_with_more_states_keep_their_list()
    {
        Assert.Null(All.Value.Single(d => d.Id == "win.quantum").Switch);
        Assert.Null(All.Value.Single(d => d.Id == "mem.pagefile").Switch);
        Assert.Equal(("manual", "disabled"), All.Value.Single(d => d.Id == "svc.remoteregistry").Switch);
        Assert.Equal(("delayed", "disabled"), All.Value.Single(d => d.Id == "svc.wsearch").Switch);
    }

    [Fact]
    public void Harmful_pack_settings_never_reach_the_catalog()
    {
        string[] banned = ["smartscreen", "disableantispyware", "noautoupdate", "largesystemcache", "secondleveldatacache", "waittokillservicetimeout", "autoendtasks", "mitigationoptions", "perfoptions", "disablerawsecurity", "svchostsplit", "intelppm", "w32time", "clearpagefile"];
        foreach (var d in All.Value)
            foreach (var t in d.Operation.Targets)
                Assert.DoesNotContain(banned, b => t.Contains(b, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Hibernation_reads_the_real_state_and_rejects_foreign_values()
    {
        var o = All.Value.Single(d => d.Id == "win.hibernation").Operation;
        Assert.Equal(File.Exists(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "hiberfil.sys")), Power.Hibernation().On);
        Assert.Contains(o.Match(o.Capture()), new[] { "on", "off" });
        Assert.Throws<InvalidDataException>(() => o.ValidateState(new Dictionary<string, string?> { ["hibernation"] = "off & calc" }));
        Assert.ThrowsAny<Exception>(() => o.Apply("reduced"));
    }
}