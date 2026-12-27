using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Apex.Core.Native;

public sealed record PowerScheme(Guid Id, string Name);

public static class Power
{
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, uint value);
    [DllImport("powrprof.dll")] static extern uint PowerEnumerate(nint root, nint scheme, nint sub, uint access, uint index, out Guid buffer, ref uint size);
    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] static extern uint PowerReadFriendlyName(nint root, in Guid scheme, nint sub, nint setting, byte[]? buffer, ref uint size);
    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] static extern uint PowerWriteFriendlyName(nint root, in Guid scheme, nint sub, nint setting, string name, uint size);
    [DllImport("powrprof.dll")] static extern uint PowerDuplicateScheme(nint root, in Guid source, ref nint dest);
    [DllImport("powrprof.dll")] static extern uint PowerDeleteScheme(nint root, in Guid scheme);
    [DllImport("kernel32.dll")] static extern nint LocalFree(nint p);

    [DllImport("powrprof.dll")] static extern byte GetPwrCapabilities(byte[] capabilities);
    /// <summary>Whether the firmware supports hibernation, and whether the hibernation file exists (SystemS4 and HiberFilePresent).</summary>
    public static (bool Supported, bool On) Hibernation() { var c = new byte[128]; return GetPwrCapabilities(c) == 0 ? (false, false) : (c[6] != 0, c[8] != 0); }

    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public const string ApexPrefix = "APEX ";

    static void Check(uint rc) { if (rc != 0) throw new Win32Exception((int)rc); }

    public static Guid ActiveScheme()
    {
        Check(PowerGetActiveScheme(0, out var p));
        try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
    }

    public static void Activate(Guid scheme) => Check(PowerSetActiveScheme(0, scheme));
    public static bool TryRead(Guid scheme, Guid sub, Guid setting, out uint value) => PowerReadACValueIndex(0, scheme, sub, setting, out value) == 0;

    public static void Write(Guid scheme, Guid sub, Guid setting, uint value)
    {
        Check(PowerWriteACValueIndex(0, scheme, sub, setting, value));
        // Re-activating the current plan is how Windows picks up edited values.
        if (ActiveScheme() == scheme) Activate(scheme);
    }

    public static List<PowerScheme> Schemes()
    {
        var list = new List<PowerScheme>();
        for (uint i = 0; ; i++)
        {
            uint size = 16;
            if (PowerEnumerate(0, 0, 0, 16, i, out var g, ref size) != 0) break;
            uint n = 0;
            PowerReadFriendlyName(0, g, 0, 0, null, ref n);
            var buf = new byte[n];
            var name = n > 0 && PowerReadFriendlyName(0, g, 0, 0, buf, ref n) == 0 ? Encoding.Unicode.GetString(buf).TrimEnd('\0') : g.ToString();
            list.Add(new(g, name));
        }
        return list;
    }

    /// <summary>Clones an installed plan so tuning never edits the user's own plans.</summary>
    public static Guid Duplicate(Guid source, string name)
    {
        nint p = 0;
        Check(PowerDuplicateScheme(0, source, ref p));
        Guid id;
        try { id = Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
        Check(PowerWriteFriendlyName(0, id, 0, 0, name, (uint)(name.Length + 1) * 2));
        return id;
    }

    /// <summary>Deletes only plans APEX created, and never the active one.</summary>
    public static void DeleteApexScheme(Guid id)
    {
        var s = Schemes().FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Plan not found.");
        if (!s.Name.StartsWith(ApexPrefix, StringComparison.Ordinal)) throw new UnauthorizedAccessException("APEX only deletes power plans it created.");
        if (ActiveScheme() == id) throw new InvalidOperationException("Switch to another plan first.");
        Check(PowerDeleteScheme(0, id));
    }
}

