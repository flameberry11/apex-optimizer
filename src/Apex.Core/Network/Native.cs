using System.Runtime.InteropServices;
using System.Text;

namespace Apex.Core.Network;

public sealed record TcpFlow(int Pid, long BytesIn, long BytesOut);

/// <summary>Per-process TCP byte counters through the IP Helper extended statistics API. Needs elevation. UDP and QUIC are not covered.</summary>
public static class TcpFlows
{
    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(nint table, ref int size, bool sort, int family, int cls, int reserved);
    [DllImport("iphlpapi.dll")] static extern int SetPerTcpConnectionEStats(nint row, int type, in byte rw, uint ver, uint size, uint offset);
    [DllImport("iphlpapi.dll")] static extern int GetPerTcpConnectionEStats(nint row, int type, nint rw, uint rwVer, uint rwSize, nint ros, uint rosVer, uint rosSize, nint rod, uint rodVer, uint rodSize);
    [DllImport("iphlpapi.dll")] static extern int SetPerTcp6ConnectionEStats(nint row, int type, in byte rw, uint ver, uint size, uint offset);
    [DllImport("iphlpapi.dll")] static extern int GetPerTcp6ConnectionEStats(nint row, int type, nint rw, uint rwVer, uint rwSize, nint ros, uint rosVer, uint rosSize, nint rod, uint rodVer, uint rodSize);

    /// <summary>Cumulative totals per process for currently open connections, counted from the first call onward.</summary>
    public static List<TcpFlow> Read()
    {
        var sums = new Dictionary<int, (long In, long Out)>();
        Table(2, 24, sums); Table(23, 56, sums);
        return sums.Select(p => new TcpFlow(p.Key, p.Value.In, p.Value.Out)).ToList();
    }

    static void Table(int family, int rowSize, Dictionary<int, (long, long)> sums)
    {
        var size = 0;
        GetExtendedTcpTable(0, ref size, false, family, 5, 0);
        size += 4096;
        var buf = Marshal.AllocHGlobal(size); var row = Marshal.AllocHGlobal(64); var rod = Marshal.AllocHGlobal(128);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, family, 5, 0) != 0) return;
            byte on = 1;
            for (int i = 0, n = Marshal.ReadInt32(buf); i < n; i++)
            {
                var r = buf + 4 + i * rowSize;
                int pid, state;
                if (family == 2)
                {
                    state = Marshal.ReadInt32(r); pid = Marshal.ReadInt32(r, 20);
                    for (var b = 0; b < 20; b += 4) Marshal.WriteInt32(row, b, Marshal.ReadInt32(r, b));
                }
                else
                {
                    state = Marshal.ReadInt32(r, 48); pid = Marshal.ReadInt32(r, 52);
                    // MIB_TCP6ROW puts the state first; the owner-pid row puts it last.
                    Marshal.WriteInt32(row, 0, state);
                    for (var b = 0; b < 48; b += 4) Marshal.WriteInt32(row, b + 4, Marshal.ReadInt32(r, b));
                }
                if (state != 5) continue; // established only
                var rc = family == 2 ? SetPerTcpConnectionEStats(row, 1, on, 0, 1, 0) : SetPerTcp6ConnectionEStats(row, 1, on, 0, 1, 0);
                if (rc == 5) throw new UnauthorizedAccessException("Administrator rights are needed.");
                rc = family == 2 ? GetPerTcpConnectionEStats(row, 1, 0, 0, 0, 0, 0, 0, rod, 0, 96) : GetPerTcp6ConnectionEStats(row, 1, 0, 0, 0, 0, 0, 0, rod, 0, 96);
                if (rc != 0) continue;
                var (a, o) = sums.GetValueOrDefault(pid);
                sums[pid] = (a + Marshal.ReadInt64(rod, 16), o + Marshal.ReadInt64(rod));
            }
        }
        finally { Marshal.FreeHGlobal(buf); Marshal.FreeHGlobal(row); Marshal.FreeHGlobal(rod); }
    }
}

public sealed record WifiInfo(string Ssid, int SignalPercent, int? RssiDbm, int Channel, string Band, string Standard, double RxMbps, double TxMbps, int NetworksOnChannel)
{
    public string Advice => SignalPercent < 60 ? "Weak signal. Move closer to the router or use Ethernet."
        : Band == "2.4 GHz" ? "You are on 2.4 GHz, which is slower and shared with neighbours and Bluetooth. Use 5 or 6 GHz for gaming if your router offers it."
        : NetworksOnChannel > 3 ? $"{NetworksOnChannel} networks share this channel. Pick a quieter one in your router."
        : "Good Wi-Fi link. Ethernet still gives the steadiest latency.";
}

