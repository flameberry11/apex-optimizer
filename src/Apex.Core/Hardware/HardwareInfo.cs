using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Apex.Core.Engine;
using Microsoft.Win32;

namespace Apex.Core.Hardware;

public sealed record CpuInfo(string Name, int Cores, int Threads, int BaseMhz, IReadOnlyList<CpuSet> Sets)
{
    public bool IsHybrid => Sets.Select(s => s.Efficiency).Distinct().Count() > 1;
    public ulong PerformanceMask => Mask(s => s.Efficiency == Sets.Max(x => x.Efficiency));
    public ulong EfficiencyMask => IsHybrid ? Mask(s => s.Efficiency != Sets.Max(x => x.Efficiency)) : 0;
    ulong Mask(Func<CpuSet, bool> f) => Sets.Where(f).Where(s => s.Logical < 64).Aggregate(0UL, (m, s) => m | 1UL << s.Logical);
    public int PCores => Count(true);
    public int ECores => IsHybrid ? Count(false) : 0;
    int Count(bool perf) => Sets.Where(s => s.Efficiency == Sets.Max(x => x.Efficiency) == perf).Select(s => s.Core).Distinct().Count();
    public bool IsAmd => Name.Contains("AMD", StringComparison.OrdinalIgnoreCase);
    /// <summary>Some cores have a larger level 3 cache than others, as on two-chiplet Ryzen X3D processors.</summary>
    public bool MixedCache => Sets.Where(s => s.L3 > 0).Select(s => s.L3).Distinct().Count() > 1;
    /// <summary>AMD's chipset driver parks one chiplet of these processors while a game runs. Switching core parking off, or Game Mode off, defeats it.</summary>
    public bool ParkingManaged => IsAmd && Sets.Where(s => s.L3 > 0).Select(s => s.Llc).Distinct().Count() > 1 && System.Text.RegularExpressions.Regex.IsMatch(Name, @"X3D|Ryzen 9 9\d{3}");
}
public sealed record CpuSet(uint Id, int Logical, int Core, int Efficiency)
{
    /// <summary>First logical processor of the group that shares this last-level cache.</summary>
    public int Llc { get; init; }
    public long L3 { get; init; }
}
public sealed record MemoryModule(string Slot, long Bytes, int RatedMhz, int ConfiguredMhz, string Part, string Maker);
public sealed record DiskInfo(int Number, string Name, string Media, string Bus, long Bytes, string Health, string Letters, bool IsSystem);
public sealed record NicInfo(string Name, string Description, Guid Id, int Index, bool Wireless, bool Up, long BitsPerSecond, string DriverVersion, string PnpId);

/// <summary>Static inventory of this PC. Every field comes from Windows; unknown values stay empty.</summary>
public sealed record HardwareInfo
{
    public int WindowsBuild { get; init; } = Environment.OSVersion.Version.Build;
    public string WindowsName { get; init; } = "";
    public string Board { get; init; } = "";
    public string Bios { get; init; } = "";
    public CpuInfo Cpu { get; init; } = new("Unknown", 1, 1, 0, []);
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = [];
    public IReadOnlyList<MemoryModule> Memory { get; init; } = [];
    public int MemorySlots { get; init; }
    public IReadOnlyList<DiskInfo> Disks { get; init; } = [];
    public IReadOnlyList<NicInfo> Nics { get; init; } = [];
    public bool IsLaptop { get; init; }
    public IReadOnlyList<Native.DisplayInfo> Displays { get; init; } = [];
    public long TotalRam => Memory.Sum(m => m.Bytes);
    public bool HasHdd => Disks.Any(d => d.Media == "HDD");
    /// <summary>Hardware-accelerated GPU scheduling: supported and currently on. Null when Windows cannot say.</summary>
    public (bool Supported, bool Enabled)? Scheduling { get; init; }
    public bool? MemoryIntegrity { get; init; }
    /// <summary>The card games run on: the first discrete one, otherwise the integrated one.</summary>
    public GpuInfo? MainGpu => Gpus.FirstOrDefault(g => !g.Integrated) ?? Gpus.FirstOrDefault();
    public bool HasNvidia => Gpus.Any(g => g.Vendor == "NVIDIA");
}