public static class Win32
{
    [StructLayout(LayoutKind.Sequential)] struct AnimationInfo { public uint Size; public int MinAnimate; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint action, uint param, ref int value, uint flags);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint action, uint param, nint value, uint flags);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint action, uint param, ref AnimationInfo value, uint flags);
    const uint GetClient = 0x1042, SetClient = 0x1043, GetAnim = 0x48, SetAnim = 0x49, Persist = 3;

    public static bool GetClientAnimation() { var v = 0; if (!SystemParametersInfoW(GetClient, 0, ref v, 0)) throw new Win32Exception(); return v != 0; }
    public static bool GetWindowAnimation() { var a = new AnimationInfo { Size = 8 }; if (!SystemParametersInfoW(GetAnim, 8, ref a, 0)) throw new Win32Exception(); return a.MinAnimate != 0; }
    public static void SetAnimations(bool client, bool window)
    {
        if (!SystemParametersInfoW(SetClient, 0, client ? 1 : 0, Persist)) throw new Win32Exception();
        var a = new AnimationInfo { Size = 8, MinAnimate = window ? 1 : 0 };
        if (!SystemParametersInfoW(SetAnim, 8, ref a, Persist)) throw new Win32Exception();
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint action, uint param, [In, Out] int[] value, uint flags);

    /// <summary>Settings SystemParametersInfo reads as one number and writes through its second argument.</summary>
    public static int GetNumber(uint get) { var v = 0; if (!SystemParametersInfoW(get, 0, ref v, 0)) throw new Win32Exception(); return v; }
    public static void SetNumber(uint set, int value) { if (!SystemParametersInfoW(set, (uint)value, (nint)0, Persist)) throw new Win32Exception(); }

    /// <summary>Two thresholds and the acceleration switch ("Enhance pointer precision").</summary>
    public static int[] GetMouse() { var v = new int[3]; if (!SystemParametersInfoW(0x03, 0, v, 0)) throw new Win32Exception(); return v; }
    public static void SetMouse(int[] v) { if (!SystemParametersInfoW(0x04, 0, v, Persist)) throw new Win32Exception(); }

    /// <summary>The keyboard shortcut (flag 4 in all three structures) that switches on Sticky, Filter or Toggle Keys.</summary>
    public enum KeyAid : uint { Filter = 0x32, Toggle = 0x34, Sticky = 0x3A }
    const int HotkeyActive = 4;
    static int[] ReadAid(KeyAid a)
    {
        var v = new int[a == KeyAid.Filter ? 6 : 2]; v[0] = v.Length * 4;
        if (!SystemParametersInfoW((uint)a, (uint)v[0], v, 0)) throw new Win32Exception();
        return v;
    }
    public static bool GetAidShortcut(KeyAid a) => (ReadAid(a)[1] & HotkeyActive) != 0;
    public static void SetAidShortcut(KeyAid a, bool on)
    {
        var v = ReadAid(a); v[1] = on ? v[1] | HotkeyActive : v[1] & ~HotkeyActive;
        if (!SystemParametersInfoW((uint)a + 1, (uint)v[0], v, Persist)) throw new Win32Exception();
    }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    public static int ForegroundPid() { GetWindowThreadProcessId(GetForegroundWindow(), out var pid); return (int)pid; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatus
    {
        public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);
    public static MemoryStatus Memory() { var m = new MemoryStatus { Length = 64 }; if (!GlobalMemoryStatusEx(ref m)) throw new Win32Exception(); return m; }

    // Processes
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(SafeProcessHandle p, int cls, ref PowerThrottling info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessDefaultCpuSets(SafeProcessHandle p, uint[]? ids, uint count);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessDefaultCpuSets(SafeProcessHandle p, uint[]? ids, uint count, out uint needed);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessAffinityMask(SafeProcessHandle p, nuint mask);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessAffinityMask(SafeProcessHandle p, out nuint mask, out nuint system);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetPriorityClass(SafeProcessHandle p, uint cls);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint GetPriorityClass(SafeProcessHandle p);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(SafeProcessHandle p, uint flags, StringBuilder name, ref uint size);
    [StructLayout(LayoutKind.Sequential)] struct PowerThrottling { public uint Version, Control, State; }

    const uint QueryLimited = 0x1000, SetInfo = 0x200, SetLimited = 0x2000;

    static SafeProcessHandle Open(int pid, uint access)
    {
        var h = OpenProcess(access, false, pid);
        return h.IsInvalid ? throw new Win32Exception() : h;
    }

    public static string? ImagePath(int pid)
    {
        using var h = OpenProcess(QueryLimited, false, pid);
        if (h.IsInvalid) return null;
        var sb = new StringBuilder(1024); uint n = 1024;
        return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null;
    }

    /// <summary>null returns the process to Windows' own heuristics.</summary>
    public static void SetEfficiency(int pid, bool? eco)
    {
        using var h = Open(pid, SetInfo);
        var t = new PowerThrottling { Version = 1, Control = eco is null ? 0u : 1u, State = eco == true ? 1u : 0u };
        if (!SetProcessInformation(h, 4, ref t, 12)) throw new Win32Exception();
    }

    public static uint[] GetCpuSets(int pid)
    {
        using var h = Open(pid, QueryLimited);
        GetProcessDefaultCpuSets(h, null, 0, out var n);
        if (n == 0) return [];
        var ids = new uint[n];
        return GetProcessDefaultCpuSets(h, ids, n, out _) ? ids : throw new Win32Exception();
    }

    public static void SetCpuSets(int pid, uint[] ids)
    {
        using var h = Open(pid, SetLimited);
        if (!SetProcessDefaultCpuSets(h, ids.Length == 0 ? null : ids, (uint)ids.Length)) throw new Win32Exception();
    }

    public static ulong GetAffinity(int pid) { using var h = Open(pid, QueryLimited); return GetProcessAffinityMask(h, out var m, out _) ? m : throw new Win32Exception(); }
    public static void SetAffinity(int pid, ulong mask) { using var h = Open(pid, SetInfo | QueryLimited); if (!SetProcessAffinityMask(h, (nuint)mask)) throw new Win32Exception(); }
    public static uint GetPriority(int pid) { using var h = Open(pid, QueryLimited); return GetPriorityClass(h) is var c and not 0 ? c : throw new Win32Exception(); }

    public const uint Idle = 0x40, BelowNormal = 0x4000, Normal = 0x20, AboveNormal = 0x8000, High = 0x80;
    /// <summary>Real-time priority is refused outright: it can starve input and driver threads.</summary>
    public static void SetPriority(int pid, uint cls)
    {
        if (cls is not (Idle or BelowNormal or Normal or AboveNormal or High)) throw new ArgumentException("Priority class not allowed.");
        using var h = Open(pid, SetInfo);
        if (!SetPriorityClass(h, cls)) throw new Win32Exception();
    }

    // Standby list
    [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int cls, ref int info, int length);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TokenPrivilege { public int Count; public long Luid; public int Attributes; }
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(nint token, bool disableAll, ref TokenPrivilege p, int size, nint prev, nint ret);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();

    /// <summary>Empties the standby list. Needs elevation (SeProfileSingleProcessPrivilege).</summary>
    public static void PurgeStandby(bool lowPriorityOnly)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x28, out var token)) throw new Win32Exception();
        try
        {
            if (!LookupPrivilegeValueW(null, "SeProfileSingleProcessPrivilege", out var luid)) throw new Win32Exception();
            var p = new TokenPrivilege { Count = 1, Luid = luid, Attributes = 2 };
            if (!AdjustTokenPrivileges(token, false, ref p, 0, 0, 0) || Marshal.GetLastWin32Error() != 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { CloseHandle(token); }
        var cmd = lowPriorityOnly ? 5 : 4; // MemoryPurgeLowPriorityStandbyList / MemoryPurgeStandbyList
        var rc = NtSetSystemInformation(80, ref cmd, 4);
        if (rc != 0) throw new InvalidOperationException($"Windows refused to clear the standby list (0x{rc:X8}).");
    }
}
