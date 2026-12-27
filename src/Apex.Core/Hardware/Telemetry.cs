using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Apex.Core.Engine;
using Apex.Core.Native;

namespace Apex.Core.Hardware;

/// <summary>Minimal PDH wrapper using English counter names, so it works on every display language.</summary>
public sealed class Pdh : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string? src, nint user, out nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(nint q);
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(nint c, uint fmt, nint type, out Value v);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArrayW(nint c, uint fmt, ref uint size, out uint count, nint buf);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(nint q);
    [StructLayout(LayoutKind.Explicit, Size = 16)] struct Value { [FieldOffset(0)] public int Status; [FieldOffset(8)] public double D; }

    readonly nint _q;
    readonly Dictionary<string, nint> _c = [];
    public Pdh() { if (PdhOpenQueryW(null, 0, out _q) != 0) throw new InvalidOperationException("Performance counters are not available."); }
    public Pdh Add(string key, string path) { if (PdhAddEnglishCounterW(_q, path, 0, out var c) == 0) _c[key] = c; return this; }
    public void Collect() => PdhCollectQueryData(_q);
    public double? Get(string key) => _c.TryGetValue(key, out var c) && PdhGetFormattedCounterValue(c, 0x8200, 0, out var v) == 0 && v.Status is 0 or 1 ? v.D : null;

    public List<(string Name, double Value)> All(string key)
    {
        var list = new List<(string, double)>();
        if (!_c.TryGetValue(key, out var c)) return list;
        uint size = 0;
        PdhGetFormattedCounterArrayW(c, 0x8200, ref size, out _, 0);
        if (size == 0) return list;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(c, 0x8200, ref size, out var n, buf) != 0) return list;
            for (var i = 0; i < n; i++)
            {
                var p = buf + i * 24;
                if (Marshal.ReadInt32(p, 8) is 0 or 1) list.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "", BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16))));
            }
            return list;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
    public void Dispose() => PdhCloseQuery(_q);
}

public sealed record Sample
{
    public DateTime Time { get; init; } = DateTime.Now;
    public double Cpu { get; init; }
    public double[] Cores { get; init; } = [];
    public double? CpuMhz { get; init; }
    /// <summary>Below 100 means firmware is holding clocks down (heat, power or current).</summary>
    public double? CpuLimitPercent { get; init; }
    public double RamUsed { get; init; }
    public double RamTotal { get; init; }
    public double Commit { get; init; }
    public double CommitLimit { get; init; }
    public double Standby { get; init; }
    public double Free { get; init; }
    public double HardFaults { get; init; }
    public GpuSample? Gpu { get; init; }
    public double DiskRead { get; init; }
    public double DiskWrite { get; init; }
    public double DiskActive { get; init; }
    public double DiskLatencyMs { get; init; }
    public double NetDown { get; init; }
    public double NetUp { get; init; }
}