public static class HardwareDetector
{
    public static HardwareInfo Detect()
    {
        var cpu = Task.Run(() => Safe("cpu", Cpu, new CpuInfo("Unknown", Environment.ProcessorCount, Environment.ProcessorCount, 0, [])));
        var gpu = Task.Run(() => Safe("gpu", Gpus, []));
        var mem = Task.Run(() => Safe("memory", () => Query("SELECT * FROM Win32_PhysicalMemory", m => new MemoryModule(S(m, "DeviceLocator"),
            (long)Convert.ToUInt64(m["Capacity"] ?? 0UL), I(m, "Speed"), I(m, "ConfiguredClockSpeed"), S(m, "PartNumber"), S(m, "Manufacturer"))), []));
        var slots = Task.Run(() => Safe("slots", () => Query("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray", m => I(m, "MemoryDevices")).Sum(), 0));
        var disks = Task.Run(() => Safe("disks", Disks, []));
        var nics = Task.Run(() => Safe("nics", Nics, []));
        var board = Task.Run(() => Safe("board", () => Query("SELECT Manufacturer,Product FROM Win32_BaseBoard", m => $"{S(m, "Manufacturer")} {S(m, "Product")}").FirstOrDefault() ?? "", ""));
        var bios = Task.Run(() => Safe("bios", () => Query("SELECT SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS", m => $"{S(m, "SMBIOSBIOSVersion")} ({Date(m["ReleaseDate"]):yyyy-MM-dd})").FirstOrDefault() ?? "", ""));
        var os = Task.Run(() => Safe("os", () => Query("SELECT Caption FROM Win32_OperatingSystem", m => S(m, "Caption")).FirstOrDefault() ?? "", ""));
        var laptop = Task.Run(() => Safe("battery", () => Query("SELECT DeviceID FROM Win32_Battery", _ => 1).Count > 0, false));
        Task.WaitAll(cpu, gpu, mem, slots, disks, nics, board, bios, os, laptop);
        return new HardwareInfo
        {
            Cpu = cpu.Result, Gpus = gpu.Result, Memory = mem.Result, MemorySlots = slots.Result, Disks = disks.Result,
            Nics = nics.Result, Board = board.Result, Bios = bios.Result, WindowsName = os.Result, IsLaptop = laptop.Result, Displays = Safe("displays", Native.Display.Read, []), Scheduling = Safe("gpu scheduling", GpuFacts.Scheduling, null),
            MemoryIntegrity = Safe<bool?>("memory integrity", () => Query("SELECT SecurityServicesRunning FROM Win32_DeviceGuard", m => (m["SecurityServicesRunning"] as uint[])?.Contains(2u), @"root\Microsoft\Windows\DeviceGuard").FirstOrDefault(), null)
        };
    }

    static T Safe<T>(string what, Func<T> f, T fallback)
    {
        try { return f(); }
        catch (Exception e) { Log.Error("detect " + what, e); return fallback; }
    }

    public static List<T> Query<T>(string wql, Func<ManagementBaseObject, T> map, string scope = @"root\cimv2")
    {
        using var s = new ManagementObjectSearcher(scope, wql);
        using var results = s.Get();
        var list = new List<T>();
        foreach (var o in results) using (o) list.Add(map(o));
        return list;
    }

    public static string S(ManagementBaseObject o, string p) => (o[p]?.ToString() ?? "").Trim();
    public static int I(ManagementBaseObject o, string p) => o[p] is { } v ? Convert.ToInt32(v) : 0;
    static DateTime? Date(object? v)
    {
        try { return v is string s ? ManagementDateTimeConverter.ToDateTime(s) : null; }
        catch (ArgumentException) { return null; }
    }

