using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Tweaks;
using Apex.Core.WindowsTools;
using Xunit.Abstractions;

namespace Apex.Tests;

/// <summary>Finding games, choosing their settings, and the removal list.</summary>
public sealed class GameScanLogicTests
{
    const long Mb = 1 << 20;

    [Fact]
    public void The_game_is_picked_among_its_helpers()
    {
        string? P(string game, params (string, long, bool)[] f) => GameFinder.PickExe(game, f);
        Assert.Equal(@"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", P("VALORANT", ("VALORANT.exe", Mb / 2, false), (@"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", 90 * Mb, false), (@"Engine\Extras\UEPrereqSetup_x64.exe", 40 * Mb, false)));
        Assert.Equal("Hollow Knight.exe", P("Hollow Knight", ("UnityCrashHandler64.exe", Mb, false), ("Hollow Knight.exe", Mb / 2, true)));
        Assert.Equal(@"game\bin\win64\cs2.exe", P("Counter-Strike 2", (@"game\bin\win64\cs2.exe", 3 * Mb, false), (@"game\bin\win64\vconsole2.exe", 2 * Mb, false), (@"installers\vcredist_x64.exe", 20 * Mb, false)));
        Assert.Equal(@"x64\witcher3.exe", P("The Witcher 3: Wild Hunt", (@"x64\witcher3.exe", 60 * Mb, false), ("REDprelauncher.exe", 80 * Mb, false)));
        Assert.Equal("Launch Party.exe", P("Launch Party", ("Launch Party.exe", 5 * Mb, false)));
        Assert.Null(P("Some Game", ("unins000.exe", Mb, false), ("CrashReporter.exe", Mb, false))); Assert.Null(P("Empty"));
    }

    [Fact]
    public void Recommended_game_settings_respect_the_hardware_and_never_go_too_far()
    {
        var high = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); var g = new FoundGame("G", @"C:\G\g.exe", "Steam"); Guid[] plans = [Power.Balanced, high];
        var d = GameFinder.Recommend(g, new HardwareInfo(), Power.Balanced, plans);
        Assert.Equal(high.ToString(), d.PowerPlan); Assert.Equal(Win32.AboveNormal, d.Priority); Assert.Null(d.Gpu); Assert.False(d.PauseDownloads);
        Assert.Null(GameFinder.Recommend(g, new HardwareInfo { IsLaptop = true }, Power.Balanced, plans).PowerPlan);
        Assert.Null(GameFinder.Recommend(g, new HardwareInfo(), Guid.NewGuid(), plans).PowerPlan);
        Assert.Null(GameFinder.Recommend(g, new HardwareInfo(), Power.Balanced, [Power.Balanced]).PowerPlan);
        Assert.Throws<ArgumentException>(() => GameFinder.Recommend(g with { Exe = null }, new HardwareInfo(), Power.Balanced, plans));
    }

    [Fact]
    public void Automatic_windows_settings_are_low_risk_and_need_no_rights()
    {
        var all = Catalog.Build(new HardwareInfo()).Select(d => new TweakStatus(d, "something else", "x", null, false)).ToList(); var pick = GameFinder.WindowsSettings(all);
        Assert.NotEmpty(pick); Assert.All(pick, s => { Assert.False(s.Definition.RequiresAdmin); Assert.Equal(RiskLevel.Low, s.Definition.Risk); Assert.False(s.Definition.Optional); });
        Assert.Empty(GameFinder.WindowsSettings(all.Select(s => s with { CurrentKey = s.Definition.RecommendedKey })));
    }

    [Fact]
    public void Removal_list_is_consistent_and_leaves_essentials_alone()
    {
        Assert.Equal(Debloater.List.Length, Debloater.List.Select(b => b.Package.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(DebloatLevel.Safe, Debloater.List.Single(b => b.Package == "Microsoft.Copilot").Level);
        string[] keep = ["Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.GamingServices", "Microsoft.GamingApp", "Microsoft.Xbox.TCUI", "Microsoft.XboxIdentityProvider", "Microsoft.SecHealthUI", "MicrosoftWindows.Client.WebExperience", "Microsoft.WindowsCalculator", "Microsoft.Windows.Photos", "Microsoft.WindowsNotepad", "Microsoft.Paint", "Microsoft.WindowsTerminal", "Microsoft.ScreenSketch"];
        Assert.DoesNotContain(Debloater.List, b => keep.Contains(b.Package, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void New_settings_are_switches_and_change_nothing_unasked()
    {
        var all = Catalog.Build(new HardwareInfo()); string[] ids = ["ai.recall", "ai.clicktodo", "ai.paint", "ai.edge", "win.autohdr", "win.gamebar.button", "ui.taskbaranim", "priv.tracklaunch", "priv.recentdocs", "priv.language", "priv.speech", "priv.typing", "win.storeupdates", "svc.trkwks"];
        foreach (var id in ids) { var d = all.Single(x => x.Id == id); Assert.True(d.Switch is not null, id); Assert.True(d.Optional, id); }
    }
}

[Trait("Kind", "Live")]
public sealed class GameScanLiveTests(ITestOutputHelper o)
{
    [Fact]
    public void Scan_finds_programs_that_exist()
    {
        var t = System.Diagnostics.Stopwatch.StartNew(); var l = GameFinder.Scan(); o.WriteLine($"{t.ElapsedMilliseconds} ms"); foreach (var g in l) o.WriteLine($"{g.Source}: {g.Name} -> {g.Exe}");
        Assert.All(l.Where(g => g.Exe is not null), g => Assert.True(File.Exists(g.Exe)));
    }
}
