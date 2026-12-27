using System.Runtime.InteropServices;
using System.Text;

namespace Apex.Core.Hardware;

public sealed record GpuRange(int Min, int Max);

/// <summary>What the driver reports it can do. A null range means the control is unavailable and Reasons says why.</summary>
public sealed record GpuCaps
{
    public string Name { get; init; } = "";
    public string Vendor { get; init; } = "";
    public GpuRange? CoreOffset { get; init; }
    public GpuRange? MemoryOffset { get; init; }
    public GpuRange? PowerWatts { get; init; }
    public int DefaultPowerWatts { get; init; }
    public GpuRange? TempLimit { get; init; }
    public int DefaultTempLimit { get; init; }
    public GpuRange? Fan { get; init; }
    public int FanCount { get; init; }
    public GpuRange? ClockCap { get; init; }
    public bool? ResizableBar { get; init; }
    public Dictionary<string, string> Reasons { get; init; } = [];
}

public sealed record GpuSample
{
    public double Load { get; init; }
    public double? MemoryLoad { get; init; }
    public int? CoreMhz { get; init; }
    public int? MemoryMhz { get; init; }
    public int? Temp { get; init; }
    public double? Watts { get; init; }
    public double? LimitWatts { get; init; }
    public int? FanPercent { get; init; }
    public int? PState { get; init; }
    public double VramUsed { get; init; }
    public double VramTotal { get; init; }
    public string? Pcie { get; init; }
    public string? Limiter { get; init; }
    public bool ThermalLimited { get; init; }
}

/// <summary>Zero offsets, default power and a null cap describe stock behaviour.</summary>
public sealed record GpuSettings
{
    public int CoreOffset { get; init; }
    public int MemoryOffset { get; init; }
    public int? PowerWatts { get; init; }
    public int? TempLimit { get; init; }
    /// <summary>Upper bound on the core clock. With a positive offset this lowers voltage at that clock.</summary>
    public int? ClockCap { get; init; }

    /// <summary>APEX's own ceiling, narrower than the driver's.</summary>
    public const int MaxCore = 300, MinCore = -500, MaxMemory = 2000, MinMemory = -1000;

    public string? Validate(GpuCaps c)
    {
        static string? Check(int v, GpuRange? r, int lo, int hi, string n) =>
            r is null ? $"{n} control is not available." : v < Math.Max(r.Min, lo) || v > Math.Min(r.Max, hi) ? $"{n} must be between {Math.Max(r.Min, lo)} and {Math.Min(r.Max, hi)}." : null;
        return (CoreOffset != 0 ? Check(CoreOffset, c.CoreOffset, MinCore, MaxCore, "Core offset") : null)
            ?? (MemoryOffset != 0 ? Check(MemoryOffset, c.MemoryOffset, MinMemory, MaxMemory, "Memory offset") : null)
            ?? (PowerWatts is { } p ? Check(p, c.PowerWatts, 0, int.MaxValue, "Power limit") : null)
            ?? (TempLimit is { } t ? Check(t, c.TempLimit, 0, 100, "Temperature limit") : null)
            ?? (ClockCap is { } k ? Check(k, c.ClockCap, 210, int.MaxValue, "Clock cap") : null);
    }
}

public sealed record FanPoint(int Temp, int Speed);

public static class FanCurve
{
    public static readonly FanPoint[] Default = [new(40, 30), new(55, 45), new(65, 60), new(75, 80), new(83, 100)];

    /// <summary>A curve must rise with temperature and reach a safe speed before the card gets hot.</summary>
    public static string? Validate(IReadOnlyList<FanPoint> c, GpuRange range)
    {
        if (c.Count is < 2 or > 10) return "Use 2 to 10 points.";
        if (c.Any(p => p.Temp is < 0 or > 100 || p.Speed < range.Min || p.Speed > range.Max)) return $"Speeds must be {range.Min}-{range.Max}% and temperatures 0-100 °C.";
        for (var i = 1; i < c.Count; i++)
            if (c[i].Temp <= c[i - 1].Temp || c[i].Speed < c[i - 1].Speed) return "Each point needs a higher temperature and at least the same speed as the one before.";
        return At(c, 85) < 70 ? "The curve must reach at least 70% by 85 °C." : null;
    }

    public static int At(IReadOnlyList<FanPoint> c, double t)
    {
        if (t <= c[0].Temp) return c[0].Speed;
        for (var i = 1; i < c.Count; i++)
            if (t <= c[i].Temp) return (int)Math.Round(c[i - 1].Speed + (t - c[i - 1].Temp) / (c[i].Temp - c[i - 1].Temp) * (c[i].Speed - c[i - 1].Speed));
        return c[^1].Speed;
    }
}

