using System.Text.RegularExpressions;
using Apex.Core.Appearance;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Language;
using Apex.Core.Tweaks;
using Xunit;

namespace Apex.Tests;

/// <summary>The chosen language is shared by the whole process, so these tests run on their own.</summary>
[CollectionDefinition("Language", DisableParallelization = true)] public sealed class LanguageCollection;

[Collection("Language")]
public sealed partial class LanguageLogicTests : IDisposable
{
    public LanguageLogicTests() => Lang.Use("ar");
    public void Dispose() => Lang.Use("en");
    static bool Arabic(string s) => s.Any(c => c is >= '\u0600' and <= '\u06FF');
    static string Bare(string s) => s.Replace("\u200E", "").Replace("\u200F", "");
    [GeneratedRegex(@"\{\d+\}")] private static partial Regex Part();

    [Fact]
    public void Every_pair_is_complete_and_uses_known_parts()
    {
        var all = Lang.Pairs().ToList(); Assert.True(all.Count > 1700); Assert.Equal(all.Count, all.Select(p => p.English).Distinct().Count());
        Assert.All(all, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Arabic), p.English);
            Assert.True(Part().Matches(p.Arabic).Select(m => m.Value).Except(Part().Matches(p.English).Select(m => m.Value)).ToList() is [], p.English);
            Assert.Equal(p.English.Count(c => c == '\n'), p.Arabic.Count(c => c == '\n'));
        });
    }

    [Fact]
    public void Every_setting_profile_and_theme_is_translated()
    {
        // Built for each simulated PC, so settings for other hardware are covered too.
        var missing = SimulatedPc.All.Values.Append(HardwareDetector.Detect()).SelectMany(Catalog.Build).DistinctBy(d => d.Id)
            .SelectMany(d => new[] { d.Name, d.Description, d.ExpectedImpact, d.RecommendationNote, d.Category })
            .Concat(Profiles.BuiltIn.SelectMany(p => new[] { p.Name, p.Description })).Concat(Look.All.Select(l => l.Description))
            .Where(t => t.Length > 0 && !Arabic(Lang.T(t))).Distinct().Except(["Windows", "Recall", "SysMain (Superfetch)", "Windows Insider", "Microsoft Compatibility Appraiser"]).Where(t => !t.StartsWith("MTU (") && !t.StartsWith("Green Ethernet")).ToList();
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Theory]
    [InlineData("Restored 12 settings.", "تمت استعادة 12 من الإعدادات.")]
    [InlineData("On, as recommended", "مفعّل، كما هو موصى به")]
    [InlineData("Conflicts with 'Game Mode'. Set that back to its default first.", "يتعارض مع 'وضع اللعبة'. أعده إلى قيمته الافتراضية أولاً.")]
    [InlineData("Game Mode: Set to On.", "وضع اللعبة: ضُبط على مفعّل.")]
    [InlineData("Launcher.exe", "Launcher.exe")]
    [InlineData("  Undo", "  تراجع")]
    public void Finished_sentences_are_translated(string english, string arabic) => Assert.Equal(arabic, Bare(Lang.T(english)));

    [Fact]
    public void Numbers_and_names_keep_their_order()
    {
        Assert.Equal("\u200E3.9 GHz\u200E", Lang.T("3.9 GHz"));
        Assert.Contains("\u200E7-11 ms\u200E", Lang.T("Range 7-11 ms, 0 lost"));
        Assert.Contains("\u200EC:\\Program Files (x86)\\Game\u200E", Lang.T("Searching C:\\Program Files (x86)\\Game..."));
        Assert.Equal(Lang.T("Undo"), Lang.T(Lang.T("Undo")));
    }

    [Fact]
    public void English_stays_untouched()
    {
        Lang.Use("en"); Assert.Equal("Restored 12 settings.", Lang.T("Restored 12 settings.")); Lang.Use("ar");
    }
}