/// <summary>Samples everything available without elevation or extra drivers, once per second.</summary>
public sealed class Telemetry : IDisposable
{
    readonly Pdh _pdh = new Pdh()
        .Add("cpu", @"\Processor Information(_Total)\% Processor Time").Add("cores", @"\Processor Information(*)\% Processor Time")
        .Add("perf", @"\Processor Information(_Total)\% Processor Performance").Add("limit", @"\Processor Information(_Total)\% Performance Limit")
        .Add("sb0", @"\Memory\Standby Cache Normal Priority Bytes").Add("sb1", @"\Memory\Standby Cache Reserve Bytes").Add("sb2", @"\Memory\Standby Cache Core Bytes")
        .Add("free", @"\Memory\Free & Zero Page List Bytes").Add("faults", @"\Memory\Pages Input/sec")
        .Add("dr", @"\PhysicalDisk(_Total)\Disk Read Bytes/sec").Add("dw", @"\PhysicalDisk(_Total)\Disk Write Bytes/sec")
        .Add("idle", @"\PhysicalDisk(*)\% Idle Time").Add("lat", @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer");
    readonly Pdh? _gpuPdh;
    readonly HardwareInfo _hw;
    readonly System.Threading.Timer _timer;
    readonly Queue<Sample> _history = new();
    NetworkInterface? _nic;
    long _rx, _tx, _tick;
    int _busy, _n;

    public const int HistorySeconds = 300;
    public Nvml? Nvml { get; }
    public Sample Latest { get; private set; } = new();
    public event Action<Sample>? Updated;

    /// <param name="vendor">False leaves out vendor libraries, as on a PC without an NVIDIA driver.</param>
    public Telemetry(HardwareInfo hw, bool vendor = true)
    {
        _hw = hw;
        Nvml = vendor ? Hardware.Nvml.Open() : null;
        if (Nvml is null) _gpuPdh = new Pdh().Add("eng", @"\GPU Engine(*)\Utilization Percentage").Add("mem", @"\GPU Adapter Memory(*)\Dedicated Usage");
        _pdh.Collect(); _gpuPdh?.Collect();
        _timer = new(_ => Tick(), null, 1000, 1000);
    }

    public Sample[] History() { lock (_history) return [.. _history]; }

    void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var s = Read();
            Latest = s;
            lock (_history) { _history.Enqueue(s); while (_history.Count > HistorySeconds) _history.Dequeue(); }
            Updated?.Invoke(s);
        }
        catch (Exception e) { if (_n++ % 60 == 0) Log.Error("telemetry", e); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    Sample Read()
    {
        _pdh.Collect();
        var m = Win32.Memory();
        var (down, up) = Net();
        return new()
        {
            Cpu = Clamp(_pdh.Get("cpu")), CpuMhz = _pdh.Get("perf") is { } p && _hw.Cpu.BaseMhz > 0 ? p / 100 * _hw.Cpu.BaseMhz : null, CpuLimitPercent = _pdh.Get("limit"),
            Cores = _pdh.All("cores").Where(c => !c.Name.Contains("_Total")).Select(c => (Key: c.Name.Split(',').Select(int.Parse).ToArray(), c.Value)).OrderBy(c => c.Key[0]).ThenBy(c => c.Key[1]).Select(c => Clamp(c.Value)).ToArray(),
            RamTotal = m.TotalPhys, RamUsed = m.TotalPhys - m.AvailPhys, Commit = m.TotalPageFile - m.AvailPageFile, CommitLimit = m.TotalPageFile,
            Standby = (_pdh.Get("sb0") ?? 0) + (_pdh.Get("sb1") ?? 0) + (_pdh.Get("sb2") ?? 0), Free = _pdh.Get("free") ?? 0, HardFaults = _pdh.Get("faults") ?? 0,
            DiskRead = _pdh.Get("dr") ?? 0, DiskWrite = _pdh.Get("dw") ?? 0, DiskLatencyMs = (_pdh.Get("lat") ?? 0) * 1000,
            DiskActive = _pdh.All("idle").Where(d => d.Name != "_Total").Select(d => Clamp(100 - d.Value)).DefaultIfEmpty().Max(),
            NetDown = down, NetUp = up, Gpu = Nvml?.Read() ?? GenericGpu()
        };
    }

    static double Clamp(double? v) => Math.Clamp(v ?? 0, 0, 100);

    /// <summary>AMD and Intel: Windows' own GPU counters give load and memory use without a vendor SDK.</summary>
    GpuSample? GenericGpu()
    {
        if (_gpuPdh is null || _hw.Gpus.Count == 0) return null;
        _gpuPdh.Collect();
        var main = _hw.MainGpu;
        var basic = new GpuSample { Load = Clamp(Busiest(_gpuPdh.All("eng"))), VramUsed = _gpuPdh.All("mem").Select(x => x.Value).DefaultIfEmpty().Max(), VramTotal = main is { Integrated: false } ? main.Vram : 0 };
        // Vendor sensors cost more to read, so refresh them every other second and give up after repeated failures.
        if (_sensorFailures < 3 && _sensorTick++ % 2 == 0)
            try { _readings = (_sensors ??= new(true, false)).Read(); } catch (Exception e) { _sensorFailures++; _readings = []; Log.Write("GPU sensors: " + e.Message); }
        return Merge(basic, _readings, main?.Name, _hw.Gpus.Count == 1);
    }
    ExtraSensors? _sensors; List<SensorReading> _readings = []; int _sensorTick, _sensorFailures;

    /// <summary>Load of the busiest adapter. Each engine is shared by many processes, and a PC can have two graphics chips.</summary>
    public static double Busiest(IEnumerable<(string Name, double Value)> engines) =>
        engines.Where(e => e.Name.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)).GroupBy(e => e.Name[Math.Max(0, e.Name.IndexOf("luid", StringComparison.OrdinalIgnoreCase))..]).Select(g => g.Sum(e => e.Value)).DefaultIfEmpty().Max();

    /// <summary>Readings of one card. With one graphics chip a differently spelled name is still that chip; with two, showing nothing beats showing the wrong one.</summary>
    public static List<SensorReading> Of(IReadOnlyList<SensorReading> all, string? card, bool only)
    {
        static string Plain(string? n) => System.Text.RegularExpressions.Regex.Replace(n ?? "", @"\((R|TM)\)|\s+", "").ToLowerInvariant();
        var mine = all.Where(r => Plain(r.Hardware) == Plain(card)).ToList();
        return mine.Count > 0 || !only ? mine : all.GroupBy(r => r.Hardware).OrderByDescending(g => g.Count()).FirstOrDefault()?.ToList() ?? [];
    }

