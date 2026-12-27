using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Network;
using Microsoft.Win32.SafeHandles;

namespace Apex.Core.Bench;

public sealed record Metric(string Name, string Unit, bool HigherIsBetter, double[] Trials, double MinEffect);

/// <summary>Self-contained workloads. Each returns raw trials so variability is never hidden behind an average.</summary>
public static class Benchmarks
{
    public static async Task<List<Metric>> Run(BenchmarkKind kind, int trials, IProgress<string>? p, CancellationToken ct) => kind switch
    {
        BenchmarkKind.Cpu => await Task.Run(() => Cpu(trials, p, ct), ct),
        BenchmarkKind.Memory => await Task.Run(() => Memory(trials, p, ct), ct),
        BenchmarkKind.Storage => await Task.Run(() => Storage(Path.GetTempPath(), trials, p, ct), ct),
        BenchmarkKind.Gpu => await Task.Run(() => Gpu(trials, p, ct), ct),
        BenchmarkKind.Latency => await Latency(trials, p, ct),
        BenchmarkKind.Bufferbloat => await Bloat(trials, p, ct),
        BenchmarkKind.Background => await Task.Run(() => Background(trials, p, ct), ct),
        _ => throw new NotSupportedException("Frame benchmarks need a running game; start them from the Benchmarks page.")
    };

    static double[] Trials(int n, IProgress<string>? p, string name, CancellationToken ct, Func<double> f)
    {
        f(); // warm-up: JIT, caches, clocks
        var r = new double[n];
        for (var i = 0; i < n; i++) { ct.ThrowIfCancellationRequested(); p?.Report($"{name}, trial {i + 1} of {n}"); r[i] = f(); }
        return r;
    }

    // ---- CPU: vector floating point plus integer hashing -------------------------------------------

    static double Work(TimeSpan time)
    {
        var a = new Vector<float>(1.0001f); var x = new Vector<float>(.5f); var y = new Vector<float>(.25f);
        var buf = new byte[4096]; var hash = new byte[32]; long units = 0;
        for (var sw = Stopwatch.StartNew(); sw.Elapsed < time; units++)
        {
            for (var i = 0; i < 2000; i++) { x = x * a + y; y = y * a - x * new Vector<float>(.0001f); x = Vector.Min(x, Vector<float>.One); y = Vector.Min(y, Vector<float>.One); }
            buf[0] = (byte)units; SHA256.HashData(buf, hash);
        }
        GC.KeepAlive(x + y);
        return units / time.TotalSeconds;
    }

    static List<Metric> Cpu(int n, IProgress<string>? p, CancellationToken ct)
    {
        var t = TimeSpan.FromSeconds(1.5);
        var single = Trials(n, p, "Single-core", ct, () => Work(t));
        var multi = Trials(n, p, "All cores", ct, () =>
        {
            var r = new double[Environment.ProcessorCount];
            var th = r.Select((_, i) => new Thread(() => r[i] = Work(t))).ToArray();
            foreach (var x in th) x.Start(); foreach (var x in th) x.Join();
            return r.Sum();
        });
        return [new("CPU single-core", "units/s", true, single, 1), new("CPU all cores", "units/s", true, multi, 1)];
    }

    // ---- Memory ------------------------------------------------------------------------------------

    static unsafe List<Metric> Memory(int n, IProgress<string>? p, CancellationToken ct)
    {
        const nuint size = 256u << 20;
        var a = (byte*)NativeMemory.AlignedAlloc(size, 4096); var b = (byte*)NativeMemory.AlignedAlloc(size, 4096);
        try
        {
            NativeMemory.Fill(a, size, 1); NativeMemory.Fill(b, size, 2);
            var copy = Trials(n, p, "Memory copy", ct, () =>
            {
                var sw = Stopwatch.StartNew();
                for (var i = 0; i < 6; i++) NativeMemory.Copy(a, b, size);
                return 6.0 * size / 1e9 / sw.Elapsed.TotalSeconds;
            });
            // Random cycle over cache lines: each load depends on the last, which defeats prefetching.
            var count = (int)(size / 64); var order = Enumerable.Range(0, count).ToArray(); new Random(1).Shuffle(order);
            for (var i = 0; i < count; i++) *(int*)(a + (long)order[i] * 64) = order[(i + 1) % count];
            var lat = Trials(n, p, "Memory latency", ct, () =>
            {
                const int steps = 5_000_000; var at = 0; var sw = Stopwatch.StartNew();
                for (var i = 0; i < steps; i++) at = *(int*)(a + (long)at * 64);
                GC.KeepAlive(at);
                return sw.Elapsed.TotalNanoseconds / steps;
            });
            return [new("Memory copy", "GB/s", true, copy, 2), new("Memory latency", "ns", false, lat, 2)];
        }
        finally { NativeMemory.AlignedFree(a); NativeMemory.AlignedFree(b); }
    }

    // ---- Storage: unbuffered, so the Windows file cache is not measured -----------------------------

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFileW(string n, uint access, uint share, nint sa, uint disp, uint flags, nint t);

