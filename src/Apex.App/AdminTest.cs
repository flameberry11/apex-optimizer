using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Apex.Core.Engine;
using Apex.Core.Privileged;

namespace Apex.App;

/// <summary>
/// Exercises the elevated helper on the real system: one policy value and a +15 MHz core offset, each changed and undone,
/// plus read-only queries. Refuses to start unless both values are at their defaults. Uses its own database.
/// </summary>
static class AdminTest
{
    const string Tweak = "net.do.background"; const int Offset = 15;

    public static async Task<int> Run(string dir)
    {
        var s = App.State; var report = Path.Combine(dir, "admin-test.txt"); var failed = false; File.WriteAllText(report, "");
        void Line(bool ok, string text) { failed |= !ok; File.AppendAllText(report, $"{(ok ? "PASS" : "FAIL")}  {text}\n"); }
        async Task Step(string name, Func<Task<string>> f) { try { Line(true, $"{name}: {await f()}"); } catch (Exception e) { Line(false, $"{name}: {e.Message}"); } }
        static void Need(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }

        s.Store.Set("restorepoint.auto", false); // a restore point is not part of this test
        var d = s.Engine.Find(Tweak)!; var nvml = s.Telemetry.Nvml; var caps = s.Gpu;
        if (s.Engine.Status(d).CurrentKey != d.DefaultKey) { Line(false, $"Not started: {d.Name} is not at its default."); return 1; }
        if (nvml is not null && nvml.Current(caps!) is { } now && (now.CoreOffset != 0 || now.MemoryOffset != 0)) { Line(false, "Not started: the GPU already has an offset."); return 1; }

        try { var pid = await s.Broker.Call<int>("ping"); Line(true, $"Helper started and answered (process {pid})"); }
        catch (Exception e) { Line(false, "Helper: " + e.Message); return 1; }

        try
        {
            await Step("Windows setting changed", async () =>
            {
                var r = (await s.Engine.ApplyAsync([(Tweak, "25")]))[0]; Need(r.Success, r.Message);
                Need(s.Engine.Status(d).CurrentKey == "25", "The new value did not read back."); return $"{d.Name} is now {s.Engine.Status(d).CurrentText}";
            });
        }
        finally
        {
            await Step("Windows setting undone", async () => { var r = await s.Engine.RollbackAsync(Tweak); Need(r.Success, r.Message); Need(s.Engine.Status(d).CurrentKey == d.DefaultKey, "Not at its default."); return s.Engine.Status(d).CurrentText; });
        }

        if (nvml is null || caps?.CoreOffset is null) Line(false, "GPU offset: not supported on this PC");
        else
        {
            var before = nvml.Current(caps);
            try
            {
                await Step("GPU offset applied", async () =>
                {
                    await s.Broker.Call("gpu.apply", new GpuArgs(before with { CoreOffset = Offset }, 8));
                    var on = nvml.Current(caps); Need(on == before with { CoreOffset = Offset }, $"Read back {on}"); return $"driver reports +{on.CoreOffset} MHz, other limits unchanged";
                });
                await Step("Automatic revert without confirmation", async () =>
                {
                    var t = Stopwatch.StartNew(); while (nvml.Current(caps).CoreOffset != 0 && t.Elapsed.TotalSeconds < 15) await Task.Delay(200);
                    Need(nvml.Current(caps) == before, $"Still {nvml.Current(caps)}"); Need(t.Elapsed.TotalSeconds > 4, "Reverted too early."); return $"previous settings back after {t.Elapsed.TotalSeconds:0.0} s";
                });
            }
            finally { if (nvml.Current(caps) != before) await Step("Fallback reset", async () => { await s.Broker.Call("gpu.reset"); return nvml.Current(caps).ToString(); }); }
        }

        await Step("Drive health (read only)", async () => { var r = await s.Broker.Call<List<SmartReading>>("smart") ?? []; Need(r.Count > 0, "No drive reported."); return string.Join("; ", r); });
        await Step("Traffic by app (read only)", async () => { var r = await s.Broker.Call<List<JsonElement>>("net.flows") ?? []; Need(r.Count > 0, "No connection reported."); return $"{r.Count} processes"; });
        await Step("Unknown request refused", async () => { try { await s.Broker.Call("shell"); } catch (InvalidOperationException e) { return e.Message; } throw new InvalidOperationException("The helper accepted it."); });
        Line(s.Store.Journal(openOnly: true).Count == 0, "No change left in the journal");
        return failed ? 1 : 0;
    }
}
