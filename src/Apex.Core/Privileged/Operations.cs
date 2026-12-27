using System.Diagnostics;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Network;
using Apex.Core.Tweaks;

namespace Apex.Core.Privileged;

public sealed record Request(int Id, string Op, JsonElement Args);
public sealed record Response(int Id, bool Ok, JsonElement? Result, string? Error);

public sealed record TweakArgs(string Id, string? Option, SortedDictionary<string, string?>? State);
public sealed record GpuArgs(GpuSettings Settings, int ConfirmSeconds);
public sealed record FanArgs(string Mode, int Speed, FanPoint[]? Curve);
public sealed record FrameArgs(int Pid, int Seconds);
public sealed record DriverArgs(string? Exe, uint Id, uint Value);
public sealed record QosArgs(string Exe, int KbitPerSecond, int Dscp);
public sealed record SmartReading(int Disk, int? Temperature, int? WearPercent, long? PowerOnHours, long? ReadErrors, long? WriteErrors);
public sealed record FrameData(double[] FrameMs, double[] GpuBusyMs);

/// <summary>
/// Every action the elevated process can take. Requests name an operation from this list and carry typed
/// arguments that are validated here again; there is no way to pass a command line, script or registry path.
/// </summary>
public sealed class PrivilegedOperations : IDisposable
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    public const string PresentMonHash = "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
    public const string PresentMonFile = "PresentMon-2.6.1-x64.exe";

    readonly Lazy<Dictionary<string, TweakDefinition>> _tweaks = new(() => Catalog.Build(HardwareDetector.Detect()).ToDictionary(t => t.Id));
    readonly Lazy<Nvml?> _nvml = new(Nvml.Open);
    readonly Lazy<GpuCaps?> _caps;
    readonly Lazy<ExtraSensors> _sensors = new(() => new ExtraSensors(false, true));
    readonly Lock _gate = new();
    readonly System.Threading.Timer _watchdog;
    GpuSettings? _confirmed, _pending;
    DateTime _deadline;
    FanArgs _fan = new("auto", 0, null);
    int _lastFan = -1;
    bool _touched, _fanTouched;

    public PrivilegedOperations()
    {
        _caps = new(() => _nvml.Value?.Caps());
        _watchdog = new(_ => Watch(), null, 1000, 1000);
    }

    public object? Execute(string op, JsonElement args)
    {
        T Arg<T>() => args.Deserialize<T>(Json) ?? throw new ArgumentException("Missing arguments.");
        switch (op)
        {
            case "ping": return Environment.ProcessId;
            case "tweak.capture": return Tweak(Arg<TweakArgs>().Id).Operation.Capture();
            case "tweak.apply": { var a = Arg<TweakArgs>(); Tweak(a.Id).Operation.Apply(a.Option ?? throw new ArgumentException("No option.")); return null; }
            case "tweak.restore": { var a = Arg<TweakArgs>(); var o = Tweak(a.Id).Operation; o.ValidateState(a.State!); o.Restore(a.State!); return null; }
            case "gpu.apply": ApplyGpu(Arg<GpuArgs>()); return null;
            case "gpu.confirm": lock (_gate) { if (_pending is null) throw new InvalidOperationException("The countdown already ended and the settings were reverted."); _confirmed = _pending; _pending = null; } return null;
            case "gpu.revert": Revert("requested"); return null;
            case "gpu.reset": ResetGpu(); return null;
            case "gpu.fan": SetFan(Arg<FanArgs>()); return null;
            case "drs.set": { var a = Arg<DriverArgs>(); using var p = new NvidiaProfiles(); p.Set(a.Exe, a.Id, a.Value); return null; }
            case "mem.purge": Win32.PurgeStandby(args.GetProperty("low").GetBoolean()); return null;
            case "frames": { var a = Arg<FrameArgs>(); return CaptureFrames(a.Pid, a.Seconds); }
            case "net.flows": return TcpFlows.Read();
            case "qos.set": SetQos(Arg<QosArgs>()); return null;
            case "qos.clear": Cmd.PowerShell("Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object Name -like 'APEX-*' | Remove-NetQosPolicy -Confirm:$false", 60000); return null;
            case "sensors": return _sensors.Value.Read();
            case "smart": return Smart();
            case "trim": return Trim(args.GetProperty("drive").GetString()!);
            case "restorepoint": RestorePoint(args.GetProperty("name").GetString()!); return null;
            default: throw new NotSupportedException($"Unknown operation '{op}'.");
        }
    }

    TweakDefinition Tweak(string id) => _tweaks.Value.GetValueOrDefault(id) ?? throw new ArgumentException("Unknown tweak.");

    // ---- GPU -------------------------------------------------------------------------------------

    (Nvml, GpuCaps) Gpu() => (_nvml.Value ?? throw new NotSupportedException("GPU tuning needs an NVIDIA card and driver."), _caps.Value!);

    void ApplyGpu(GpuArgs a)
    {
        var (n, c) = Gpu();
        if (a.Settings.Validate(c) is { } bad) throw new ArgumentException(bad);
        lock (_gate)
        {
            _touched = true;
            // First change of this session: remember what was there, which may come from another tool.
            if (_confirmed is null) { var now = n.Current(c); _confirmed = now.Validate(c) is null ? now : Stock(c); }
            try { n.Apply(a.Settings, c); }
            catch { n.Apply(_confirmed ?? Stock(c), c); throw; }
            _pending = a.Settings;
            _deadline = DateTime.UtcNow.AddSeconds(Math.Clamp(a.ConfirmSeconds, 5, 600));
        }
    }

    static GpuSettings Stock(GpuCaps c) => new() { PowerWatts = c.DefaultPowerWatts, TempLimit = c.TempLimit is null ? null : c.DefaultTempLimit };

    void Revert(string why)
    {
        lock (_gate)
        {
            if (_pending is null) return;
            var (n, c) = Gpu();
            Log.Write("GPU settings reverted: " + why);
            _pending = null;
            n.Apply(_confirmed ?? Stock(c), c);
        }
    }

    void ResetGpu()
    {
        var (n, c) = Gpu();
        lock (_gate) { _pending = _confirmed = null; n.Apply(Stock(c), c); _fan = new("auto", 0, null); if (c.Fan is not null) n.AutoFan(); _fanTouched = false; }
    }

    void SetFan(FanArgs a)
    {
        var (n, c) = Gpu();
        var r = c.Fan ?? throw new NotSupportedException(c.Reasons["fan"]);
        if (a.Mode == "manual" && (a.Speed < Math.Max(r.Min, 30) || a.Speed > r.Max)) throw new ArgumentException($"Fan speed must be {Math.Max(r.Min, 30)}-{r.Max}%.");
        if (a.Mode == "curve" && (a.Curve is null ? "No curve." : FanCurve.Validate(a.Curve, r)) is { } bad) throw new ArgumentException(bad);
        lock (_gate)
        {
            _fan = a; _lastFan = -1;
            if (a.Mode == "auto") { n.AutoFan(); _fanTouched = false; }
            else if (a.Mode is "manual" or "curve") { _fanTouched = true; DriveFan(n); }
            else throw new ArgumentException("Unknown fan mode.");
        }
    }

    void DriveFan(Nvml n)
    {
        var t = n.Read().Temp ?? 100;
        // Whatever the user chose, the card gets full airflow when hot.
        var want = t >= 86 ? 100 : _fan.Mode == "manual" ? _fan.Speed : FanCurve.At(_fan.Curve!, t);
        if (_lastFan >= 0 && want < _lastFan && _lastFan - want < 4) return; // avoid hunting on the way down
        if (want == _lastFan) return;
        n.SetFan(want);
        _lastFan = want;
    }

    /// <summary>Lives in the broker so a frozen or crashed UI cannot leave unconfirmed clocks or a fixed fan behind.</summary>
    void Watch()
    {
        if (!_touched && !_fanTouched) return;
        try
        {
            if (_pending is not null && DateTime.UtcNow > _deadline) Revert("not confirmed in time");
            lock (_gate)
            {
                if (_nvml.Value is not { } n) return;
                if (_fanTouched && _fan.Mode != "auto") DriveFan(n);
                if (_touched && n.Read().Temp >= 92) { Log.Write("GPU at 92 °C: resetting tuning"); ResetGpu(); _touched = false; }
            }
        }
        catch (Exception e) { Log.Error("gpu watchdog", e); }
    }

    // ---- Frames ----------------------------------------------------------------------------------

    FrameData CaptureFrames(int pid, int seconds)
    {
        if (seconds is < 3 or > 300) throw new ArgumentException("Capture length must be 3-300 seconds.");
        using (Process.GetProcessById(pid)) { }
        var exe = Path.Combine(AppContext.BaseDirectory, PresentMonFile);
        // Hold the file open without write sharing between the check and the start, so it cannot be swapped.
        using var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(f)) != PresentMonHash) throw new InvalidDataException("PresentMon does not match the version shipped with APEX.");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var x in new[] { "--process_id", pid.ToString(), "--output_stdout", "--no_console_stats", "--v2_metrics", "--timed", seconds.ToString(), "--terminate_after_timed", "--terminate_on_proc_exit", "--session_name", "APEX", "--stop_existing_session" }) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit((seconds + 20) * 1000)) { p.Kill(true); throw new TimeoutException("PresentMon did not finish."); }
        var data = Bench.PresentMonCsv.Parse(o.Result);
        if (data.FrameMs.Length == 0 && p.ExitCode != 0) throw new InvalidOperationException("PresentMon: " + e.Result.Replace("\0", "").Trim());
        return data;
    }

    // ---- Network, storage, system -----------------------------------------------------------------

    static void SetQos(QosArgs a)
    {
        if (!Regex.IsMatch(a.Exe, @"^[\w\-. ()]{1,120}\.exe$", RegexOptions.IgnoreCase)) throw new ArgumentException("Not a valid executable name.");
        if (a.KbitPerSecond is not 0 and (< 64 or > 10_000_000) || a.Dscp is < -1 or > 63) throw new ArgumentException("Bandwidth or DSCP value out of range.");
        if (a.KbitPerSecond == 0 && a.Dscp < 0) throw new ArgumentException("Nothing to set.");
        // ActiveStore: the policy disappears at the next restart, so a forgotten limit cannot linger.
        Cmd.PowerShell("""
            $n = 'APEX-' + $env:APEX_EXE
            Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object Name -eq $n | Remove-NetQosPolicy -Confirm:$false
            $p = @{ Name = $n; AppPathNameMatchCondition = $env:APEX_EXE; PolicyStore = 'ActiveStore' }
            if ([int]$env:APEX_KBIT -gt 0) { $p.ThrottleRateActionBitsPerSecond = [uint64]$env:APEX_KBIT * 1000 }
            if ([int]$env:APEX_DSCP -ge 0) { $p.DSCPAction = [int]$env:APEX_DSCP }
            New-NetQosPolicy @p | Out-Null
            """, 60000, ("APEX_EXE", a.Exe), ("APEX_KBIT", a.KbitPerSecond.ToString()), ("APEX_DSCP", a.Dscp.ToString()));
    }

    static List<SmartReading> Smart()
    {
        static long? L(object? v) => v is null ? null : Convert.ToInt64(v);
        // Windows does not enumerate the counters directly; they are only reachable through each physical disk, as administrator.
        return HardwareDetector.Query("SELECT * FROM MSFT_PhysicalDisk", d =>
        {
            var disk = int.TryParse(HardwareDetector.S(d, "DeviceId"), out var n) ? n : -1;
            using var related = ((ManagementObject)d).GetRelated("MSFT_StorageReliabilityCounter");
            foreach (var m in related) using (m)
                return new SmartReading(disk, L(m["Temperature"]) is > 0 and var t ? (int)t : null, (int?)L(m["Wear"]), L(m["PowerOnHours"]), L(m["ReadErrorsUncorrected"]), L(m["WriteErrorsUncorrected"]));
            return null;
        }, @"root\Microsoft\Windows\Storage").OfType<SmartReading>().ToList();
    }

    static string Trim(string drive)
    {
        if (!Regex.IsMatch(drive, "^[A-Za-z]$")) throw new ArgumentException("Not a drive letter.");
        var disk = HardwareDetector.Detect().Disks.FirstOrDefault(d => d.Letters.Contains(char.ToUpperInvariant(drive[0]) + ":")) ?? throw new ArgumentException("Drive not found.");
        if (disk.Media != "SSD") throw new InvalidOperationException("TRIM only applies to SSDs.");
        // /L is retrim only. APEX has no code path that defragments.
        return Cmd.Run("defrag.exe", 600000, drive + ":", "/L");
    }

    static void RestorePoint(string name)
    {
        using var c = new ManagementClass(@"root\default", "SystemRestore", null);
        using var p = c.GetMethodParameters("CreateRestorePoint");
        p["Description"] = new string(name.Where(ch => !char.IsControl(ch)).Take(60).ToArray());
        p["RestorePointType"] = 12; p["EventType"] = 100; // MODIFY_SETTINGS, BEGIN_SYSTEM_CHANGE
        using var r = c.InvokeMethod("CreateRestorePoint", p, null);
        var code = Convert.ToUInt32(r["ReturnValue"]);
        if (code != 0) throw new InvalidOperationException(code == 1058 ? "System Restore is turned off on this PC." : $"Windows did not create a restore point (code {code}).");
    }

    public void Dispose()
    {
        _watchdog.Dispose();
        try { Revert("APEX closed before confirming"); if (_fanTouched) _nvml.Value?.AutoFan(); }
        catch (Exception e) { Log.Error("gpu shutdown", e); }
        if (_nvml.IsValueCreated) _nvml.Value?.Dispose();
        if (_sensors.IsValueCreated) _sensors.Value.Dispose();
    }
}
