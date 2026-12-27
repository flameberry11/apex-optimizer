using Apex.Core.Appearance;
using Xunit;

namespace Apex.Tests;

public class LookLogicTests
{
    public static TheoryData<string> Ids => new(Look.All.Select(l => l.Id));

    [Theory, MemberData(nameof(Ids))]
    public void Text_is_readable_in(string id)
    {
        var l = Look.Find(id); var c = l.Colours.ToDictionary(x => x.Name, x => x.Hex); c["Accent"] = l.Readable(l.Accent); c["Top"] = l.PanelTop ?? l.Panel;
        void Check(string text, string on, double min) => Assert.True(Look.Contrast(c[text], c[on]) >= min, $"{id}: {text} on {on} is {Look.Contrast(c[text], c[on]):0.00}");
        foreach (var on in new[] { "Bg", "Panel", "Top", "Raised" }) { Check("Fg", on, 7); Check("Dim", on, 4.5); foreach (var s in new[] { "Good", "Warn", "Bad" }) Check(s, on, 4.5); }
        Check("Accent", "Panel", 4.5); Check("Accent", "Top", 4.5); Check("SideFg", "Side", 7); Check("SideDim", "Side", 4.5); Check("SideFg", "NavOn", 7); Check("DangerFg", "DangerBg", 4.5);
        Assert.Equal(l.Accent, l.Readable(l.Accent));
        // Graphs draw these three as separate lines.
        static double Apart(string a, string b) => Math.Sqrt(new[] { 1, 3, 5 }.Sum(i => Math.Pow(Convert.ToInt32(a.Substring(i, 2), 16) - Convert.ToInt32(b.Substring(i, 2), 16), 2)));
        foreach (var (a, b) in new[] { ("Accent", "Good"), ("Accent", "Warn"), ("Good", "Warn") }) Assert.True(Apart(c[a], c[b]) >= 75, $"{id}: {a} and {b} look alike ({Apart(c[a], c[b]):0})");
    }

    [Theory, MemberData(nameof(Ids))]
    public void Any_accent_stays_readable_in(string id)
    {
        var l = Look.Find(id);
        foreach (var a in new[] { "#000000", "#FFFFFF", "#FFFF00", "#0000FF", "#4C9DFF", "#808080" }) { var r = l.Readable(a); Assert.True(Look.Contrast(r, l.Panel) >= 4.5, $"{id} {a} -> {r}"); Assert.True(Look.Contrast(r, Look.TextOn(r)) >= 4.5); var m = l.ReadableInMenu(a); Assert.True(Math.Min(Look.Contrast(m, l.Side), Look.Contrast(m, l.NavOn)) >= 4.5, $"{id} menu {a} -> {m}"); }
    }

    [Fact]
    public void Themes_differ_in_shape_not_only_colour()
    {
        Assert.Equal(Look.All.Length, Look.All.Select(l => l.Id).Distinct().Count()); Assert.Equal(Look.All.Length, Look.All.Select(l => l.Gauge).Distinct().Count()); Assert.Equal(Look.All.Length, Look.All.Select(l => l.Graph).Distinct().Count());
        Assert.Equal("apex", Look.Find("no such theme").Id); Assert.Equal("apex", Look.Find(null).Id);
    }
}