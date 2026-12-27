using System.ComponentModel;
using System.Runtime.InteropServices;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;

namespace Apex.Core.Gaming;

public sealed record ProcessRow(int Pid, string Name, double Cpu, long WorkingSet, long Private, long IoBytesPerSecond, int Threads, int Session, long Created);

/// <summary>Lists every process with one kernel call instead of opening each one, so it is cheap enough to run every two seconds.</summary>
public sealed class ProcessSampler
{
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, nint buf, int size, out int need);
    readonly Dictionary<(int, long), (long Cpu, long Io)> _last = [];
    long _tick;
    int _size = 1 << 20;

    public List<ProcessRow> Sample()
    {
        nint buf;
        while (true)
        {
            buf = Marshal.AllocHGlobal(_size);
            var rc = NtQuerySystemInformation(5, buf, _size, out var need);
            if (rc == 0) break;
            Marshal.FreeHGlobal(buf);
            if (rc != unchecked((int)0xC0000004)) throw new InvalidOperationException($"Process list failed (0x{rc:X8}).");
            _size = need + 262144;
        }
        try
        {
            var now = Environment.TickCount64; var dt = Math.Max(1, now - _tick); var first = _tick == 0; _tick = now;
            var rows = new List<ProcessRow>(400); var seen = new HashSet<(int, long)>();
            for (var p = buf; ;)
            {
                // SYSTEM_PROCESS_INFORMATION, x64 layout
                var pid = (int)Marshal.ReadInt64(p, 80);
                if (pid != 0)
                {
                    var created = Marshal.ReadInt64(p, 32); var cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    var io = Marshal.ReadInt64(p, 232) + Marshal.ReadInt64(p, 240) + Marshal.ReadInt64(p, 248);
                    var key = (pid, created); seen.Add(key);
                    var had = _last.TryGetValue(key, out var old);
                    var len = Marshal.ReadInt16(p, 56); var str = Marshal.ReadIntPtr(p, 64);
                    var name = str == 0 ? "System" : Marshal.PtrToStringUni(str, len / 2);
                    rows.Add(new(pid, name, first || !had ? 0 : Math.Clamp((cpu - old.Cpu) / 100.0 / dt / Environment.ProcessorCount, 0, 100), Marshal.ReadInt64(p, 144), Marshal.ReadInt64(p, 200),
                        first || !had ? 0 : (io - old.Io) * 1000 / dt, Marshal.ReadInt32(p, 4), Marshal.ReadInt32(p, 100), created));
                    _last[key] = (cpu, io);
                }
                var next = Marshal.ReadInt32(p);
                if (next == 0) break;
                p += next;
            }
            foreach (var k in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(k);
            return rows;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}

/// <summary>Saved by number, so only append.</summary>
public enum CoreChoice { Default, PerformanceCores, EfficiencyCores, CacheCores }

/// <summary>A saved rule for an executable. Applied to new instances as they start.</summary>
public sealed record ProcessRule(string Exe, uint? Priority, CoreChoice Cores, bool Efficiency)
{
    public string Summary => string.Join(", ", new[] { Priority is { } p ? ProcessControl.PriorityName(p) : null, Cores switch { CoreChoice.PerformanceCores => "P-cores", CoreChoice.EfficiencyCores => "E-cores", CoreChoice.CacheCores => "large-cache cores", _ => null }, Efficiency ? "Efficiency mode" : null }.OfType<string>().DefaultIfEmpty("No change"));
}

public static class ProcessControl
{
    /// <summary>Never touched automatically. Slowing these can hang the desktop, audio, input or security.</summary>
    public static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "Memory Compression", "Secure System", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "LsaIso.exe", "svchost.exe", "dwm.exe", "explorer.exe",
        "audiodg.exe", "fontdrvhost.exe", "sihost.exe", "ctfmon.exe", "conhost.exe", "MsMpEng.exe", "MpDefenderCoreService.exe", "NisSrv.exe", "SecurityHealthService.exe", "spoolsv.exe", "taskmgr.exe",
        "NVDisplay.Container.exe", "atiesrxx.exe", "atieclxx.exe", "RuntimeBroker.exe", "ShellHost.exe", "StartMenuExperienceHost.exe", "TextInputHost.exe", "Apex.exe", "Apex.Broker.exe", "WUDFHost.exe", "vgc.exe", "vgtray.exe", "EasyAntiCheat.exe", "EasyAntiCheat_EOS.exe", "BEService.exe"
    };

    public static string PriorityName(uint p) => p switch { Win32.Idle => "Idle", Win32.BelowNormal => "Below normal", Win32.Normal => "Normal", Win32.AboveNormal => "Above normal", Win32.High => "High", _ => "Real-time" };

    public static uint[] CpuSets(CpuInfo cpu, CoreChoice c)
    {
        if (!Choices(cpu).Any(x => x.Choice == c)) return [];
        var top = cpu.Sets.Count > 0 ? cpu.Sets.Max(s => s.Efficiency) : 0;
        return c switch
        {
            CoreChoice.PerformanceCores => cpu.Sets.Where(s => s.Efficiency == top).Select(s => s.Id).ToArray(),
            CoreChoice.EfficiencyCores => cpu.Sets.Where(s => s.Efficiency != top).Select(s => s.Id).ToArray(),
            CoreChoice.CacheCores => cpu.Sets.Where(s => s.L3 == cpu.Sets.Max(x => x.L3)).Select(s => s.Id).ToArray(),
            _ => []
        };
    }

    /// <summary>The core groups this processor really has.</summary>
    public static List<(string Label, CoreChoice Choice)> Choices(CpuInfo cpu)
    {
        var l = new List<(string, CoreChoice)> { ("All cores (recommended)", CoreChoice.Default) };
        if (cpu.IsHybrid) l.AddRange([("Performance cores", CoreChoice.PerformanceCores), ("Efficiency cores", CoreChoice.EfficiencyCores)]);
        if (cpu.MixedCache) l.Add(("Cores with the largest cache", CoreChoice.CacheCores));
        return l;
    }

    public static void Apply(int pid, ProcessRule r, CpuInfo cpu)
    {
        if (r.Priority is { } p) Win32.SetPriority(pid, p);
        if (r.Cores != CoreChoice.Default) Win32.SetCpuSets(pid, CpuSets(cpu, r.Cores));
        if (r.Efficiency) Win32.SetEfficiency(pid, true);
    }
}

public sealed record BalancerSettings
{
    public bool Enabled { get; init; }
    public int SystemLoad { get; init; } = 75;
    public int ProcessLoad { get; init; } = 12;
    public bool UseEfficiencyMode { get; init; } = true;
}

/// <summary>
/// Reduces contention the way Process Lasso does: when the CPU is busy, a background process that hogs it is
/// lowered one priority step, and gets its old settings back once it calms down. It never raises anything,
/// never touches the foreground app or protected processes, and never terminates or suspends.
/// </summary>
public sealed class Balancer(BalancerSettings settings)
{
    sealed class Entry { public uint Priority; public int Calm; public long Created; public string Name = ""; public int Hot; public bool Restrained; }
    readonly Dictionary<int, Entry> _e = [];
    public BalancerSettings Settings { get; set; } = settings;
    public event Action<string>? Activity;
    public IReadOnlyList<string> Restrained { get { lock (_e) return _e.Values.Where(x => x.Restrained).Select(x => x.Name).ToList(); } }

    /// <summary>Pure decision step, separate from the system calls so it can be tested.</summary>
    public static bool ShouldRestrain(ProcessRow p, double total, int foreground, BalancerSettings s, ISet<string> exempt) =>
        total >= s.SystemLoad && p.Cpu >= s.ProcessLoad && p.Pid != foreground && p.Session != 0 && !ProcessControl.Protected.Contains(p.Name) && !exempt.Contains(p.Name);

    public void Step(IReadOnlyList<ProcessRow> rows, double totalCpu, int foreground, ISet<string> exempt)
    {
        lock (_e)
        {
            var fgName = rows.FirstOrDefault(r => r.Pid == foreground)?.Name;
            var live = rows.ToDictionary(r => r.Pid);
            foreach (var pid in _e.Keys.Where(k => !live.TryGetValue(k, out var r) || r.Created != _e[k].Created).ToList()) _e.Remove(pid);
            if (Settings.Enabled)
                foreach (var r in rows.Where(r => r.Name != fgName && ShouldRestrain(r, totalCpu, foreground, Settings, exempt)))
                {
                    if (!_e.TryGetValue(r.Pid, out var e)) _e[r.Pid] = e = new() { Name = r.Name, Created = r.Created };
                    e.Calm = 0;
                    // Two samples in a row, so a brief spike is ignored.
                    if (!e.Restrained && ++e.Hot >= 2) Restrain(r, e);
                }
            foreach (var (pid, e) in _e.ToList())
            {
                var r = live[pid];
                var calm = !Settings.Enabled || pid == foreground || r.Name == fgName || r.Cpu < Settings.ProcessLoad / 3.0 || totalCpu < Settings.SystemLoad - 15;
                if (!calm) { e.Calm = 0; continue; }
                if (!e.Restrained) { _e.Remove(pid); continue; }
                if (++e.Calm >= 3 || pid == foreground || !Settings.Enabled) Release(pid, e);
            }
        }
    }

    void Restrain(ProcessRow r, Entry e)
    {
        try
        {
            e.Priority = Win32.GetPriority(r.Pid);
            if (e.Priority is not (Win32.Normal or Win32.AboveNormal or Win32.High)) { _e.Remove(r.Pid); return; }
            Win32.SetPriority(r.Pid, Win32.BelowNormal);
            if (Settings.UseEfficiencyMode) Win32.SetEfficiency(r.Pid, true);
            e.Restrained = true;
            Activity?.Invoke($"Lowered {r.Name} ({r.Cpu:0}% CPU in the background)");
        }
        catch (Win32Exception) { _e.Remove(r.Pid); } // elevated or protected process: leave it alone
    }

    void Release(int pid, Entry e)
    {
        _e.Remove(pid);
        try { Win32.SetPriority(pid, e.Priority); if (Settings.UseEfficiencyMode) Win32.SetEfficiency(pid, null); Activity?.Invoke($"Restored {e.Name}"); }
        catch (Win32Exception) { }
    }

    public void ReleaseAll() { lock (_e) foreach (var (pid, e) in _e.Where(x => x.Value.Restrained).ToList()) Release(pid, e); }
}

/// <summary>Flags steady growth of private memory. Growth alone is not proof of a leak, so the UI words it that way.</summary>
public sealed class LeakDetector
{
    readonly Dictionary<(int, long), (string Name, List<(double Min, double Mb)> P)> _h = [];
    DateTime _last;

    public void Add(IReadOnlyList<ProcessRow> rows, DateTime now)
    {
        if (now - _last < TimeSpan.FromSeconds(30)) return;
        _last = now;
        var live = new HashSet<(int, long)>();
        foreach (var r in rows.Where(r => r.Private > 100 << 20))
        {
            live.Add((r.Pid, r.Created));
            if (!_h.TryGetValue((r.Pid, r.Created), out var e)) _h[(r.Pid, r.Created)] = e = (r.Name, []);
            e.P.Add((now.Ticks / (double)TimeSpan.TicksPerMinute, r.Private / 1048576.0));
            if (e.P.Count > 120) e.P.RemoveAt(0);
        }
        foreach (var k in _h.Keys.Where(k => !live.Contains(k)).ToList()) _h.Remove(k);
    }

    /// <summary>At least 10 minutes of data, a good linear fit, and more than 5 MB per minute.</summary>
    public List<(string Name, int Pid, double MbPerMinute)> Suspects() => _h.Where(x => x.Value.P.Count >= 20)
        .Select(x => (x.Value.Name, x.Key.Item1, Fit: Fit(x.Value.P))).Where(x => x.Fit.R2 > .9 && x.Fit.Slope > 5).Select(x => (x.Name, x.Item2, x.Fit.Slope)).ToList();

    public static (double Slope, double R2) Fit(IReadOnlyList<(double X, double Y)> p)
    {
        double mx = p.Average(a => a.X), my = p.Average(a => a.Y), sxy = p.Sum(a => (a.X - mx) * (a.Y - my)), sxx = p.Sum(a => (a.X - mx) * (a.X - mx)), syy = p.Sum(a => (a.Y - my) * (a.Y - my));
        return sxx == 0 || syy == 0 ? (0, 0) : (sxy / sxx, sxy * sxy / sxx / syy);
    }
}