/// <summary>NVIDIA Management Library, using only functions in the public nvml.h.</summary>
public sealed class Nvml : IDisposable
{
    const string L = "nvml.dll";
    [StructLayout(LayoutKind.Sequential)] struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)] struct ClockOffset { public uint Version; public int Type, PState, Mhz, Min, Max; }

    [DllImport(L)] static extern int nvmlInit_v2();
    [DllImport(L)] static extern int nvmlShutdown();
    [DllImport(L)] static extern nint nvmlErrorString(int r);
    [DllImport(L)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint d);
    [DllImport(L)] static extern int nvmlDeviceGetName(nint d, byte[] s, uint n);
    [DllImport(L)] static extern int nvmlDeviceGetUtilizationRates(nint d, out Utilization u);
    [DllImport(L)] static extern int nvmlDeviceGetMemoryInfo(nint d, out Mem m);
    [DllImport(L)] static extern int nvmlDeviceGetBAR1MemoryInfo(nint d, out Mem m);
    [DllImport(L)] static extern int nvmlDeviceGetClockInfo(nint d, int type, out uint mhz);
    [DllImport(L)] static extern int nvmlDeviceGetMaxClockInfo(nint d, int type, out uint mhz);
    [DllImport(L)] static extern int nvmlDeviceGetTemperature(nint d, int sensor, out uint t);
    [DllImport(L)] static extern int nvmlDeviceGetTemperatureThreshold(nint d, int type, out uint t);
    [DllImport(L)] static extern int nvmlDeviceSetTemperatureThreshold(nint d, int type, ref int t);
    [DllImport(L)] static extern int nvmlDeviceGetPowerUsage(nint d, out uint mw);
    [DllImport(L)] static extern int nvmlDeviceGetEnforcedPowerLimit(nint d, out uint mw);
    [DllImport(L)] static extern int nvmlDeviceGetPowerManagementDefaultLimit(nint d, out uint mw);
    [DllImport(L)] static extern int nvmlDeviceGetPowerManagementLimitConstraints(nint d, out uint min, out uint max);
    [DllImport(L)] static extern int nvmlDeviceSetPowerManagementLimit(nint d, uint mw);
    [DllImport(L)] static extern int nvmlDeviceGetNumFans(nint d, out uint n);
    [DllImport(L)] static extern int nvmlDeviceGetMinMaxFanSpeed(nint d, out uint min, out uint max);
    [DllImport(L)] static extern int nvmlDeviceGetFanSpeed_v2(nint d, uint fan, out uint pct);
    [DllImport(L)] static extern int nvmlDeviceSetFanSpeed_v2(nint d, uint fan, uint pct);
    [DllImport(L)] static extern int nvmlDeviceSetDefaultFanSpeed_v2(nint d, uint fan);
    [DllImport(L)] static extern int nvmlDeviceGetPerformanceState(nint d, out int p);
    [DllImport(L)] static extern int nvmlDeviceGetCurrPcieLinkGeneration(nint d, out uint g);
    [DllImport(L)] static extern int nvmlDeviceGetCurrPcieLinkWidth(nint d, out uint w);
    [DllImport(L)] static extern int nvmlDeviceGetMaxPcieLinkGeneration(nint d, out uint g);
    [DllImport(L)] static extern int nvmlDeviceGetMaxPcieLinkWidth(nint d, out uint w);
    [DllImport(L)] static extern int nvmlDeviceGetCurrentClocksEventReasons(nint d, out ulong r);
    [DllImport(L)] static extern int nvmlDeviceGetClockOffsets(nint d, ref ClockOffset o);
    [DllImport(L)] static extern int nvmlDeviceSetClockOffsets(nint d, ref ClockOffset o);
    [DllImport(L)] static extern int nvmlDeviceSetGpuLockedClocks(nint d, uint min, uint max);
    [DllImport(L)] static extern int nvmlDeviceResetGpuLockedClocks(nint d);

    const int Graphics = 0, Memory = 2, AcousticMin = 4, AcousticCurrent = 5, AcousticMax = 6;
    readonly nint _d;
    readonly uint _fans;
    readonly object _gate = new();

    Nvml(nint d) { _d = d; Try(() => nvmlDeviceGetNumFans(d, out _fansOut), out _); _fans = _fansOut; }
    uint _fansOut;

    /// <summary>Null when no NVIDIA driver or device is present.</summary>
    public static Nvml? Open()
    {
        try
        {
            if (nvmlInit_v2() != 0) return null;
            return nvmlDeviceGetHandleByIndex_v2(0, out var d) == 0 ? new Nvml(d) : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    static string Text(int rc) => Marshal.PtrToStringAnsi(nvmlErrorString(rc)) ?? $"error {rc}";
    static void Check(int rc, string what) { if (rc != 0) throw new InvalidOperationException($"{what}: {Text(rc)}."); }

    /// <summary>Older drivers lack newer entry points, which counts as "not supported" rather than a crash.</summary>
    static bool Try(Func<int> f, out string reason)
    {
        try { var rc = f(); reason = rc == 0 ? "" : $"The driver reports: {Text(rc)}."; return rc == 0; }
        catch (EntryPointNotFoundException) { reason = "This driver version does not provide the function. Update the NVIDIA driver."; return false; }
    }

    static ClockOffset Offset(int type) => new() { Version = 24 | 1 << 24, Type = type, PState = 0 };

    public GpuCaps Caps()
    {
        var why = new Dictionary<string, string>();
        var name = new byte[96]; nvmlDeviceGetName(_d, name, 96);
        GpuRange? Range(string key, bool ok, string reason, Func<GpuRange> r) { if (ok) return r(); why[key] = reason; return null; }
        var c = Offset(Graphics); var m = Offset(Memory);
        uint pMin = 0, pMax = 0, pDef = 0, tMin = 0, tMax = 0, tCur = 0, fMin = 0, fMax = 0, clk = 0;
        var core = Range("core", Try(() => nvmlDeviceGetClockOffsets(_d, ref c), out var r1), r1, () => new(c.Min, c.Max));
        var mem = Range("memory", Try(() => nvmlDeviceGetClockOffsets(_d, ref m), out var r2), r2, () => new(m.Min, m.Max));
        var pow = Range("power", Try(() => nvmlDeviceGetPowerManagementLimitConstraints(_d, out pMin, out pMax), out var r3), r3, () => new((int)pMin / 1000, (int)pMax / 1000));
        Try(() => nvmlDeviceGetPowerManagementDefaultLimit(_d, out pDef), out _);
        var ok = Try(() => nvmlDeviceGetTemperatureThreshold(_d, AcousticMin, out tMin), out var r4) && Try(() => nvmlDeviceGetTemperatureThreshold(_d, AcousticMax, out tMax), out r4) && Try(() => nvmlDeviceGetTemperatureThreshold(_d, AcousticCurrent, out tCur), out r4);
        var temp = Range("temp", ok, r4, () => new((int)tMin, (int)tMax));
        var fan = Range("fan", _fans > 0 && Try(() => nvmlDeviceGetMinMaxFanSpeed(_d, out fMin, out fMax), out _), "The driver does not report controllable fans.", () => new((int)fMin, (int)fMax));
        var cap = Range("cap", Try(() => nvmlDeviceGetMaxClockInfo(_d, Graphics, out clk), out var r5), r5, () => new(210, (int)clk));
        why["curve"] = "NVIDIA has no public API for editing individual voltage/frequency points. Use a clock cap with a positive core offset instead: the card then runs that clock at a lower voltage.";
        why["voltage"] = "NVIDIA has no public API for direct voltage control.";
        why["vramtemp"] = "This card's memory temperature is not available through public NVIDIA APIs.";
        bool? rebar = Try(() => nvmlDeviceGetBAR1MemoryInfo(_d, out _bar), out _) ? _bar.Total > 512UL << 20 : null;
        return new()
        {
            Name = Encoding.ASCII.GetString(name).TrimEnd('\0'), Vendor = "NVIDIA", CoreOffset = core, MemoryOffset = mem, PowerWatts = pow, DefaultPowerWatts = (int)pDef / 1000,
            TempLimit = temp, DefaultTempLimit = (int)tCur, Fan = fan, FanCount = (int)_fans, ClockCap = cap, ResizableBar = rebar, Reasons = why
        };
    }
    Mem _bar;

    public GpuSample Read()
    {
        uint a = 0; uint b = 0; Utilization u = default; Mem m = default; var ps = 0; ulong reasons = 0;
        int? Int(Func<int> f, Func<int> v) { lock (_gate) return Try(f, out _) ? v() : null; }
        Try(() => nvmlDeviceGetUtilizationRates(_d, out u), out _);
        Try(() => nvmlDeviceGetMemoryInfo(_d, out m), out _);
        Try(() => nvmlDeviceGetCurrentClocksEventReasons(_d, out reasons), out _);
        string? pcie = null;
        if (Try(() => nvmlDeviceGetCurrPcieLinkGeneration(_d, out a), out _) && Try(() => nvmlDeviceGetCurrPcieLinkWidth(_d, out b), out _))
        {
            uint mg = 0, mw = 0;
            Try(() => nvmlDeviceGetMaxPcieLinkGeneration(_d, out mg), out _); Try(() => nvmlDeviceGetMaxPcieLinkWidth(_d, out mw), out _);
            pcie = $"Gen {a} x{b} (max Gen {mg} x{mw})";
        }
        return new()
        {
            Load = u.Gpu, MemoryLoad = u.Memory, VramUsed = m.Used, VramTotal = m.Total, Pcie = pcie,
            CoreMhz = Int(() => nvmlDeviceGetClockInfo(_d, Graphics, out a), () => (int)a), MemoryMhz = Int(() => nvmlDeviceGetClockInfo(_d, Memory, out a), () => (int)a),
            Temp = Int(() => nvmlDeviceGetTemperature(_d, 0, out a), () => (int)a), Watts = Int(() => nvmlDeviceGetPowerUsage(_d, out a), () => (int)a) / 1000.0,
            LimitWatts = Int(() => nvmlDeviceGetEnforcedPowerLimit(_d, out a), () => (int)a) / 1000.0, FanPercent = _fans == 0 ? null : Int(() => nvmlDeviceGetFanSpeed_v2(_d, 0, out a), () => (int)a),
            PState = Int(() => nvmlDeviceGetPerformanceState(_d, out ps), () => ps), Limiter = Describe(reasons), ThermalLimited = (reasons & 0x60) != 0
        };
    }

    static string Describe(ulong r) => (r & 0x40) != 0 ? "Thermal (hardware)" : (r & 0x20) != 0 ? "Thermal" : (r & 0x80) != 0 ? "Power brake" : (r & 8) != 0 ? "Hardware slowdown" : (r & 4) != 0 ? "Power limit" : (r & 2) != 0 ? "Clock setting" : (r & 1) != 0 ? "Idle" : "None";

    public GpuSettings Current(GpuCaps caps)
    {
        var c = Offset(Graphics); var m = Offset(Memory); uint p = 0, t = 0;
        Try(() => nvmlDeviceGetClockOffsets(_d, ref c), out _); Try(() => nvmlDeviceGetClockOffsets(_d, ref m), out _);
        Try(() => nvmlDeviceGetEnforcedPowerLimit(_d, out p), out _);
        Try(() => nvmlDeviceGetTemperatureThreshold(_d, AcousticCurrent, out t), out _);
        return new() { CoreOffset = c.Mhz, MemoryOffset = m.Mhz, PowerWatts = caps.PowerWatts is null ? null : (int)p / 1000, TempLimit = caps.TempLimit is null ? null : (int)t };
    }

    /// <summary>Applies every field. Needs elevation. Throws on the first refusal; the caller then resets.</summary>
    public void Apply(GpuSettings s, GpuCaps caps)
    {
        if (s.Validate(caps) is { } bad) throw new ArgumentException(bad);
        lock (_gate)
        {
            if (caps.PowerWatts is not null) Check(nvmlDeviceSetPowerManagementLimit(_d, (uint)(s.PowerWatts ?? caps.DefaultPowerWatts) * 1000), "Power limit");
            if (caps.TempLimit is not null && s.TempLimit is { } t) Check(nvmlDeviceSetTemperatureThreshold(_d, AcousticCurrent, ref t), "Temperature limit");
            if (caps.CoreOffset is not null) { var o = Offset(Graphics); o.Mhz = s.CoreOffset; Check(nvmlDeviceSetClockOffsets(_d, ref o), "Core offset"); }
            if (caps.MemoryOffset is not null) { var o = Offset(Memory); o.Mhz = s.MemoryOffset; Check(nvmlDeviceSetClockOffsets(_d, ref o), "Memory offset"); }
            if (s.ClockCap is { } k) Check(nvmlDeviceSetGpuLockedClocks(_d, 210, (uint)k), "Clock cap");
            else Try(() => nvmlDeviceResetGpuLockedClocks(_d), out _);
        }
    }

    public void SetFan(int percent) { lock (_gate) for (uint f = 0; f < _fans; f++) Check(nvmlDeviceSetFanSpeed_v2(_d, f, (uint)percent), "Fan speed"); }
    public void AutoFan() { lock (_gate) for (uint f = 0; f < _fans; f++) Check(nvmlDeviceSetDefaultFanSpeed_v2(_d, f), "Automatic fan"); }
    public void Dispose() => nvmlShutdown();
}