    static CpuInfo Cpu()
    {
        var c = Query("SELECT Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed FROM Win32_Processor",
            m => (Name: S(m, "Name"), Cores: I(m, "NumberOfCores"), Threads: I(m, "NumberOfLogicalProcessors"), Mhz: I(m, "MaxClockSpeed")));
        return new(c[0].Name.Replace("(R)", "").Replace("(TM)", ""), c.Sum(x => x.Cores), c.Sum(x => x.Threads), c[0].Mhz, CpuSets());
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetLogicalProcessorInformationEx(int relation, byte[]? buffer, ref uint length);

    /// <summary>Level 3 caches of the first processor group: which logical processors share each one, and its size.</summary>
    static List<(ulong Mask, long Bytes)> L3Caches()
    {
        uint len = 0; GetLogicalProcessorInformationEx(2, null, ref len); var b = new byte[len]; var list = new List<(ulong, long)>();
        if (len == 0 || !GetLogicalProcessorInformationEx(2, b, ref len)) return list;
        // Relationship, Size, then CACHE_RELATIONSHIP: Level at 8, CacheSize at 12, first GROUP_AFFINITY at 40 (mask) and 48 (group).
        for (var o = 0; o < len; o += BitConverter.ToInt32(b, o + 4)) if (b[o + 8] == 3 && BitConverter.ToUInt16(b, o + 48) == 0) list.Add((BitConverter.ToUInt64(b, o + 40), BitConverter.ToUInt32(b, o + 12)));
        return list;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetSystemCpuSetInformation(nint info, uint length, out uint returned, nint process, uint flags);

    static List<CpuSet> CpuSets()
    {
        var caches = L3Caches();
        GetSystemCpuSetInformation(0, 0, out var need, 0, 0);
        var buf = Marshal.AllocHGlobal((int)need);
        try
        {
            var list = new List<CpuSet>();
            if (!GetSystemCpuSetInformation(buf, need, out need, 0, 0)) return list;
            // SYSTEM_CPU_SET_INFORMATION: Size, Type, Id, Group(u16), LogicalProcessorIndex, CoreIndex, LLC, NUMA, EfficiencyClass
            for (var o = 0; o < need;)
            {
                var size = Marshal.ReadInt32(buf, o);
                if (size <= 0) break;
                if (Marshal.ReadInt32(buf, o + 4) == 0 && Marshal.ReadInt16(buf, o + 12) == 0)
                    list.Add(new((uint)Marshal.ReadInt32(buf, o + 8), Marshal.ReadByte(buf, o + 14), Marshal.ReadByte(buf, o + 15), Marshal.ReadByte(buf, o + 18))
                    { Llc = Marshal.ReadByte(buf, o + 16), L3 = caches.FirstOrDefault(c => (c.Mask >> Marshal.ReadByte(buf, o + 14) & 1) != 0).Bytes });
                o += size;
            }
            return list;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static List<GpuInfo> Gpus() => Query("SELECT Name,DriverVersion,DriverDate,PNPDeviceID FROM Win32_VideoController", m =>
    {
        var pnp = S(m, "PNPDeviceID");
        var vendor = pnp.Contains("VEN_10DE") ? "NVIDIA" : pnp.Contains("VEN_1002") ? "AMD" : pnp.Contains("VEN_8086") ? "Intel" : "Other";
        return new GpuInfo(S(m, "Name"), vendor, S(m, "DriverVersion"), Date(m["DriverDate"]), pnp);
    }).Where(g => g.PnpId.StartsWith("PCI", StringComparison.OrdinalIgnoreCase))
        .Select(g => g with { Vram = Safe("vram", () => GpuFacts.Vram(g.Name, g.PnpId), 0), Window = Safe("gpu window", () => GpuFacts.Window(g.PnpId), 0) }).OrderBy(g => g.Integrated).ToList();

    static List<DiskInfo> Disks()
    {
        const string ns = @"root\Microsoft\Windows\Storage";
        var letters = Query("SELECT DiskNumber,DriveLetter FROM MSFT_Partition", m => (Disk: I(m, "DiskNumber"), Letter: Convert.ToChar(m["DriveLetter"] ?? '\0')), ns)
            .Where(x => x.Letter != '\0').ToLookup(x => x.Disk, x => x.Letter);
        var system = Path.GetPathRoot(Environment.SystemDirectory)![0];
        return Query("SELECT * FROM MSFT_PhysicalDisk", m =>
        {
            var n = int.TryParse(S(m, "DeviceId"), out var v) ? v : -1;
            var media = I(m, "MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Unknown" };
            var bus = I(m, "BusType") switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 8 => "RAID", 3 => "ATA", 12 => "SD", var b => "Bus " + b };
            var health = I(m, "HealthStatus") switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => "Unknown" };
            return new DiskInfo(n, S(m, "FriendlyName"), media, bus, (long)Convert.ToUInt64(m["Size"] ?? 0UL), health,
                string.Join(" ", letters[n].Order().Select(l => l + ":")), letters[n].Contains(system));
        }, ns).OrderBy(d => d.Number).ToList();
    }

    /// <summary>Physical adapters only: PCI or USB devices, which excludes VPN and virtual machine adapters.</summary>
    public static List<NicInfo> Nics()
    {
        var up = NetworkInterface.GetAllNetworkInterfaces().ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase);
        return Query("SELECT Name,InterfaceDescription,InterfaceGuid,InterfaceIndex,NdisPhysicalMedium,PnPDeviceID,DriverVersionString,HardwareInterface,Virtual FROM MSFT_NetAdapter", m =>
        {
            var id = Guid.Parse(S(m, "InterfaceGuid"));
            var ni = up.GetValueOrDefault(id.ToString("B"));
            var isUp = ni?.OperationalStatus == OperationalStatus.Up;
            return (Real: m["HardwareInterface"] is true && m["Virtual"] is not true, Nic: new NicInfo(S(m, "Name"), S(m, "InterfaceDescription"), id, I(m, "InterfaceIndex"),
                I(m, "NdisPhysicalMedium") is 1 or 9, isUp, isUp ? ni!.Speed : 0, S(m, "DriverVersionString"), S(m, "PnPDeviceID")));
        }, @"root\StandardCimv2")
            .Where(x => x.Real && (x.Nic.PnpId.StartsWith("PCI", StringComparison.OrdinalIgnoreCase) || x.Nic.PnpId.StartsWith("USB", StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.Nic).ToList();
    }

    /// <summary>Adapter that currently carries the default route.</summary>
    public static NetworkInterface? ActiveInterface() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Where(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))
        .OrderBy(n => { try { return n.GetIPProperties().GetIPv4Properties()?.Index ?? int.MaxValue; } catch (NetworkInformationException) { return int.MaxValue; } })
        .FirstOrDefault();

    public static object? Reg(RegistryKey root, string path, string name)
    {
        using var k = root.OpenSubKey(path);
        return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }
}
