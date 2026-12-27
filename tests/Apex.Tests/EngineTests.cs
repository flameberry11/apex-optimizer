using System.Text.Json;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Tweaks;

namespace Apex.Tests;

/// <summary>In-memory operation so engine tests never touch the system.</summary>
sealed class FakeOperation(string value) : StateOperation
{
    public string Value = value;
    public bool Ignore, Throw;
    public override IReadOnlyList<string> Targets => ["v"];
    public override SortedDictionary<string, string?> Capture() => new() { ["v"] = Value };
    public override string? Match(IReadOnlyDictionary<string, string?> s) => Options.Any(o => o.Key == s["v"]) ? s["v"] : null;
    public override void Apply(string key)
    {
        RequireOption(key);
        if (Throw) { Value = "half-written"; throw new InvalidOperationException("boom"); }
        if (!Ignore) Value = key;
    }
    public override void Restore(IReadOnlyDictionary<string, string?> s) => Value = s["v"]!;
    protected override bool ValidValue(string t, string? v) => v is "a" or "b" or "c" or "custom";
}

public sealed class EngineTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "apex-test-" + Guid.NewGuid().ToString("N"));
    readonly Store _store;
    readonly FakeOperation _x = Op("a"), _y = Op("a");
    readonly TweakEngine _engine;

    static FakeOperation Op(string v) => new(v) { Options = [new("a", "A"), new("b", "B"), new("c", "C")] };
    static TweakDefinition Def(string id, ITweakOperation op) => new()
    {
        Id = id, Name = id, Category = "T", Description = "d", ExpectedImpact = "i", Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, DocUrl = "https://x",
        Operation = op, DefaultKey = "a", RecommendedKey = "b"
    };

    public EngineTests()
    {
        _store = new Store(Path.Combine(_dir, "t.db"));
        _engine = Make(Def("x", _x), Def("y", _y) with { Conflicts = ["x"] });
    }

    TweakEngine Make(params TweakDefinition[] d) => new(_store, new HardwareInfo(), d, new LocalHost(), new LocalHost());
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); }

    [Fact]
    public async Task Rollback_returns_to_the_value_before_the_first_change()
    {
        _x.Value = "custom";
        await _engine.ApplyAsync([("x", "b")]);
        await _engine.ApplyAsync([("x", "c")]);
        Assert.Equal("c", _x.Value);
        var r = await _engine.RollbackAsync("x");
        Assert.True(r.Success, r.Message);
        Assert.Equal("custom", _x.Value);
        Assert.Empty(_store.Journal(openOnly: true));
    }

    [Fact]
    public async Task Failed_apply_restores_the_original()
    {
        _x.Throw = true;
        var r = Assert.Single(await _engine.ApplyAsync([("x", "b")]));
        Assert.False(r.Success);
        Assert.Equal("a", _x.Value);
        Assert.Equal(JournalState.Failed, _store.Journal()[0].State);
    }

    [Fact]
    public async Task Change_that_does_not_stick_is_reported_as_failure()
    {
        _x.Ignore = true;
        Assert.False((await _engine.ApplyAsync([("x", "b")]))[0].Success);
    }

    [Fact]
    public async Task Atomic_batch_undoes_earlier_changes_when_one_fails()
    {
        var z = Op("a"); z.Throw = true;
        var e = Make(Def("x", _x), Def("z", z));
        await e.ApplyAsync([("x", "b"), ("z", "b")], atomic: true);
        Assert.Equal("a", _x.Value);
        Assert.Empty(_store.Journal(openOnly: true));
    }

    [Fact]
    public async Task Conflicts_invalid_options_and_unknown_ids_are_refused()
    {
        await _engine.ApplyAsync([("x", "b")]);
        var r = await _engine.ApplyAsync([("y", "b"), ("x", "nope"), ("missing", "b")]);
        Assert.All(r, x => Assert.False(x.Success));
        Assert.Contains("Conflicts", r[0].Message);
        Assert.Equal("a", _y.Value);
    }

    [Fact]
    public async Task Temporary_rollback_keeps_the_permanent_change()
    {
        await _engine.ApplyAsync([("x", "b")]);
        await _engine.ApplyAsync([("x", "c")], temporary: true);
        await _engine.RollbackTemporaryAsync();
        Assert.Equal("b", _x.Value);
        await _engine.RollbackAllAsync();
        Assert.Equal("a", _x.Value);
    }

    [Fact]
    public async Task Change_interrupted_by_a_crash_can_be_recovered()
    {
        _store.JournalBegin("x", "x", "b", JsonSerializer.Serialize(new { v = "a" }), false, "batch");
        _x.Value = "b";
        Assert.Single(_engine.Interrupted());
        Assert.True((await _engine.RollbackAsync("x")).Success);
        Assert.Equal("a", _x.Value);
    }

    [Fact]
    public async Task Tampered_journal_is_refused()
    {
        _store.JournalBegin("x", "x", "b", JsonSerializer.Serialize(new { v = "evil" }), false, "batch");
        Assert.False((await _engine.RollbackAsync("x")).Success);
        Assert.Equal("a", _x.Value);
    }
}