    /// <summary>Adds what the vendor's own driver interface reports. A missing sensor stays empty.</summary>
    public static GpuSample Merge(GpuSample s, IReadOnlyList<SensorReading> all, string? card, bool only = false)
    {
        var mine = Of(all, card, only);
        double? Get(string type, params string[] names) => names.Select(n => mine.FirstOrDefault(r => r.Type == type && r.Name.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value).FirstOrDefault(v => v is not null);
        int? I(double? v) => v is { } d ? (int)Math.Round(d) : null;
        return s with
        {
            Temp = I(Get("Temperature", "GPU Core", "GPU Package", "GPU")), CoreMhz = I(Get("Clock", "GPU Core")), MemoryMhz = I(Get("Clock", "GPU Memory")),
            Watts = Get("Power", "GPU Package", "GPU Board", "GPU Core", "GPU Power"), FanPercent = I(Get("Control", "GPU Fan", "GPU Fan 1"))
        };
    }

    /// <summary>Average share of the busiest graphics engine each process used since the previous call.</summary>
    public sealed class GpuUsers : IDisposable
    {
        readonly Pdh _p = new Pdh().Add("eng", @"\GPU Engine(*)\Utilization Percentage");
        public GpuUsers() => _p.Collect();
        public Dictionary<int, double> Read() { _p.Collect(); return ByProcess(_p.All("eng")); }
        public static Dictionary<int, double> ByProcess(IEnumerable<(string Name, double Value)> engines) => engines
            .Select(e => (Part: e.Name.Split('_'), e.Value)).Where(e => e.Part.Length > 2 && e.Part[0] == "pid" && int.TryParse(e.Part[1], out _))
            .GroupBy(e => int.Parse(e.Part[1])).ToDictionary(g => g.Key, g => g.GroupBy(e => string.Join('_', e.Part[2..])).Max(x => x.Sum(e => e.Value)));
        public void Dispose() => _p.Dispose();
    }

    (double, double) Net()
    {
        if (_nic is null || _n++ % 15 == 0)
        {
            var now = HardwareDetector.ActiveInterface();
            if (now?.Id != _nic?.Id) _tick = 0;
            _nic = now;
        }
        if (_nic is null) return (0, 0);
        try
        {
            var s = _nic.GetIPStatistics();
            var t = Environment.TickCount64;
            var dt = (t - _tick) / 1000.0;
            var r = _tick == 0 || dt <= 0 ? (0d, 0d) : (Math.Max(0, (s.BytesReceived - _rx) / dt), Math.Max(0, (s.BytesSent - _tx) / dt));
            (_rx, _tx, _tick) = (s.BytesReceived, s.BytesSent, t);
            return r;
        }
        catch (NetworkInformationException) { _nic = null; return (0, 0); }
    }

    public void Dispose() { _timer.Dispose(); Nvml?.Dispose(); _pdh.Dispose(); _gpuPdh?.Dispose(); _sensors?.Dispose(); }
}

public sealed record SensorReading(string Hardware, string Name, string Type, double Value);

/// <summary>Extra read-only sensors through LibreHardwareMonitor. CPU sensors need elevation and the signed PawnIO driver.</summary>
public sealed class ExtraSensors : IDisposable
{
    readonly LibreHardwareMonitor.Hardware.Computer _c;
    readonly Lock _gate = new();
    public static bool PawnIoInstalled { get { try { return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; } catch (Exception) { return false; } } }

    public ExtraSensors(bool gpu, bool system)
    {
        _c = new() { IsGpuEnabled = gpu, IsCpuEnabled = system, IsMotherboardEnabled = system, IsStorageEnabled = system };
        _c.Open();
    }

    public List<SensorReading> Read()
    {
        lock (_gate)
        {
            var list = new List<SensorReading>();
            foreach (var h in _c.Hardware) Add(h, list);
            return list;
        }
    }

    static void Add(LibreHardwareMonitor.Hardware.IHardware h, List<SensorReading> list)
    {
        h.Update();
        list.AddRange(h.Sensors.Where(s => s.Value is not null && s.SensorType is LibreHardwareMonitor.Hardware.SensorType.Temperature or LibreHardwareMonitor.Hardware.SensorType.Power or LibreHardwareMonitor.Hardware.SensorType.Voltage or LibreHardwareMonitor.Hardware.SensorType.Fan or LibreHardwareMonitor.Hardware.SensorType.Clock or LibreHardwareMonitor.Hardware.SensorType.Control)
            .Where(s => s.Value is > 0).Select(s => new SensorReading(h.Name, s.Name, s.SensorType.ToString(), Math.Round(s.Value!.Value, 2))));
        foreach (var sub in h.SubHardware) Add(sub, list);
    }
    public void Dispose() => _c.Close();
}
