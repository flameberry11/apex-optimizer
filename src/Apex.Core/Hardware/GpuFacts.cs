using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Apex.Core.Hardware;

public sealed record GpuInfo(string Name, string Vendor, string Driver, DateTime? DriverDate, string PnpId)
{
    /// <summary>Dedicated memory the driver reports, 0 when unknown.</summary>
    public long Vram { get; init; }
    /// <summary>Largest memory window the card has on the PCI bus, 0 when unknown.</summary>
    public long Window { get; init; }
    public bool Integrated => IsIntegrated(Vendor, Name);

    /// <summary>Without Resizable BAR the window is 256 MB whatever the card's memory size. Null when that says nothing (integrated or small cards).</summary>
    public bool? ResizableBar => Integrated || Window == 0 || Vram < 3L << 30 ? null : Window > 512L << 20;

    /// <summary>Vendors do not flag this in Windows, but their naming is regular.</summary>
    public static bool IsIntegrated(string vendor, string name)
    {
        var n = Regex.Replace(name, @"\((R|TM)\)|™|®", "", RegexOptions.IgnoreCase);
        return vendor switch
        {
            // Discrete Arc cards carry an A or B number: A770, B580, Pro A60.
            "Intel" => !Regex.IsMatch(n, @"\bArc\b.*\b[AB]\d{2,3}[ME]?\b"),
            // "Radeon Graphics", "Vega 8 Graphics", "Radeon 780M"; every discrete card is RX, Pro, VII, R-series or HD.
            "AMD" => Regex.IsMatch(n, @"Graphics\s*$") || Regex.IsMatch(n, @"Radeon \d{3,4}[MS]\b"),
            _ => false
        };
    }
}

/// <summary>Facts Windows knows about every graphics card, whoever made it.</summary>
public static class GpuFacts
{
    [StructLayout(LayoutKind.Sequential)] struct AdapterInfo { public uint Handle; public uint LuidLow; public int LuidHigh; public uint Sources; public int Move; }
    [StructLayout(LayoutKind.Sequential)] struct Enum { public uint Count; public nint Adapters; }
    [StructLayout(LayoutKind.Sequential)] struct QueryArgs { public uint Handle; public int Type; public nint Data; public uint Size; }
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref Enum e);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref QueryArgs q);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(in uint h);

    /// <summary>Hardware-accelerated GPU scheduling as the graphics kernel sees it. Null when Windows cannot say.</summary>
    public static (bool Supported, bool Enabled)? Scheduling()
    {
        const int Wddm27Caps = 70;
        var e = new Enum(); if (D3DKMTEnumAdapters2(ref e) != 0 || e.Count == 0) return null;
        var size = Marshal.SizeOf<AdapterInfo>(); var mem = Marshal.AllocHGlobal(size * (int)e.Count); var data = Marshal.AllocHGlobal(4);
        try
        {
            e.Adapters = mem; if (D3DKMTEnumAdapters2(ref e) != 0) return null;
            var (known, supported, enabled) = (false, false, false);
            for (var i = 0; i < e.Count; i++)
            {
                var a = Marshal.PtrToStructure<AdapterInfo>(mem + i * size);
                try
                {
                    Marshal.WriteInt32(data, 0); var q = new QueryArgs { Handle = a.Handle, Type = Wddm27Caps, Data = data, Size = 4 };
                    if (D3DKMTQueryAdapterInfo(ref q) != 0) continue;
                    var caps = Marshal.ReadInt32(data); known = true; supported |= (caps & 1) != 0; enabled |= (caps & 2) != 0;
                }
                finally { D3DKMTCloseAdapter(a.Handle); }
            }
            return known ? (supported, enabled) : null;
        }
        finally { Marshal.FreeHGlobal(mem); Marshal.FreeHGlobal(data); }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint dev, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_First_Log_Conf(out nint conf, uint dev, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Next_Res_Des(out nint next, nint current, uint type, out uint id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Res_Des_Data_Size(out uint size, nint res, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Res_Des_Data(nint res, byte[] buffer, uint size, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Free_Res_Des_Handle(nint res);
    [DllImport("cfgmgr32.dll")] static extern int CM_Free_Log_Conf_Handle(nint conf);

    /// <summary>Largest memory range Windows assigned to a PCI device.</summary>
    public static long Window(string pnpId)
    {
        if (CM_Locate_DevNodeW(out var dev, pnpId, 0) != 0 || CM_Get_First_Log_Conf(out var conf, dev, 2) != 0) return 0; // 2 = allocated
        long best = 0;
        foreach (var type in new uint[] { 1, 7 }) // Mem, MemLarge
        {
            var cur = conf;
            while (CM_Get_Next_Res_Des(out var next, cur, type, out _, 0) == 0)
            {
                if (cur != conf) CM_Free_Res_Des_Handle(cur);
                cur = next;
                // MEM_DES and MEM_LARGE_DES: count, type, first address (8), last address (16).
                if (CM_Get_Res_Des_Data_Size(out var size, next, 0) != 0 || size < 24) continue;
                var b = new byte[size]; if (CM_Get_Res_Des_Data(next, b, size, 0) != 0) continue;
                best = Math.Max(best, (long)(BitConverter.ToUInt64(b, 16) - BitConverter.ToUInt64(b, 8) + 1));
            }
            if (cur != conf) CM_Free_Res_Des_Handle(cur);
        }
        CM_Free_Log_Conf_Handle(conf);
        return best;
    }

    /// <summary>Win32_VideoController stops at 4 GB, so read the 64-bit value the driver leaves in its class key.</summary>
    public static long Vram(string name, string pnpId)
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var sub in root?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)) ?? [])
        {
            using var k = root!.OpenSubKey(sub);
            if (k?.GetValue("DriverDesc") as string != name || k.GetValue("MatchingDeviceId") is not string id || !pnpId.Contains(id.Split('\\')[^1].Split('&')[1], StringComparison.OrdinalIgnoreCase)) continue;
            return k.GetValue("HardwareInformation.qwMemorySize") switch { long l => l, byte[] { Length: >= 8 } b => BitConverter.ToInt64(b), int i => (uint)i, _ => 0 };
        }
        return 0;
    }
}