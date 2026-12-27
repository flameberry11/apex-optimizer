using System.Diagnostics;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Tweaks;
using Microsoft.Win32;

namespace Apex.Tests;

/// <summary>Real writes, confined to a registry key and a power plan these tests create and delete.</summary>
[Trait("Kind", "Live")]
public sealed class RoundTripLiveTests : IDisposable
{
    const string Key = @"Software\APEX-Optimizer-Test";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "apex-rt-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task Registry_tweak_applies_and_restores_present_and_absent_values()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue("a", 7);
        var op = new RegistryOperation
        {
            Items = [new(RegistryHive.CurrentUser, Key, "a"), new(RegistryHive.CurrentUser, Key, "b"), new(RegistryHive.CurrentUser, Key, "m", RegistryValueKind.MultiString)],
            Options = [new("x", "X"), new("y", "Y")], Values = new() { ["x"] = [unchecked((int)0x80000002), 1, new[] { "p", "q" }], ["y"] = [null, null, null] }
        };
        var d = new TweakDefinition { Id = "t", Name = "t", Category = "T", Description = "d", ExpectedImpact = "i", Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, DocUrl = "https://x", Operation = op, DefaultKey = "y", RecommendedKey = "x" };
        var e = new TweakEngine(new Store(Path.Combine(_dir, "t.db")), new HardwareInfo(), [d], new LocalHost(), new LocalHost());
        Assert.True((await e.ApplyAsync([("t", "x")]))[0].Success);
        using (var k = Registry.CurrentUser.OpenSubKey(Key)!) { Assert.Equal(unchecked((int)0x80000002), k.GetValue("a")); Assert.Equal(["p", "q"], (string[])k.GetValue("m")!); }
        Assert.True((await e.ApplyAsync([("t", "y")]))[0].Success);
        using (var k = Registry.CurrentUser.OpenSubKey(Key)!) Assert.Empty(k.GetValueNames());
        Assert.True((await e.RollbackAsync("t")).Success);
        using (var k = Registry.CurrentUser.OpenSubKey(Key)!) { Assert.Equal(7, k.GetValue("a")); Assert.Equal(["a"], k.GetValueNames()); }
    }

    [Fact]
    public void Power_plan_can_be_cloned_tuned_and_deleted_without_touching_the_active_one()
    {
        var active = Power.ActiveScheme(); var id = Power.Duplicate(active, Power.ApexPrefix + "test " + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            Guid cpu = new("54533251-82be-4824-96c1-47b60b740d00"), max = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
            Assert.True(Power.TryRead(active, cpu, max, out var before));
            Power.Write(id, cpu, max, 91);
            Assert.True(Power.TryRead(id, cpu, max, out var v)); Assert.Equal(91u, v);
            Assert.True(Power.TryRead(active, cpu, max, out var after)); Assert.Equal(before, after);
            Assert.Throws<UnauthorizedAccessException>(() => Power.DeleteApexScheme(Power.Schemes().First(s => !s.Name.StartsWith(Power.ApexPrefix)).Id));
        }
        finally { Power.DeleteApexScheme(id); }
        Assert.Equal(active, Power.ActiveScheme());
        Assert.DoesNotContain(Power.Schemes(), s => s.Id == id);
    }

    [Fact]
    public void Broker_refuses_a_caller_that_is_not_Apex()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory); while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src"))) root = root.Parent;
        var exe = Directory.EnumerateFiles(Path.Combine(root!.FullName, @"src\Apex.Broker\bin"), "Apex.Broker.dll", SearchOption.AllDirectories).First();
        var host = Environment.ProcessPath!.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase) ? Environment.ProcessPath : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".dotnet\dotnet.exe");
        int Run(string args) { using var p = Process.Start(new ProcessStartInfo(host, $"\"{exe}\" {args}") { CreateNoWindow = true, UseShellExecute = false })!; Assert.True(p.WaitForExit(15000)); return p.ExitCode; }
        Assert.Equal(2, Run("bad-name 1"));
        Assert.Equal(3, Run($"apex-{Guid.NewGuid():N} {Environment.ProcessId}"));
    }
}
