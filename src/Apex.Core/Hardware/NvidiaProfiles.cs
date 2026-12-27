using System.Runtime.InteropServices;
using System.Text;

namespace Apex.Core.Hardware;

public sealed record DriverSetting(uint Id, string Name, string Description, uint Default, (uint Value, string Label)[] Options);

/// <summary>
/// NVIDIA driver profiles through the public NVAPI DRS functions. Interface ids and setting ids are from
/// NVIDIA's nvapi_interface.h and NvApiDriverSettings.h.
/// </summary>
public sealed class NvidiaProfiles : IDisposable
{
    public static readonly DriverSetting[] Settings =
    [
        new(0x1057EB71, "Power management mode", "'Prefer maximum' holds high clocks while the game runs. Raises idle power inside menus.", 5, [(5, "Optimal power"), (0, "Adaptive"), (1, "Prefer maximum performance")]),
        new(0x10835002, "Maximum frame rate", "Driver frame limiter. A cap slightly below your refresh rate keeps G-SYNC active and lowers latency when GPU-limited.", 0, [(0, "Off"), (60, "60"), (117, "117"), (138, "138"), (141, "141"), (157, "157"), (160, "160"), (171, "171"), (224, "224"), (237, "237")]),
        new(0x007BA09E, "Maximum pre-rendered frames", "Frames the CPU may queue ahead in DirectX 11 and older. 1 lowers latency when the GPU is the limit; can cost a few frames. NVIDIA Reflex in a game works better, so prefer it where offered.", 0, [(0, "Application controlled"), (1, "1"), (2, "2"), (3, "3")]),
        new(0x0064B541, "Preferred refresh rate", "'Highest available' makes full-screen games use the display's top rate even when they ask for a lower one.", 0, [(0, "Application controlled"), (1, "Highest available")]),
        new(0x00A879CF, "Vertical sync", "Overrides the game's V-Sync setting.", 0x60925292, [(0x60925292, "Application controlled"), (0x08416747, "Off"), (0x47814940, "On")]),
        new(0x00CE2691, "Texture filtering quality", "Lower quality saves a little GPU time.", 0, [(0xFFFFFFF6, "High quality"), (0, "Quality"), (10, "Performance"), (20, "High performance")]),
        new(0x00E73211, "Anisotropic sample optimization", "Takes fewer texture samples when anisotropic filtering is on. A small gain when the GPU is the limit; distant textures may shimmer.", 0, [(0, "Off"), (1, "On")]),
        new(0x20C1221E, "Threaded optimization", "Spreads driver work over CPU cores in OpenGL games. Automatic suits almost every game.", 0, [(0, "Automatic"), (1, "On"), (2, "Off")]),
        new(0x00AC8497, "Shader cache size", "Larger caches keep more compiled shaders and reduce repeat stutter. Applies to the base profile.", 0x4000, [(0x4000, "Driver default"), (0x2800, "10 GB"), (0x19000, "100 GB"), (0xFFFFFFFF, "Unlimited")]),
    ];

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)] static extern nint Query(uint id);

    const int SettingSize = 12320, AppSize = 12296, ProfileSize = 4116, NameBytes = 4096;
    readonly nint _session;

    static nint Fn(uint id) => Query(id) is var p and not 0 ? p : throw new NotSupportedException("This NVIDIA driver does not provide the profile API.");
    static void Check(int rc, string what) { if (rc != 0) throw new InvalidOperationException(rc == -137 ? $"{what}: administrator rights are needed." : $"{what} failed (NVAPI {rc})."); }

    public unsafe NvidiaProfiles()
    {
        Check(((delegate* unmanaged[Cdecl]<int>)Fn(0x0150e828))(), "NVAPI start");
        nint s;
        Check(((delegate* unmanaged[Cdecl]<nint*, int>)Fn(0x0694d52e))(&s), "Open profile session");
        _session = s;
        Check(((delegate* unmanaged[Cdecl]<nint, int>)Fn(0x375dbd6b))(s), "Load profiles");
    }

    public static bool Available() { try { return Query(0x0150e828) != 0; } catch (DllNotFoundException) { return false; } }

    unsafe nint BaseProfile() { nint p; Check(((delegate* unmanaged[Cdecl]<nint, nint*, int>)Fn(0xda8466a0))(_session, &p), "Base profile"); return p; }

    /// <summary>Finds the profile that already covers an executable (NVIDIA ships thousands), or 0.</summary>
    unsafe nint Find(string exe)
    {
        var app = new byte[AppSize]; BitConverter.TryWriteBytes(app, AppSize | 1 << 16);
        var name = new byte[NameBytes]; Encoding.Unicode.GetBytes(exe.ToLowerInvariant()).CopyTo(name, 0);
        nint p = 0;
        fixed (byte* a = app, n = name) return ((delegate* unmanaged[Cdecl]<nint, byte*, nint*, byte*, int>)Fn(0xeee566b2))(_session, n, &p, a) == 0 ? p : 0;
    }

    unsafe uint? Get(nint profile, uint id)
    {
        var s = new byte[SettingSize]; BitConverter.TryWriteBytes(s, SettingSize | 1 << 16);
        fixed (byte* p = s) return ((delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, int>)Fn(0x73bf8338))(_session, profile, id, p) == 0 ? BitConverter.ToUInt32(s, 8220) : null;
    }

    /// <summary>Effective values; exe null means the base (global) profile.</summary>
    public Dictionary<uint, uint> Read(string? exe)
    {
        var b = BaseProfile();
        var p = exe is null ? b : Find(exe);
        return Settings.ToDictionary(s => s.Id, s => (p == 0 ? null : Get(p, s.Id)) ?? Get(b, s.Id) ?? s.Default);
    }

    public static string? Validate(string? exe, uint id, uint value)
    {
        if (exe is not null && (exe.Length > 200 || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return "Not a valid executable name.";
        var s = Settings.FirstOrDefault(x => x.Id == id);
        return s is null ? "Unknown driver setting." : s.Options.Any(o => o.Value == value) ? null : "Value not offered for this setting.";
    }

    /// <summary>Needs elevation. Setting a value equal to the default removes the override.</summary>
    public unsafe void Set(string? exe, uint id, uint value)
    {
        if (Validate(exe, id, value) is { } bad) throw new ArgumentException(bad);
        var p = exe is null ? BaseProfile() : Find(exe) is var f and not 0 ? f : Create(exe);
        if (value == Settings.First(s => s.Id == id).Default)
        {
            var rc = ((delegate* unmanaged[Cdecl]<nint, nint, uint, int>)Fn(0x53f0381e))(_session, p, id);
            if (rc is not (0 or -160)) Check(rc, "Reset setting"); // -160 = setting not present
        }
        else
        {
            var s = new byte[SettingSize];
            BitConverter.TryWriteBytes(s, SettingSize | 1 << 16);
            BitConverter.TryWriteBytes(s.AsSpan(4100), id);
            BitConverter.TryWriteBytes(s.AsSpan(8220), value);
            fixed (byte* b = s) Check(((delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Fn(0x577dd202))(_session, p, b), "Change setting");
        }
        Check(((delegate* unmanaged[Cdecl]<nint, int>)Fn(0xfcbc7e14))(_session), "Save profiles");
    }

    unsafe nint Create(string exe)
    {
        var prof = new byte[ProfileSize]; BitConverter.TryWriteBytes(prof, ProfileSize | 1 << 16);
        Encoding.Unicode.GetBytes("APEX " + exe).CopyTo(prof, 4);
        var app = new byte[AppSize]; BitConverter.TryWriteBytes(app, AppSize | 1 << 16);
        Encoding.Unicode.GetBytes(exe.ToLowerInvariant()).CopyTo(app, 8);
        nint p = 0;
        fixed (byte* pp = prof) Check(((delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)Fn(0xcc176068))(_session, pp, &p), "Create profile");
        fixed (byte* a = app) Check(((delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Fn(0x4347a9de))(_session, p, a), "Add application");
        return p;
    }

    public unsafe void Dispose() { ((delegate* unmanaged[Cdecl]<nint, int>)Fn(0xdad9cff8))(_session); }
}