    public static unsafe List<Metric> Storage(string folder, int n, IProgress<string>? p, CancellationToken ct)
    {
        const int size = 256 << 20, block = 1 << 20;
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!);
        if (drive.AvailableFreeSpace < 2L << 30) throw new InvalidOperationException($"Drive {drive.Name} needs at least 2 GB free for this test.");
        var path = Path.Combine(folder, $"apex-bench-{Guid.NewGuid():N}.tmp");
        var mem = (byte*)NativeMemory.AlignedAlloc(block, 4096);
        try
        {
            new Random(2).NextBytes(new Span<byte>(mem, block)); // incompressible
            // CREATE_NEW, NO_BUFFERING | WRITE_THROUGH | DELETE_ON_CLOSE: the file vanishes even if APEX dies.
            using var h = CreateFileW(path, 0xC0000000, 0, 0, 1, 0xA4000000, 0);
            if (h.IsInvalid) throw new IOException("Could not create the test file.", Marshal.GetLastWin32Error());
            RandomAccess.SetLength(h, size);
            double Seq(bool write)
            {
                var sw = Stopwatch.StartNew(); var s = new Span<byte>(mem, block);
                for (long o = 0; o < size; o += block) { if (write) RandomAccess.Write(h, s, o); else RandomAccess.Read(h, s, o); }
                return size / 1e6 / sw.Elapsed.TotalSeconds;
            }
            var w = Trials(n, p, "Sequential write", ct, () => Seq(true));
            var r = Trials(n, p, "Sequential read", ct, () => Seq(false));
            var rnd = new Random(3);
            var q = Trials(n, p, "Random 4K read", ct, () =>
            {
                var sw = Stopwatch.StartNew(); var i = 0;
                for (; sw.ElapsedMilliseconds < 1000; i++) RandomAccess.Read(h, new Span<byte>(mem, 4096), rnd.Next(size / 4096) * 4096L);
                return sw.Elapsed.TotalMicroseconds / i;
            });
            var d = drive.Name[..2];
            return [new($"Disk {d} sequential read", "MB/s", true, r, 3), new($"Disk {d} sequential write", "MB/s", true, w, 5), new($"Disk {d} random 4K read latency", "µs", false, q, 3)];
        }
        finally { NativeMemory.AlignedFree(mem); }
    }

    static List<Metric> Gpu(int n, IProgress<string>? p, CancellationToken ct)
    {
        using var g = new GpuCompute();
        return [new("GPU compute", "G iterations/s", true, Trials(n, p, "GPU compute", ct, () => g.Measure(TimeSpan.FromSeconds(2))), 1)];
    }

    // ---- System background load ---------------------------------------------------------------------

    static List<Metric> Background(int n, IProgress<string>? p, CancellationToken ct)
    {
        using var pdh = new Pdh().Add("c", @"\Processor Information(_Total)\% Processor Time");
        var ram = new List<double>(); pdh.Collect();
        var cpu = Trials(n, p, "Background load (leave the PC idle)", ct, () =>
        {
            pdh.Collect(); Thread.Sleep(4000); pdh.Collect();
            var m = Win32.Memory(); ram.Add((m.TotalPhys - m.AvailPhys) / 1048576.0);
            return pdh.Get("c") ?? 0;
        });
        return [new("Background CPU use", "%", false, cpu, 10), new("Memory in use", "MB", false, ram.Skip(1).ToArray(), 2)];
    }

    static async Task<List<Metric>> Latency(int n, IProgress<string>? p, CancellationToken ct)
    {
        List<double> med = [], jit = [], loss = [];
        for (var i = 0; i < n; i++)
        {
            p?.Report($"Network latency, trial {i + 1} of {n}");
            var s = await NetDiagnostics.Measure(IPAddress.Parse("1.1.1.1"), 40, 100, ct);
            ct.ThrowIfCancellationRequested();
            if (s.Lost == s.Sent) throw new InvalidOperationException("No replies: this network may block ping.");
            med.Add(s.Median); jit.Add(s.Jitter); loss.Add(s.LossPercent);
        }
        return [new("Ping", "ms", false, [.. med], 3), new("Jitter", "ms", false, [.. jit], 10), new("Packet loss", "%", false, [.. loss], 10)];
    }

    static async Task<List<Metric>> Bloat(int n, IProgress<string>? p, CancellationToken ct)
    {
        List<double> d = [], u = [], dm = [], um = [];
        for (var i = 0; i < n; i++)
        {
            p?.Report($"Bufferbloat, trial {i + 1} of {n}");
            var r = await NetDiagnostics.Bufferbloat(null, ct, 6);
            d.Add(r.Down.Median); u.Add(r.Up.Median); dm.Add(r.DownMbps); um.Add(r.UpMbps);
        }
        return [new("Ping while downloading", "ms", false, [.. d], 5), new("Ping while uploading", "ms", false, [.. u], 5), new("Download", "Mbit/s", true, [.. dm], 5), new("Upload", "Mbit/s", true, [.. um], 5)];
    }
}