public static class Wifi
{
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint ver, nint r, out uint neg, out nint h);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(nint h, nint r);
    [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(nint h, nint r, out nint list);
    [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(nint h, in Guid i, int op, nint r, out int size, out nint data, nint type);
    [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(nint h, in Guid i, nint ssid, int type, bool sec, nint r, out nint list);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(nint p);

    [DllImport("wlanapi.dll")] static extern int WlanSetInterface(nint h, in Guid i, int op, int size, in int data, nint r);
    const int BackgroundScan = 2, Streaming = 3;

    sealed class QuietHandle(nint h) : IDisposable { nint _h = h; public void Dispose() { if (Interlocked.Exchange(ref _h, 0) is var x and not 0) WlanCloseHandle(x, 0); } }

    /// <summary>Pauses background scans and asks the driver for streaming mode until disposed. Windows undoes both when the handle closes, even after a crash. Null when no Wi-Fi link is up.</summary>
    public static IDisposable? Quiet()
    {
        nint h;
        try { if (WlanOpenHandle(2, 0, out _, out h) != 0) return null; }
        catch (DllNotFoundException) { return null; }
        var done = false;
        try
        {
            if (WlanEnumInterfaces(h, 0, out var list) != 0) return null;
            try
            {
                for (int i = 0, n = Marshal.ReadInt32(list); i < n; i++)
                {
                    var item = list + 8 + i * 532;
                    if (Marshal.ReadInt32(item, 528) != 1) continue;
                    var id = Marshal.PtrToStructure<Guid>(item);
                    done |= WlanSetInterface(h, id, BackgroundScan, 4, 0, 0) == 0;
                    WlanSetInterface(h, id, Streaming, 4, 1, 0); // optional for drivers
                }
            }
            finally { WlanFreeMemory(list); }
            return done ? new QuietHandle(h) : null;
        }
        finally { if (!done) WlanCloseHandle(h, 0); }
    }

    /// <summary>Whether background scanning is on for the connected adapter; null without a Wi-Fi link.</summary>
    public static bool? Scanning()
    {
        nint h;
        try { if (WlanOpenHandle(2, 0, out _, out h) != 0) return null; }
        catch (DllNotFoundException) { return null; }
        try
        {
            if (WlanEnumInterfaces(h, 0, out var list) != 0) return null;
            try
            {
                for (int i = 0, n = Marshal.ReadInt32(list); i < n; i++)
                {
                    var item = list + 8 + i * 532;
                    if (Marshal.ReadInt32(item, 528) != 1 || WlanQueryInterface(h, Marshal.PtrToStructure<Guid>(item), BackgroundScan, 0, out _, out var d, 0) != 0) continue;
                    try { return Marshal.ReadInt32(d) != 0; } finally { WlanFreeMemory(d); }
                }
            }
            finally { WlanFreeMemory(list); }
            return null;
        }
        finally { WlanCloseHandle(h, 0); }
    }

    /// <summary>Null when no Wi-Fi link is up. Throws when Windows withholds the data (location permission).</summary>
    public static WifiInfo? Read()
    {
        nint h;
        try { if (WlanOpenHandle(2, 0, out _, out h) != 0) return null; }
        catch (DllNotFoundException) { return null; }
        try
        {
            if (WlanEnumInterfaces(h, 0, out var list) != 0) return null;
            try
            {
                for (int i = 0, n = Marshal.ReadInt32(list); i < n; i++)
                {
                    var item = list + 8 + i * 532;
                    if (Marshal.ReadInt32(item, 528) != 1) continue; // connected
                    return One(h, Marshal.PtrToStructure<Guid>(item));
                }
            }
            finally { WlanFreeMemory(list); }
            return null;
        }
        finally { WlanCloseHandle(h, 0); }
    }

    static WifiInfo One(nint h, Guid id)
    {
        var rc = WlanQueryInterface(h, id, 7, 0, out _, out var c, 0); // current connection
        if (rc == 5) throw new UnauthorizedAccessException("Windows needs location permission before apps can read Wi-Fi details (Settings > Privacy & security > Location).");
        if (rc != 0) throw new InvalidOperationException($"Wi-Fi details are not available (code {rc}).");
        string ssid, std; int quality; double rx, tx; byte[] bssid = new byte[6];
        try
        {
            // WLAN_CONNECTION_ATTRIBUTES: state(4) mode(4) profile(512) then WLAN_ASSOCIATION_ATTRIBUTES
            var a = c + 520;
            var len = Marshal.ReadInt32(a); var s = new byte[Math.Clamp(len, 0, 32)]; Marshal.Copy(a + 4, s, 0, s.Length); ssid = Encoding.UTF8.GetString(s);
            Marshal.Copy(a + 40, bssid, 0, 6);
            std = Marshal.ReadInt32(a, 48) switch { 4 => "802.11a", 5 => "802.11b", 6 => "802.11g", 7 => "Wi-Fi 4", 8 => "Wi-Fi 5", 10 => "Wi-Fi 6", 11 => "Wi-Fi 7", var p => "PHY " + p };
            quality = Marshal.ReadInt32(a, 56); rx = Marshal.ReadInt32(a, 60) / 1000.0; tx = Marshal.ReadInt32(a, 64) / 1000.0;
        }
        finally { WlanFreeMemory(c); }
        int? rssi = null; var channel = 0; var mhz = 0; var same = 0;
        if (WlanQueryInterface(h, id, 8, 0, out _, out var ch, 0) == 0) { channel = Marshal.ReadInt32(ch); WlanFreeMemory(ch); }
        if (WlanGetNetworkBssList(h, id, 0, 3, false, 0, out var bss) == 0)
        {
            try
            {
                var entries = new List<(byte[] B, int Rssi, int Khz)>();
                for (int i = 0, n = Marshal.ReadInt32(bss, 4); i < n; i++)
                {
                    var e = bss + 8 + i * 360; var b = new byte[6]; Marshal.Copy(e + 40, b, 0, 6);
                    entries.Add((b, Marshal.ReadInt32(e, 56), Marshal.ReadInt32(e, 92)));
                }
                if (entries.FirstOrDefault(e => e.B.SequenceEqual(bssid)) is { B: not null } me) { rssi = me.Rssi; mhz = me.Khz / 1000; same = entries.Count(e => e.Khz == me.Khz) - 1; }
            }
            finally { WlanFreeMemory(bss); }
        }
        var band = mhz >= 5925 ? "6 GHz" : mhz >= 4900 || channel > 14 ? "5 GHz" : "2.4 GHz";
        return new(ssid, quality, rssi, channel, band, std, rx, tx, Math.Max(0, same));
    }
}
