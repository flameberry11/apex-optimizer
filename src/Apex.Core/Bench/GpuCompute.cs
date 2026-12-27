using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Apex.Core.Bench;

/// <summary>
/// Direct3D 11 compute workload for benchmarking and stability testing. The result is deterministic, so any
/// difference between two runs on the same GPU is a real calculation error caused by unstable clocks.
/// </summary>
public sealed unsafe class GpuCompute : IDisposable
{
    const int Threads = 256 * 1024, Iterations = 4096;
    const string Hlsl = """
        RWStructuredBuffer<uint> o : register(u0);
        [numthreads(256,1,1)] void main(uint3 id : SV_DispatchThreadID)
        {
            float4 a = float4(id.x & 1023, id.x >> 10, 3, 5) * 0.001 + 0.1, b = a.wzyx + 0.3;
            uint h = id.x * 2654435761u;
            [loop] for (uint i = 0; i < 4096; i++) { a = mad(a, b, 0.123); b = mad(b, a, -0.077); a = frac(a); b = frac(b); h = (h ^ asuint(a.x)) * 16777619u; }
            o[id.x] = h ^ asuint(b.y);
        }
        """;

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int type, nint sw, uint flags, nint levels, uint n, uint sdk, out nint device, out int level, out nint ctx);
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid iid, out nint factory);

    /// <summary>The card Windows would give a game. The default adapter is the integrated chip on many laptops. 0 = let Direct3D choose.</summary>
    static nint FastAdapter()
    {
        if (CreateDXGIFactory1(new("c1b6694f-ff09-44a9-b03c-77900a0a1d17"), out var f) < 0) return 0; // IDXGIFactory6
        try { nint a; var iid = new Guid("29038f61-3839-4626-91fd-086879011a05"); return ((delegate* unmanaged<nint, uint, int, Guid*, nint*, int>)Vt(f)[29])(f, 0, 2, &iid, &a) >= 0 ? a : 0; }
        finally { Release(ref f); }
    }

    [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] src, nint size, nint name, nint defs, nint inc, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint f1, uint f2, out nint code, out nint err);

    [StructLayout(LayoutKind.Sequential)] struct BufferDesc { public uint Bytes, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] struct UavDesc { public uint Format, Dimension, First, Count, Flags; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public nint Data; public uint Row, Depth; }
    [StructLayout(LayoutKind.Sequential)] struct QueryDesc { public int Query; public uint Misc; }

    nint _dev, _ctx, _cs, _buf, _uav, _staging, _query;
    static void** Vt(nint o) => *(void***)o;
    static void Check(int hr, string what)
    {
        if (hr >= 0) return;
        throw new GpuFailure(unchecked((uint)hr) is 0x887A0005 or 0x887A0006 or 0x887A0007 or 0x887A0020 ? "The graphics driver reset during the test." : $"{what} failed (0x{hr:X8}).");
    }

    public GpuCompute()
    {
        try
        {
            var card = FastAdapter(); int level;
            try { Check(D3D11CreateDevice(card, card == 0 ? 1 : 0, 0, 0, 0, 0, 7, out _dev, out level, out _ctx), "Create device"); } finally { Release(ref card); }
            if (level < 0xb000) throw new GpuFailure("The GPU needs DirectX feature level 11.0 for this test.");
            var src = Encoding.ASCII.GetBytes(Hlsl);
            Check(D3DCompile(src, src.Length, 0, 0, 0, "main", "cs_5_0", 1 << 15, 0, out var code, out var err), "Compile shader");
            if (err != 0) Release(ref err);
            nint x;
            var ptr = ((delegate* unmanaged<nint, nint>)Vt(code)[3])(code); var len = ((delegate* unmanaged<nint, nint>)Vt(code)[4])(code);
            Check(((delegate* unmanaged<nint, nint, nint, nint, nint*, int>)Vt(_dev)[18])(_dev, ptr, len, 0, &x), "Create shader"); _cs = x;
            Release(ref code);
            var bd = new BufferDesc { Bytes = Threads * 4, Usage = 0, Bind = 0x80, Misc = 0x40, Stride = 4 };
            Check(((delegate* unmanaged<nint, BufferDesc*, nint, nint*, int>)Vt(_dev)[3])(_dev, &bd, 0, &x), "Create buffer"); _buf = x;
            bd = new BufferDesc { Bytes = Threads * 4, Usage = 3, Cpu = 0x20000, Misc = 0x40, Stride = 4 };
            Check(((delegate* unmanaged<nint, BufferDesc*, nint, nint*, int>)Vt(_dev)[3])(_dev, &bd, 0, &x), "Create read-back buffer"); _staging = x;
            var ud = new UavDesc { Format = 0, Dimension = 1, Count = Threads };
            Check(((delegate* unmanaged<nint, nint, UavDesc*, nint*, int>)Vt(_dev)[8])(_dev, _buf, &ud, &x), "Create view"); _uav = x;
            var qd = new QueryDesc { Query = 0 };
            Check(((delegate* unmanaged<nint, QueryDesc*, nint*, int>)Vt(_dev)[24])(_dev, &qd, &x), "Create query"); _query = x;
            ((delegate* unmanaged<nint, nint, nint, uint, void>)Vt(_ctx)[69])(_ctx, _cs, 0, 0);
            var u = _uav; uint keep = uint.MaxValue;
            ((delegate* unmanaged<nint, uint, uint, nint*, uint*, void>)Vt(_ctx)[68])(_ctx, 0, 1, &u, &keep);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>One dispatch, waited to completion. Kept short so Windows' GPU timeout and the desktop stay unaffected.</summary>
    void Dispatch()
    {
        ((delegate* unmanaged<nint, uint, uint, uint, void>)Vt(_ctx)[41])(_ctx, Threads / 256, 1, 1);
        ((delegate* unmanaged<nint, nint, void>)Vt(_ctx)[28])(_ctx, _query);
        var done = 0; int hr;
        while ((hr = ((delegate* unmanaged<nint, nint, void*, uint, uint, int>)Vt(_ctx)[29])(_ctx, _query, &done, 4, 0)) == 1) Thread.Yield();
        Check(hr, "GPU work");
        Check(((delegate* unmanaged<nint, int>)Vt(_dev)[38])(_dev), "GPU"); // GetDeviceRemovedReason
    }

    public double Measure(TimeSpan time)
    {
        var sw = Stopwatch.StartNew(); long n = 0;
        while (sw.Elapsed < time) { Dispatch(); n++; }
        return n * (double)Threads * Iterations / 1e9 / sw.Elapsed.TotalSeconds;
    }

    ulong Checksum()
    {
        ((delegate* unmanaged<nint, nint, nint, void>)Vt(_ctx)[47])(_ctx, _staging, _buf);
        Mapped m;
        Check(((delegate* unmanaged<nint, nint, uint, int, uint, Mapped*, int>)Vt(_ctx)[14])(_ctx, _staging, 0, 1, 0, &m), "Read results");
        var h = 14695981039346656037UL;
        foreach (var v in new ReadOnlySpan<uint>((void*)m.Data, Threads)) h = (h ^ v) * 1099511628211UL;
        ((delegate* unmanaged<nint, nint, uint, void>)Vt(_ctx)[15])(_ctx, _staging, 0);
        return h;
    }

    public ulong Reference() { Dispatch(); return Checksum(); }

    /// <summary>Runs until time is up or an error appears. Take the reference at stock clocks when testing an overclock.</summary>
    public StressResult Stress(TimeSpan time, ulong reference, Func<int?>? temperature = null, IProgress<double>? progress = null, CancellationToken ct = default, int maxTemp = 88)
    {
        var sw = Stopwatch.StartNew(); long n = 0; var peak = 0;
        try
        {
            while (sw.Elapsed < time && !ct.IsCancellationRequested)
            {
                for (var i = 0; i < 20; i++) Dispatch();
                n += 20;
                if (Checksum() != reference) return new(false, $"Calculation error after {sw.Elapsed.TotalSeconds:0} s. These clocks are not stable.", sw.Elapsed, n, peak);
                if (temperature?.Invoke() is { } t) { peak = Math.Max(peak, t); if (t >= maxTemp) return new(false, $"Stopped at {t} °C to protect the card.", sw.Elapsed, n, peak); }
                progress?.Report(sw.Elapsed / time);
            }
        }
        catch (GpuFailure e) { return new(false, e.Message + " These clocks are not stable.", sw.Elapsed, n, peak); }
        return ct.IsCancellationRequested ? new(false, "Cancelled.", sw.Elapsed, n, peak) : new(true, $"No errors in {n:N0} passes.", sw.Elapsed, n, peak);
    }

    static void Release(ref nint o) { if (o != 0) ((delegate* unmanaged<nint, uint>)Vt(o)[2])(o); o = 0; }
    public void Dispose() { Release(ref _query); Release(ref _uav); Release(ref _staging); Release(ref _buf); Release(ref _cs); Release(ref _ctx); Release(ref _dev); }
}

public sealed class GpuFailure(string message) : Exception(message);
public sealed record StressResult(bool Passed, string Message, TimeSpan Duration, long Passes, int PeakTemp);
