using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Apex.Core.Native;

/// <summary>An active display. Rates are the ones the driver lists for its current resolution.</summary>
public sealed record DisplayInfo(string Device, int Number, int Width, int Height, int Hz, int[] Rates)
{
    /// <summary>Name of the graphics chip this display is plugged into.</summary>
    public string Adapter { get; init; } = "";
    public int Best => Math.Max(Hz, Rates.DefaultIfEmpty(0).Max());
}

public static class Display
{
    // DEVMODEW and DISPLAY_DEVICEW are read by offset; only these fields are used.
    const int ModeSize = 220, OSize = 68, OFields = 72, OWidth = 172, OHeight = 176, OFlags = 180, OHz = 184;
    const int DeviceSize = 840, OName = 4, OState = 324;
    const int Current = -1, FrequencyField = 0x400000, Interlaced = 2, TestOnly = 2, Remember = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string? device, uint i, byte[] info, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, byte[] info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string device, byte[] mode, nint hwnd, uint flags, nint param);

    static byte[]? Mode(string device, int i) { var m = new byte[ModeSize]; BitConverter.TryWriteBytes(m.AsSpan(OSize), (short)ModeSize); return EnumDisplaySettingsW(device, i, m) ? m : null; }
    static int Int(byte[] b, int o) => BitConverter.ToInt32(b, o);

    public static List<DisplayInfo> Read()
    {
        var list = new List<DisplayInfo>(); var d = new byte[DeviceSize]; BitConverter.TryWriteBytes(d, DeviceSize);
        for (uint i = 0; EnumDisplayDevicesW(null, i, d, 0); i++)
        {
            if ((Int(d, OState) & 1) == 0) continue;
            var name = Encoding.Unicode.GetString(d, OName, 64).Split('\0')[0];
            if (Mode(name, Current) is not { } now) continue;
            var rates = new SortedSet<int>();
            for (var j = 0; Mode(name, j) is { } m; j++) if (Int(m, OWidth) == Int(now, OWidth) && Int(m, OHeight) == Int(now, OHeight) && (Int(m, OFlags) & Interlaced) == 0 && Int(m, OHz) > 1) rates.Add(Int(m, OHz));
            // Windows lists 59.94 and 60 Hz as separate modes; one entry is enough.
            list.Add(new(name, int.TryParse(name.AsSpan(name.LastIndexOf('Y') + 1), out var n) ? n : (int)i + 1, Int(now, OWidth), Int(now, OHeight), Int(now, OHz), rates.Where(r => !rates.Contains(r + 1)).ToArray()) { Adapter = Encoding.Unicode.GetString(d, 68, 256).Split('\0')[0] });
        }
        return list;
    }

    public static int GetRate(string device) => Mode(device, Current) is { } m ? Int(m, OHz) : throw new InvalidOperationException("The display is not connected.");

    static byte[] Request(string device, int hz)
    {
        var m = Mode(device, Current) ?? throw new InvalidOperationException("The display is not connected.");
        BitConverter.TryWriteBytes(m.AsSpan(OHz), hz); BitConverter.TryWriteBytes(m.AsSpan(OFields), FrequencyField);
        return m;
    }

    /// <summary>Asks the driver whether it would accept a rate, without changing anything.</summary>
    public static bool Accepts(string device, int hz) => ChangeDisplaySettingsExW(device, Request(device, hz), 0, TestOnly, 0) == 0;

    public static void SetRate(string device, int hz)
    {
        if (!Accepts(device, hz)) throw new InvalidOperationException($"The graphics driver does not accept {hz} Hz at this resolution.");
        if (ChangeDisplaySettingsExW(device, Request(device, hz), 0, Remember, 0) is var rc and not 0) throw new InvalidOperationException($"Windows could not change the refresh rate ({rc}).");
    }
}