/// <summary>Reads the real system. Nothing here writes.</summary>
public sealed class CatalogTests
{
    static readonly Lazy<(HardwareInfo Hw, List<TweakDefinition> Tweaks)> Real = new(() => { var h = HardwareDetector.Detect(); return (h, Catalog.Build(h)); });

    [Fact]
    public void Definitions_are_consistent()
    {
        var all = Real.Value.Tweaks;
        Assert.True(all.Count > 50, $"only {all.Count}");
        Assert.Equal(all.Count, all.Select(t => t.Id).Distinct().Count());
        var ids = all.Select(t => t.Id).ToHashSet();
        foreach (var t in all)
        {
            var keys = t.Operation.Options.Select(o => o.Key).ToList();
            Assert.True(keys.Contains(t.DefaultKey), t.Id + " default");
            Assert.True(keys.Contains(t.RecommendedKey), t.Id + " recommended");
            Assert.Equal(keys.Count, keys.Distinct().Count());
            Assert.StartsWith("https://", t.DocUrl);
            Assert.True(t.Description.Length > 20 && t.ExpectedImpact.Length > 3, t.Id);
            Assert.All(t.Conflicts.Concat(t.Dependencies), c => Assert.Contains(c, ids));
        }
    }

    [Fact]
    public void Never_targets_security_components()
    {
        string[] banned = ["defender", "windefend", "firewall", "mpssvc", "enablelua", "secureboot", "featuresettingsoverride", "wuauserv", "securityhealth"];
        foreach (var t in Real.Value.Tweaks)
            foreach (var target in t.Operation.Targets)
                Assert.DoesNotContain(banned, b => target.Contains(b, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_available_tweak_reads_and_its_state_validates()
    {
        foreach (var t in Real.Value.Tweaks.Where(t => t.Incompatibility(Real.Value.Hw) is null))
        {
            var s = t.Operation.Capture();
            t.Operation.ValidateState(s);
            t.Operation.Match(s);
        }
    }

    [Fact]
    public void Foreign_state_is_rejected()
    {
        var t = Real.Value.Tweaks.First(x => x.Id == "win.hags");
        Assert.Throws<InvalidDataException>(() => t.Operation.ValidateState(new Dictionary<string, string?> { ["HKLM\\SOFTWARE\\Evil"] = "dword:1" }));
        Assert.Throws<InvalidDataException>(() => t.Operation.ValidateState(new Dictionary<string, string?> { [t.Operation.Targets[0]] = "string:calc.exe" }));
    }

    [Fact]
    public void Hardware_is_detected()
    {
        var h = Real.Value.Hw;
        Assert.True(h.Cpu.Threads > 0 && h.TotalRam > 0 && h.Disks.Count > 0);
        Assert.Equal(h.Cpu.Threads, h.Cpu.Sets.Count);
    }
}
