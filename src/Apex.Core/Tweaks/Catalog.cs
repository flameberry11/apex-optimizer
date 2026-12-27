using System.Text.RegularExpressions;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Microsoft.Win32;

namespace Apex.Core.Tweaks;

/// <summary>
/// Builds every tweak definition. To add one, append it to the matching method: the UI, engine, broker
/// validation, profiles, documentation export and tests all pick it up from here.
/// </summary>
public static class Catalog
{
    const string Learn = "https://learn.microsoft.com/en-us/";
    const string NicDoc = Learn + "windows-hardware/drivers/network/enumeration-keywords";
    const string TuningDoc = Learn + "windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics";
    const string ServicesDoc = Learn + "windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server";
    const string ConnectionsDoc = Learn + "windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services";
    const string PowerDoc = Learn + "windows-hardware/customize/power-settings/";

    public static List<TweakDefinition> Build(HardwareInfo hw) =>
        [.. WindowsTweaks(hw), .. LatencyTweaks(hw), .. InputAndUpdateTweaks(), .. PrivacyTweaks(), .. PackTweaks(), .. AiTweaks(), .. MoreTweaks(), .. PowerTweaks(hw), .. MemoryTweaks(hw), .. TcpTweaks(), .. NicTweaks(hw), .. ServiceTweaks(hw), .. TaskTweaks(), .. FeatureTweaks()];

    static TweakOption[] Opts(params (string, string)[] o) => o.Select(x => new TweakOption(x.Item1, x.Item2)).ToArray();
    static RegTarget Lm(string path, string name, RegistryValueKind k = RegistryValueKind.DWord) => new(RegistryHive.LocalMachine, path, name, k);
    static RegTarget Cu(string path, string name, RegistryValueKind k = RegistryValueKind.DWord) => new(RegistryHive.CurrentUser, path, name, k);

    static RegistryOperation Reg(RegTarget target, string? absent, params (string Key, string Label, object? Value)[] o) => Reg([target], absent, o.Select(x => (x.Key, x.Label, new[] { x.Value })).ToArray());
    static RegistryOperation Reg(RegTarget[] targets, string? absent, params (string Key, string Label, object?[] Values)[] o) => new()
    {
        Items = targets, AbsentMeans = absent, Options = o.Select(x => new TweakOption(x.Key, x.Label)).ToArray(), Values = o.ToDictionary(x => x.Key, x => x.Values)
    };

    static IEnumerable<TweakDefinition> WindowsTweaks(HardwareInfo hw)
    {
        yield return new()
        {
            Id = "win.gamemode", Name = "Game Mode", Category = Categories.Gaming, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false,
            Description = "Lets Windows give the foreground game scheduling preference and hold back Windows Update driver installs and restart prompts while you play.",
            ExpectedImpact = "Small. Mostly steadier frame times when something is busy in the background.",
            DocUrl = "https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/", DefaultKey = "on", RecommendedKey = "on", Benchmark = BenchmarkKind.Frames,
            Operation = Reg(Cu(@"Software\Microsoft\GameBar", "AutoGameModeEnabled"), "on", ("on", "On", 1), ("off", "Off", 0))
        };
        yield return new()
        {
            Id = "win.gamedvr.capture", Name = "Background game recording", Category = Categories.Gaming, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false,
            Description = "The Xbox Game Bar 'record what happened' feature encodes video continuously while a game runs.",
            ExpectedImpact = "Frees video-encoder time, memory bandwidth and disk writes, but only if recording was on.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-applicationmanagement", DefaultKey = "off", RecommendedKey = "off", Benchmark = BenchmarkKind.Frames,
            Operation = Reg(Cu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled"), "off", ("off", "Off", 0), ("on", "On", 1))
        };
        yield return new()
        {
            Optional = true, Id = "win.gamedvr.policy", Name = "Game capture (all users)", Category = Categories.Gaming, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented,
            Description = "Policy that turns off Windows game recording and broadcasting for everyone on this PC. Game Bar clips stop working.",
            ExpectedImpact = "None if you never record; removes the capture path entirely.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-applicationmanagement", DefaultKey = "allowed", RecommendedKey = "allowed",
            RecommendationNote = "Turning off background recording is normally enough.",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR"), null, ("allowed", "Allowed", null), ("blocked", "Blocked", 0))
        };
        yield return new()
        {
            Id = "win.hags", Name = "Hardware-accelerated GPU scheduling", Category = Categories.Gpu, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Situational, Restart = RestartNeed.Reboot,
            Description = "Moves most GPU scheduling from the CPU to a processor on the graphics card. Needs WDDM 2.7 drivers. DLSS Frame Generation requires it.",
            ExpectedImpact = "Usually within measurement noise; can help when the CPU is the limit. Uses a little more VRAM.",
            DocUrl = "https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/", DefaultKey = "on", RecommendedKey = "on", Benchmark = BenchmarkKind.Frames,
            HardwareText = "GPU and driver that support HAGS", Hardware = h => h.Gpus.Count == 0 ? "No supported GPU found." : h.Scheduling is { Supported: false } ? "This graphics card or its driver does not support it." : null,
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"), hw.Scheduling switch { { Enabled: true } => "on", { Supported: true } => "off", _ => null }, ("on", "On", 2), ("off", "Off", 1))
        };
        yield return new()
        {
            Id = "win.windowed", Name = "Optimizations for windowed games", Category = Categories.Gaming, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false, MinBuild = 22000, Restart = RestartNeed.AppRestart,
            Description = "Upgrades DirectX 10/11 games in a window or borderless window from the legacy blt model to the flip presentation model.",
            ExpectedImpact = "Can remove about a frame of latency in borderless DX10/11 games. No effect on DX12 or exclusive fullscreen.",
            DocUrl = "https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/", DefaultKey = "0", RecommendedKey = "1", Benchmark = BenchmarkKind.Frames,
            Operation = new PackedStringOperation(@"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable", "0") { Options = Opts(("1", "On"), ("0", "Off")) }
        };
        yield return new()
        {
            Id = "win.mmcss.responsiveness", Name = "Multimedia scheduler CPU reserve", Category = Categories.Gaming, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Situational, Restart = RestartNeed.Reboot,
            Description = "Share of CPU time the Multimedia Class Scheduler guarantees to low-priority work. Documented values round up to 10; anything under 10 is treated as 20.",
            ExpectedImpact = "Only affects threads registered with MMCSS, and only when the CPU is saturated. Often no measurable difference.",
            DocUrl = Learn + "windows/win32/procthread/multimedia-class-scheduler-service", DefaultKey = "20", RecommendedKey = "20", RecommendationNote = "Try 10 and benchmark a CPU-limited game.", Benchmark = BenchmarkKind.Frames,
            Operation = Reg(Lm(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness"), "20", ("20", "20% (default)", 20), ("10", "10%", 10))
        };
        yield return new()
        {
            Id = "win.quantum", Name = "Processor scheduling", Category = Categories.Windows, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented,
            Description = "The Performance Options choice between favouring the foreground program (short, variable time slices) and background services (long, fixed slices).",
            ExpectedImpact = "'Programs' is already the desktop default. Matters only if something changed it.",
            DocUrl = Learn + "windows/win32/procthread/priority-boosts", DefaultKey = "default", RecommendedKey = "default", Benchmark = BenchmarkKind.Cpu,
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation"), "default", ("default", "Windows default", 2), ("programs", "Programs", 0x26), ("services", "Background services", 0x18))
        };
        yield return new()
        {
            Optional = true, Id = "win.animations", Name = "Window animations", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false,
            Description = "Animations inside windows and when minimizing or maximizing, set through SystemParametersInfo.",
            ExpectedImpact = "The desktop feels quicker. No effect on game frame rates.",
            DocUrl = Learn + "windows/win32/api/winuser/nf-winuser-systemparametersinfoa", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Personal preference; turn off on low-end PCs.",
            Operation = new AnimationOperation { Options = Opts(("on", "On"), ("off", "Off")) }
        };
        yield return new()
        {
            Optional = true, Id = "win.transparency", Name = "Transparency effects", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false,
            Description = "Acrylic and Mica blur on the taskbar, Start and app windows.",
            ExpectedImpact = "Saves a little GPU time on the desktop; useful on integrated graphics.",
            DocUrl = Learn + "windows/win32/api/winuser/nf-winuser-systemparametersinfoa", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Personal preference; turn off on integrated graphics.",
            Operation = Reg(Cu(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"), "on", ("on", "On", 1), ("off", "Off", 0))
        };
        yield return new()
        {
            Optional = true, Id = "win.backgroundapps", Name = "Store apps in the background", Category = Categories.Windows, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.SignOut,
            Description = "Policy that stops Microsoft Store apps from running when you are not using them. Mail, alarms and chat apps will not notify you.",
            ExpectedImpact = "Lower background memory and CPU use, depending on which Store apps you have.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-privacy", DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "Block on low-memory PCs if you do not rely on Store app notifications.", Benchmark = BenchmarkKind.Background,
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground"), null, ("user", "User decides", null), ("deny", "Blocked", 2))
        };
        yield return new()
        {
            Optional = true, Id = "win.widgets", Name = "Widgets", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, MinBuild = 22000, Restart = RestartNeed.SignOut,
            Description = "Policy that removes the Widgets board, which keeps several WebView2 processes in memory.",
            ExpectedImpact = "Typically frees a few hundred MB if you had Widgets loaded.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-newsandinterests", DefaultKey = "allowed", RecommendedKey = "allowed", RecommendationNote = "Block if you do not use Widgets.", Benchmark = BenchmarkKind.Background,
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"), null, ("allowed", "Allowed", null), ("blocked", "Blocked", 0))
        };
        yield return new()
        {
            Id = "net.do.mode", Name = "Delivery Optimization sharing", Category = Categories.Network, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented,
            Description = "Controls whether this PC uploads Windows updates to other computers. 'Microsoft only' disables peer sharing; updates still install normally.",
            ExpectedImpact = "Prevents surprise uploads, which cause bufferbloat on slow uplinks.",
            DocUrl = Learn + "windows/deployment/do/waas-delivery-optimization-reference", DefaultKey = "default", RecommendedKey = "http", Benchmark = BenchmarkKind.Latency,
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode"), null, ("default", "Windows default", null), ("http", "Microsoft only", 0), ("lan", "Local network peers", 1))
        };
        yield return new()
        {
            Id = "net.do.background", Name = "Update download limit (background)", Category = Categories.Network, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented,
            Description = "Caps how much of your bandwidth background update and Store downloads may use.",
            ExpectedImpact = "Keeps ping steady while updates download. Updates take longer.",
            DocUrl = Learn + "windows/deployment/do/waas-delivery-optimization-reference", DefaultKey = "default", RecommendedKey = "25", Benchmark = BenchmarkKind.Latency,
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DOPercentageMaxBackgroundBandwidth"), null, ("default", "Automatic", null), ("50", "50%", 50), ("25", "25%", 25), ("10", "10%", 10))
        };
        yield return new()
        {
            Id = "sto.sense", Name = "Storage Sense", Category = Categories.Storage, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented,
            Description = "Policy for the built-in cleaner that removes temporary files and old Recycle Bin items.",
            ExpectedImpact = "Keeps free space available. No direct speed effect unless the drive is nearly full.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-storage", DefaultKey = "user", RecommendedKey = "user",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\StorageSense", "AllowStorageSenseGlobal"), null, ("user", "User decides", null), ("on", "Always on", 1), ("off", "Always off", 0))
        };
        yield return new()
        {
            Id = "sto.trim", Name = "SSD TRIM", Category = Categories.Storage, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented,
            Description = "Tells SSDs which blocks are free so the drive can erase them in advance.",
            ExpectedImpact = "Preserves SSD write speed and lifespan. Should always be on.",
            DocUrl = Learn + "windows-server/administration/windows-commands/fsutil-behavior", DefaultKey = "on", RecommendedKey = "on", Benchmark = BenchmarkKind.Storage,
            HardwareText = "SSD", Hardware = h => h.Disks.Any(d => d.Media == "SSD") ? null : "No SSD found.",
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotification"), "on", ("on", "On", 0), ("off", "Off", 1))
        };
        yield return new()
        {
            Id = "sto.lastaccess", Name = "NTFS last-access timestamps", Category = Categories.Storage, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot,
            Description = "Whether reading a file also writes a new 'last accessed' time. 'System managed' turns updates off on larger system drives.",
            ExpectedImpact = "Fewer small metadata writes, mainly visible on hard disks. Some backup tools rely on it.",
            DocUrl = Learn + "windows-server/administration/windows-commands/fsutil-behavior", DefaultKey = "system", RecommendedKey = hw.HasHdd ? "off" : "system", Benchmark = BenchmarkKind.Storage,
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate"), null,
                ("system", "System managed", unchecked((int)0x80000002)), ("systemoff", "System managed (currently off)", unchecked((int)0x80000003)), ("off", "Updates off", unchecked((int)0x80000001)), ("on", "Updates on", unchecked((int)0x80000000)))
        };
    }

    static bool Installed(params string[] parts) => new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Any(f => File.Exists(Path.Combine([Environment.GetFolderPath(f), .. parts])));

    static IEnumerable<TweakDefinition> LatencyTweaks(HardwareInfo hw)
    {
        foreach (var d in hw.Displays.Where(d => d.Rates.Length > 0))
        {
            var rates = d.Rates.Append(d.Hz).Distinct().Order().ToArray(); var usual = rates.Contains(60) ? 60 : rates[0];
            yield return new()
            {
                Id = $"dsp.refresh.{d.Number}", Name = $"Refresh rate (display {d.Number})", Category = Categories.Gpu, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false, Dynamic = true, Optional = true,
                Description = $"How often the display shows a new picture at {d.Width} x {d.Height}. Only rates the graphics driver lists are offered. The picture may go black for a moment, and the old rate returns after 15 seconds unless you keep the new one.",
                ExpectedImpact = "One of the largest latency gains available: a new frame waits up to 16.7 ms at 60 Hz, 6.9 ms at 144 Hz and 4.2 ms at 240 Hz. Uses a little more power.",
                DocUrl = "https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide", DefaultKey = usual.ToString(), RecommendedKey = d.Best.ToString(), RecommendationNote = d.Hz >= d.Best ? "This is the highest rate available at this resolution." : $"Choose {d.Best} Hz for the lowest latency.", HardwareText = $"Display {d.Number}",
                Operation = new RefreshRateOperation(d.Device) { Options = rates.Select(r => new TweakOption(r.ToString(), $"{r} Hz")).ToArray() }
            };
        }
        yield return new()
        {
            Id = "in.keydelay", Name = "Keyboard repeat delay", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false, Optional = true,
            Description = "How long you hold a key before it starts repeating, as in Keyboard Properties.",
            ExpectedImpact = "Shorter feels quicker when typing and moving the text cursor. The first key press is never delayed, and games normally ignore this.",
            DocUrl = Learn + "windows/win32/api/winuser/nf-winuser-systemparametersinfoa", DefaultKey = "1", RecommendedKey = "1", RecommendationNote = "Personal preference; choose the shortest delay for a quicker desktop.",
            Operation = new DesktopNumberOperation("keyboard delay", 0x16, 0x17, 3) { Options = Opts(("0", "Shortest (about 250 ms)"), ("1", "Short (default)"), ("2", "Long"), ("3", "Longest (about 1 s)")) }
        };
        yield return new()
        {
            Id = "ui.menudelay", Name = "Menu opening delay", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false, Optional = true,
            Description = "How long Windows waits before a submenu opens when you point at it. Affects classic menus.",
            ExpectedImpact = "Submenus open sooner. No effect in games.",
            DocUrl = Learn + "windows/win32/api/winuser/nf-winuser-systemparametersinfoa", DefaultKey = "400", RecommendedKey = "400", RecommendationNote = "Personal preference; 100 ms feels quick without submenus opening by accident.",
            Operation = new DesktopNumberOperation("menu delay", 0x6A, 0x6B, 10000) { Options = Opts(("400", "400 ms (default)"), ("200", "200 ms"), ("100", "100 ms"), ("0", "None")) }
        };
    }

    static IEnumerable<TweakDefinition> InputAndUpdateTweaks()
    {
        yield return new()
        {
            Id = "in.pointer", Name = "Enhance pointer precision (mouse acceleration)", Category = Categories.Gaming, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false, Optional = true,
            Description = "Makes the pointer travel further when you move the mouse faster. The same switch as in Mouse Properties, set through SystemParametersInfo.",
            ExpectedImpact = "Off makes the same hand movement always cover the same distance, which many shooter players prefer. Games that read raw input ignore it. The desktop pointer will feel different.",
            DocUrl = Learn + "windows/win32/api/winuser/nf-winuser-systemparametersinfoa", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Personal preference; turn off for consistent aim.",
            Operation = new PointerPrecisionOperation { Options = Opts(("on", "On"), ("off", "Off")) }
        };
        yield return new()
        {
            Id = "in.keyshortcuts", Name = "Sticky, Filter and Toggle Keys shortcuts", Category = Categories.Gaming, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false, Optional = true,
            Description = "Pressing Shift five times, holding right Shift, or holding Num Lock opens an accessibility prompt. This changes the shortcuts only; the features stay available in Settings.",
            ExpectedImpact = "Off stops the prompt from pulling you out of a game when you tap or hold Shift. No effect on frame rate.",
            DocUrl = Learn + "windows/win32/api/winuser/ns-winuser-stickykeys", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off if the prompt interrupts your games. Keep on if you use these features.",
            Operation = new KeyAidShortcutOperation { Options = Opts(("on", "On"), ("off", "Off")) }
        };
        yield return new()
        {
            Id = "win.vrr", Name = "Variable refresh rate for older games", Category = Categories.Gaming, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false, Restart = RestartNeed.AppRestart, Optional = true,
            Description = "Lets Windows use variable refresh rate in full-screen DirectX 11 games that do not support it themselves. Needs a G-SYNC, FreeSync or Adaptive-Sync display and a driver that supports it.",
            ExpectedImpact = "Less tearing and stutter in those games. Nothing changes on a fixed-refresh display or in games with their own support.",
            DocUrl = "https://devblogs.microsoft.com/directx/navigating-the-redesigned-graphics-settings-page", DefaultKey = "0", RecommendedKey = "0", RecommendationNote = "Turn on if your display supports variable refresh rate.", Benchmark = BenchmarkKind.Frames,
            Operation = new PackedStringOperation(@"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "VRROptimizeEnable", "0") { Options = Opts(("1", "On"), ("0", "Off")) }
        };
        yield return new()
        {
            Id = "win.powerthrottling", Name = "Power Throttling", Category = Categories.Power, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Situational, Restart = RestartNeed.Reboot, Optional = true,
            Description = "Windows runs background programs at lower, more efficient clocks. This policy turns that off for every program.",
            ExpectedImpact = "Can help work that runs behind another window, such as rendering or streaming. The game in front is normally not throttled. Uses more power.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-admx-power", DefaultKey = "auto", RecommendedKey = "auto", RecommendationNote = "Turn off only if background work is slow, and not on battery.", Benchmark = BenchmarkKind.Cpu,
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff"), "auto", ("auto", "Windows decides", null), ("off", "Off", 1))
        };
        yield return new()
        {
            Id = "win.faststartup", Name = "Fast startup", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, Optional = true,
            Description = "Shutting down saves the Windows kernel and drivers to disk and reloads them at the next start, instead of starting clean. Restart always starts clean.",
            ExpectedImpact = "Off gives a clean start every time, which can cure driver and USB faults that survive a shutdown. Starting takes longer. No effect on speed afterwards.",
            DocUrl = Learn + "windows-hardware/drivers/kernel/distinguishing-fast-startup-from-wake-from-hibernation", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off if problems go away after Restart but not after Shut down, or if you dual-boot.",
            HardwareText = "Hibernation turned on", Hardware = _ => File.Exists(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "hiberfil.sys")) ? null : "Hibernation is off on this PC, so fast startup is not used.",
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled"), null, ("on", "On", 1), ("off", "Off", 0))
        };
        yield return new()
        {
            Id = "win.edge.background", Name = "Microsoft Edge running in the background", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.SignOut, Optional = true,
            Description = "Policies for startup boost and background apps, which keep Edge processes running while no Edge window is open. Edge will say it is managed by your organization.",
            ExpectedImpact = "Frees the memory those processes use. Edge opens a little slower.",
            DocUrl = Learn + "deployedge/microsoft-edge-policies/startupboostenabled", DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "Block if Edge is not your main browser.", Benchmark = BenchmarkKind.Background,
            HardwareText = "Microsoft Edge installed", Hardware = _ => Installed("Microsoft", "Edge", "Application", "msedge.exe") ? null : "Microsoft Edge is not installed.",
            Operation = Reg([Lm(@"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled"), Lm(@"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled")], null, ("user", "Set in Edge", [null, null]), ("blocked", "Blocked", [0, 0]))
        };
        yield return new()
        {
            Id = "win.update.drivers", Name = "Drivers from Windows Update", Category = Categories.Windows, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Optional = true,
            Description = "Policy that keeps drivers out of Windows quality updates. Security and feature updates still install. You must then update every driver yourself, including fixes for driver security problems.",
            ExpectedImpact = "Stops Windows from replacing a graphics or network driver you chose. No direct speed effect.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-update", DefaultKey = "included", RecommendedKey = "included", RecommendationNote = "Exclude only if Windows keeps replacing a driver you installed.",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate"), null, ("included", "Included", null), ("excluded", "Excluded", 1))
        };
    }

    /// <summary>Settings found in the reviewed iGust pack, new and existing. The Windows Tweaks page lists them first.</summary>
    public static readonly HashSet<string> PackIds =
    [
        "win.gamemode", "win.gamedvr.capture", "win.gamedvr.policy", "win.hags", "in.pointer", "win.animations", "win.transparency", "win.powerthrottling", "sto.trim",
        "priv.startsuggestions", "priv.diagnostics", "svc.sysmain", "svc.wsearch", "svc.diagtrack", "svc.mapsbroker", "svc.fax", "svc.retaildemo", "svc.wersvc", "svc.remoteregistry", "task.appraiser", "task.ceip",
        "win.hibernation", "win.notifications", "win.explorerstart", "win.errorreports", "sto.shortnames", "net.llmnr", "priv.websearch", "priv.location", "priv.activity", "priv.feedback",
        "svc.spooler", "svc.bthserv", "svc.pcasvc", "svc.wisvc", "svc.dmwappushservice", "task.autochk", "task.diskdiag"
    ];

    static IEnumerable<TweakDefinition> PackTweaks()
    {
        yield return new()
        {
            Id = "win.hibernation", Name = "Hibernation", Category = Categories.Windows, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Optional = true,
            Description = "Saves everything in memory to the drive and powers off. Windows keeps a file of several gigabytes (hiberfil.sys) ready for it.",
            ExpectedImpact = "Off frees that disk space. Fast startup and hybrid sleep stop working too, and a laptop can no longer save your work when the battery runs out. No effect on speed.",
            DocUrl = Learn + "troubleshoot/windows-client/setup-upgrade-and-drivers/disable-and-re-enable-hibernation", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off on a desktop that needs the disk space. Keep on for laptops.",
            HardwareText = "Firmware that supports hibernation", Operation = new HibernationOperation { Options = Opts(("on", "On"), ("off", "Off")) }
        };
        yield return new()
        {
            Id = "win.notifications", Name = "App notifications", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false, Restart = RestartNeed.SignOut, Optional = true,
            Description = "The main notifications switch from Settings. Off hides the pop-ups from every app, including security and calendar reminders.",
            ExpectedImpact = "No interruptions. No effect on frame rate.",
            DocUrl = "https://support.microsoft.com/en-us/windows/experience/notifications-and-do-not-disturb-in-windows", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Do Not Disturb is gentler: it silences pop-ups but keeps them in the notification center.",
            Operation = Reg(Cu(@"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled"), "on", ("on", "On", 1), ("off", "Off", 0))
        };
        yield return new()
        {
            Id = "win.explorerstart", Name = "Open File Explorer to This PC", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.SettingsUi, RequiresAdmin = false, Optional = true,
            Description = "New File Explorer windows show your drives instead of the Home page with recent files. The same choice as in Folder Options.",
            ExpectedImpact = "Saves a click if you mostly browse drives.",
            DocUrl = "https://support.microsoft.com/en-us/windows/experience/fileexplorer/file-explorer-in-windows", DefaultKey = "off", RecommendedKey = "off", RecommendationNote = "Personal preference.",
            Operation = Reg(Cu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo"), "off", ("on", "On", 1), ("off", "Off (Home)", 2))
        };
        yield return new()
        {
            Id = "win.errorreports", Name = "Windows error reports", Category = Categories.Windows, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Optional = true,
            Description = "After a crash, Windows collects details and can send them to Microsoft to look for a fix.",
            ExpectedImpact = "Off avoids a short burst of work after a crash. No effect otherwise, and crashes become harder to diagnose.",
            DocUrl = Learn + "windows/win32/wer/wer-settings", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Keep on if any game or app is crashing.",
            Operation = Reg(Lm(@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled"), "on", ("on", "On", 0), ("off", "Off", 1))
        };
        yield return new()
        {
            Id = "sto.shortnames", Name = "Short 8.3 file names", Category = Categories.Storage, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot, Optional = true,
            Description = "Windows can give each new file a second, DOS-style short name. Off stops this on every drive. Existing short names stay.",
            ExpectedImpact = "Faster creation of files in folders holding many thousands of them. Not noticeable in normal use or games.",
            DocUrl = Learn + "windows-server/administration/windows-commands/fsutil-8dot3name", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Some old installers need short names, so keep the default unless you know you do not.",
            Operation = Reg(Lm(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation"), "on", ("on", "Set per drive", 2), ("off", "Off", 1))
        };
        yield return new()
        {
            Id = "net.llmnr", Name = "Local name lookup (LLMNR)", Category = Categories.Network, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot, Optional = true,
            Description = "Policy for the older protocol that asks every device on the local network for a name that DNS does not know.",
            ExpectedImpact = "Off is a security improvement on shared networks. It does not change ping or speed.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-admx-dnsclient", DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off if you do not open older PCs or network drives by name.",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast"), null, ("on", "On", null), ("off", "Off", 0))
        };
        yield return new()
        {
            Id = "priv.websearch", Name = "Web results in Windows Search", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.SignOut, Optional = true,
            Description = "Policy that keeps searches from the Start menu on this PC instead of also sending them to Bing.",
            ExpectedImpact = "Only apps, files and settings appear. Some Windows versions and editions may ignore this policy.",
            DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off if you never search the web from Start.",
            Operation = Reg([Lm(@"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "ConnectedSearchUseWeb"), Lm(@"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "DisableWebSearch")], null, ("on", "Shown", [null, null]), ("off", "Hidden", [0, 1]))
        };
        yield return new()
        {
            Id = "priv.location", Name = "Location services", Category = Categories.Privacy, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot, Optional = true,
            Description = "Policy that turns location off for every app and user on this PC.",
            ExpectedImpact = "Privacy only. Weather, maps, automatic time zone and Find my device stop knowing where this PC is.",
            DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off on a desktop that never needs its location. While off, the switch in Settings is locked.",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation"), null, ("on", "User decides", null), ("off", "Off", 1))
        };
        yield return new()
        {
            Id = "priv.activity", Name = "Activity history", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot, Optional = true,
            Description = "Policy for the record Windows keeps of the apps and files you open.",
            ExpectedImpact = "Privacy only. No measurable effect on speed.",
            DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "on", RecommendationNote = "Turn off if you do not want this record.",
            Operation = Reg([Lm(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed"), Lm(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities"), Lm(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities")], null,
                ("on", "User decides", [null, null, null]), ("off", "Off", [0, 0, 0]))
        };
        yield return new()
        {
            Id = "priv.feedback", Name = "Windows feedback requests", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false,
            Description = "How often Windows asks for your opinion. Off is the same as 'Never' in Settings.",
            ExpectedImpact = "Fewer pop-ups. No effect on speed.", DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "off",
            Operation = Reg([Cu(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod"), Cu(@"Software\Microsoft\Siuf\Rules", "PeriodInNanoSeconds")], null, ("on", "Automatic", [null, null]), ("off", "Never", [0, 0]))
        };
    }

    /// <summary>Microsoft's own policies for the AI parts of Windows. The Debloater page shows them beside the Copilot app.</summary>
    static IEnumerable<TweakDefinition> AiTweaks()
    {
        const string ai = @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", paint = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", edge = @"SOFTWARE\Policies\Microsoft\Edge", doc = Learn + "windows/client-management/mdm/policy-csp-windowsai";
        yield return new()
        {
            Id = "ai.recall", Name = "Recall", Category = Categories.Ai, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, MinBuild = 26100, Restart = RestartNeed.Reboot, Optional = true,
            Description = "Recall regularly saves pictures of your screen so you can search them. It exists only on Copilot+ PCs. Blocking it uses two policies and makes Windows delete snapshots it already saved; undoing the change does not bring those back.",
            ExpectedImpact = "On a Copilot+ PC: no more background snapshots and the disk space they use. On other PCs: nothing changes.",
            DocUrl = doc, DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "Block if you never use Recall.", Benchmark = BenchmarkKind.Background,
            Operation = Reg([Lm(ai, "AllowRecallEnablement"), Lm(ai, "DisableAIDataAnalysis")], null, ("user", "You decide", [null, null]), ("blocked", "Blocked", [0, 1]))
        };
        yield return new()
        {
            Id = "ai.clicktodo", Name = "Click to Do", Category = Categories.Ai, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, MinBuild = 26100, Restart = RestartNeed.SignOut, Optional = true,
            Description = "Analyses what is on the screen and offers AI actions when you hold the Windows key and click.",
            ExpectedImpact = "Removes the overlay. No effect on frame rate.",
            DocUrl = doc, DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "Block if it opens by accident.",
            Operation = Reg(Lm(ai, "DisableClickToDo"), null, ("user", "You decide", null), ("blocked", "Blocked", 1))
        };
        yield return new()
        {
            Id = "ai.paint", Name = "AI tools in Paint", Category = Categories.Ai, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, MinBuild = 22621, Restart = RestartNeed.AppRestart, Optional = true,
            Description = "Cocreator, Image Creator and generative fill in the Paint app. Normal drawing tools stay.",
            ExpectedImpact = "A simpler Paint. No effect on speed.",
            DocUrl = doc, DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "Personal preference.",
            Operation = Reg([Lm(paint, "DisableCocreator"), Lm(paint, "DisableImageCreator"), Lm(paint, "DisableGenerativeFill")], null, ("user", "Available", [null, null, null]), ("blocked", "Blocked", [1, 1, 1]))
        };
        yield return new()
        {
            Id = "ai.edge", Name = "Copilot and sidebar in Edge", Category = Categories.Ai, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.AppRestart, Optional = true,
            Description = "Hides the Edge sidebar and the Copilot button in its toolbar. Edge will say it is managed by your organization.",
            ExpectedImpact = "A cleaner window and a little less memory while Edge is open.",
            DocUrl = Learn + "deployedge/microsoft-edge-browser-policies/hubssidebarenabled", DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "Block if you do not use them.",
            HardwareText = "Microsoft Edge installed", Hardware = _ => Installed("Microsoft", "Edge", "Application", "msedge.exe") ? null : "Microsoft Edge is not installed.",
            Operation = Reg([Lm(edge, "HubsSidebarEnabled"), Lm(edge, "Microsoft365CopilotChatIconEnabled")], null, ("user", "Set in Edge", [null, null]), ("blocked", "Hidden", [0, 0]))
        };
    }

    static IEnumerable<TweakDefinition> MoreTweaks()
    {
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", bar = @"Software\Microsoft\GameBar", ink = @"Software\Microsoft\InputPersonalization";
        TweakDefinition User(string id, string name, string cat, string desc, string impact, string doc, EvidenceQuality ev, string def, string note, ITweakOperation op, RestartNeed restart = RestartNeed.None) => new()
        {
            Id = id, Name = name, Category = cat, Description = desc, ExpectedImpact = impact, DocUrl = doc, Evidence = ev, Risk = RiskLevel.Low, RequiresAdmin = false, Optional = true, DefaultKey = def, RecommendedKey = def, RecommendationNote = note, Operation = op, Restart = restart
        };
        yield return User("win.autohdr", "Auto HDR", Categories.Gaming, "Converts the picture of DirectX 11 and 12 games without HDR support to HDR. Needs an HDR display with HDR turned on in Windows.",
            "Better highlights on an HDR display for a small GPU cost. Off saves that cost.", "https://support.microsoft.com/en-us/windows/hardware/display-graphics/use-auto-hdr-for-better-gaming-in-windows", EvidenceQuality.SettingsUi, "0", "Turn off if you prefer frame rate, or if colours look wrong.",
            new PackedStringOperation(@"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "AutoHDREnable", "0") { Options = Opts(("1", "On"), ("0", "Off")) }, RestartNeed.AppRestart);
        yield return User("win.gamebar.button", "Controller button opens Game Bar", Categories.Gaming, "Pressing the Xbox button on a controller opens Game Bar over the game.",
            "Off stops accidental overlays and focus loss in a game. No effect on frame rate.", "https://support.microsoft.com/en-us/windows/gaming", EvidenceQuality.SettingsUi, "on", "Turn off if Steam or a game uses the same button.",
            Reg(Cu(bar, "UseNexusForGameBarEnabled"), "on", ("on", "On", 1), ("off", "Off", 0)));
        yield return User("ui.taskbaranim", "Taskbar animations", Categories.Windows, "Fades and slides on the taskbar, as in Performance Options.",
            "A slightly snappier taskbar. No effect in games.", "https://support.microsoft.com/en-us/windows/tips-to-improve-pc-performance-in-windows-b3b3ef5b-5953-fb6a-2528-4bbed82fba96", EvidenceQuality.SettingsUi, "on", "Personal preference; turn off on low-end PCs.",
            Reg(Cu(adv, "TaskbarAnimations"), "on", ("on", "On", 1), ("off", "Off", 0)), RestartNeed.SignOut);
        yield return User("priv.tracklaunch", "App launch tracking", Categories.Privacy, "Windows counts which apps you open to sort Start and search results.",
            "Privacy only. Start no longer lists your most used apps.", ConnectionsDoc, EvidenceQuality.Documented, "on", "Turn off if you do not want this list.",
            Reg(Cu(adv, "Start_TrackProgs"), "on", ("on", "On", 1), ("off", "Off", 0)));
        yield return User("priv.recentdocs", "Recently opened files", Categories.Privacy, "Shows files you opened in Start, jump lists and File Explorer.",
            "Privacy only. Turning it off also clears the current lists.", ConnectionsDoc, EvidenceQuality.Documented, "on", "Turn off on a shared PC.",
            Reg(Cu(adv, "Start_TrackDocs"), "on", ("on", "On", 1), ("off", "Off", 0)));
        yield return User("priv.language", "Language list for websites", Categories.Privacy, "Lets websites read your list of languages to choose what to show.",
            "Privacy only. Some sites may open in another language.", ConnectionsDoc, EvidenceQuality.Documented, "on", "Personal preference.",
            Reg(Cu(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut"), "on", ("on", "Allowed", null), ("off", "Blocked", 1)));
        yield return User("priv.speech", "Online speech recognition", Categories.Privacy, "Sends your voice to Microsoft for dictation and apps that use Windows speech services.",
            "Privacy only. Off stops voice typing with Windows+H.", ConnectionsDoc, EvidenceQuality.Documented, "off", "Turn on only if you dictate.",
            Reg(Cu(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted"), "off", ("on", "On", 1), ("off", "Off", 0)));
        yield return User("priv.typing", "Learning from typing and handwriting", Categories.Privacy, "Windows collects words you type and write to build a personal dictionary.",
            "Privacy only. Typing suggestions get less personal.", ConnectionsDoc, EvidenceQuality.Documented, "on", "Turn off if you do not use typing suggestions.",
            Reg([Cu(ink, "RestrictImplicitTextCollection"), Cu(ink, "RestrictImplicitInkCollection")], "on", ("on", "On", [0, 0]), ("off", "Off", [1, 1])));
        yield return new()
        {
            Id = "win.storeupdates", Name = "Automatic Store app updates", Category = Categories.Windows, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Optional = true,
            Description = "Policy that stops the Microsoft Store from updating apps by itself. Windows Update is not affected. You must then update Store apps yourself, including security fixes.",
            ExpectedImpact = "No surprise app downloads while you play online. No effect on frame rate.",
            DocUrl = ConnectionsDoc, DefaultKey = "user", RecommendedKey = "user", RecommendationNote = "The background download limit is a safer way to keep games free of lag.",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload"), null, ("user", "On", null), ("blocked", "Off", 2))
        };
    }

    static IEnumerable<TweakDefinition> PrivacyTweaks()
    {
        const string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        yield return new()
        {
            Id = "priv.suggestedapps", Name = "Automatic promotional app installs", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false,
            Description = "Windows can silently install suggested Store apps for your account.",
            ExpectedImpact = "Stops unwanted apps returning. No direct speed effect.", DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "off",
            Operation = Reg(Cu(cdm, "SilentInstalledAppsEnabled"), "on", ("on", "Allowed", 1), ("off", "Blocked", 0))
        };
        yield return new()
        {
            Id = "priv.startsuggestions", Name = "Suggestions in Start", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false,
            Description = "Occasional app suggestions in the Start menu.", ExpectedImpact = "Cosmetic.", DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "off",
            Operation = Reg(Cu(cdm, "SystemPaneSuggestionsEnabled"), "on", ("on", "Shown", 1), ("off", "Hidden", 0))
        };
        yield return new()
        {
            Id = "priv.adid", Name = "Advertising ID", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false,
            Description = "Lets apps use a per-user identifier for personalised ads.", ExpectedImpact = "Privacy only.", DocUrl = ConnectionsDoc, DefaultKey = "on", RecommendedKey = "off",
            Operation = Reg(Cu(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"), "on", ("on", "On", 1), ("off", "Off", 0))
        };
        yield return new()
        {
            Id = "priv.diagnostics", Name = "Diagnostic data level", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot,
            Description = "Policy limiting Windows diagnostic data to the 'Required' level. Security updates are unaffected.", ExpectedImpact = "Slightly less background upload. Mostly a privacy choice.",
            DocUrl = Learn + "windows/privacy/configure-windows-diagnostic-data-in-your-organization", DefaultKey = "user", RecommendedKey = "required", Benchmark = BenchmarkKind.Background,
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"), null, ("user", "User decides", null), ("required", "Required only", 1))
        };
        yield return new()
        {
            Id = "priv.searchhighlights", Name = "Search highlights", Category = Categories.Privacy, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.SignOut,
            Description = "Policy for the daily pictures and trending content that Windows downloads into the search box and search window.", ExpectedImpact = "A calmer search window with less online content. Local search is unaffected.",
            DocUrl = Learn + "windows/client-management/mdm/policy-csp-search", DefaultKey = "on", RecommendedKey = "off",
            Operation = Reg(Lm(@"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "EnableDynamicContentInWSB"), null, ("on", "Shown", null), ("off", "Hidden", 0))
        };
    }

    static readonly Guid Disk = new("0012ee47-9041-4b5d-9b77-535fba8b1442"), Usb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    static readonly Guid Cpu = new("54533251-82be-4824-96c1-47b60b740d00");

    static TweakDefinition Pow(string id, string name, string desc, string impact, string doc, Guid sub, string setting, string def, string rec, RiskLevel risk, EvidenceQuality ev,
        (string Key, string Label, uint Value)[] o, string note = "", BenchmarkKind bench = BenchmarkKind.Cpu, Func<HardwareInfo, string?>? hardware = null, string hwText = "Any", string[]? conflicts = null) => new()
    {
        Id = id, Name = name, Category = Categories.Power, Description = desc + " Applies to the active power plan while plugged in.", ExpectedImpact = impact, DocUrl = PowerDoc + doc, Risk = risk, Evidence = ev,
        DefaultKey = def, RecommendedKey = rec, RecommendationNote = note, Benchmark = bench, Hardware = hardware, HardwareText = hwText, Conflicts = conflicts ?? [],
        Operation = new PowerOperation(sub, new Guid(setting), o.ToDictionary(x => x.Key, x => x.Value)) { Options = o.Select(x => new TweakOption(x.Key, x.Label)).ToArray() }
    };

    static IEnumerable<TweakDefinition> PowerTweaks(HardwareInfo hw)
    {
        Func<HardwareInfo, string?> hybrid = h => h.Cpu.IsHybrid ? null : "Only for CPUs with performance and efficiency cores.";
        // Windows can briefly report no plans at all; that must not take the whole catalog down.
        var schemes = Native.Power.Schemes(); var usual = (schemes.Any(s => s.Id == Native.Power.Balanced) ? Native.Power.Balanced : schemes.FirstOrDefault()?.Id ?? Native.Power.Balanced).ToString();
        yield return new()
        {
            Id = "pow.plan", Name = "Active power plan", Category = Categories.Power, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Documented, RequiresAdmin = false,
            Description = "Selects one of the power plans installed on this PC.",
            ExpectedImpact = "High performance keeps clocks up and cores awake. On modern CPUs, Balanced is usually within 1-2% in games and cooler at idle.",
            DocUrl = PowerDoc + "configure-processor-power-management-options", Benchmark = BenchmarkKind.Cpu,
            DefaultKey = usual, RecommendedKey = usual,
            RecommendationNote = "Use Gaming Mode to switch to a performance plan only while a game runs.",
            Operation = new PowerPlanOperation { Options = new LiveOptions(() => Native.Power.Schemes().Select(s => new TweakOption(s.Id.ToString(), s.Name)).ToArray()) }
        };
        yield return Pow("pow.min", "Minimum processor state", "Lowest clock the CPU may drop to when idle.", "100% removes clock ramp-up delay but adds idle heat. Little effect on CPUs that manage their own clocks (Speed Shift, CPPC).",
            "configure-processor-power-management-options", Cpu, "893dee8e-2bef-41e0-89c6-b55d0929964c", "5", "5", RiskLevel.Low, EvidenceQuality.Situational, [("5", "5%", 5), ("50", "50%", 50), ("100", "100%", 100)]);
        yield return Pow("pow.max", "Maximum processor state", "Highest clock the CPU may use. 99% disables turbo boost, which lowers heat and noise.", "Anything below 100% costs performance. Useful for a silent profile only.",
            "configure-processor-power-management-options", Cpu, "bc5038f7-23e0-4960-96da-33abaf5935ec", "100", "100", RiskLevel.Low, EvidenceQuality.Documented, [("100", "100%", 100), ("99", "99% (no boost)", 99), ("80", "80%", 80)]);
        yield return Pow("pow.boost", "Processor boost mode", "How eagerly Windows requests turbo clocks above base frequency.", "Aggressive reaches top clocks sooner. Disabled runs much cooler and slower.",
            "options-for-perf-state-engine-perfboostmode", Cpu, "be337238-0d82-4146-a960-4f3749d470c7", "2", "2", RiskLevel.Medium, EvidenceQuality.Documented,
            [("0", "Disabled", 0), ("1", "Enabled", 1), ("2", "Aggressive", 2), ("3", "Efficient enabled", 3), ("4", "Efficient aggressive", 4)]);
        (string, string, uint)[] epp = [("0", "0 (performance)", 0), ("25", "25", 25), ("33", "33 (Balanced default)", 33), ("50", "50", 50), ("80", "80 (efficiency)", 80)];
        yield return Pow("pow.epp", "Energy performance preference", "Hint to the CPU's own clock control: 0 favours speed, 100 favours efficiency.", "Lower values raise clocks faster under light, bursty load.",
            "options-for-perf-state-engine-perfenergypreference", Cpu, "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", "33", "25", RiskLevel.Low, EvidenceQuality.Situational, epp, "Compare 0 and 25 for latency-sensitive games.");
        yield return Pow("pow.epp1", "Energy performance preference (P-cores)", "The same hint for the higher-performance core class.", "Lower values raise P-core clocks faster.",
            "options-for-perf-state-engine-perfenergypreference", Cpu, "36687f9e-e3a5-4dbf-b1dc-15eb381c6864", "33", "25", RiskLevel.Low, EvidenceQuality.Situational, epp, hardware: hybrid, hwText: "Hybrid CPU");
        // AMD parks the slower chiplet of these CPUs during games; forcing it awake costs frames.
        var unparked = hw.Cpu.ParkingManaged ? "10" : "100"; var managedNote = hw.Cpu.ParkingManaged ? "Keep parking on: AMD's chipset driver uses it to hold games on one chiplet of this CPU." : "";
        (string, string, uint)[] park = [("0", "0%", 0), ("10", "10%", 10), ("50", "50%", 50), ("100", "100% (parking off)", 100)];
        yield return Pow("pow.parking", "Core parking: minimum unparked cores", "Percentage of cores Windows keeps awake. 100% disables parking.", "Can smooth frame times in games that spread work across threads. Raises idle power.",
            "options-for-core-parking-cpmincores", Cpu, "0cc5b647-c1df-4637-891a-dec35c318583", "10", unparked, RiskLevel.Low, EvidenceQuality.Situational, park, managedNote);
        yield return Pow("pow.parking1", "Core parking: P-cores", "The same setting for the higher-performance core class.", "Keeps P-cores ready for the game's main thread.",
            "options-for-core-parking-cpmincores", Cpu, "0cc5b647-c1df-4637-891a-dec35c318584", "10", unparked, RiskLevel.Low, EvidenceQuality.Situational, park, managedNote, hardware: hybrid, hwText: "Hybrid CPU");
        yield return Pow("pow.hetero", "Hybrid thread scheduling policy", "Which core class Windows prefers for normal threads.", "'Automatic' lets Windows and the CPU's own hints decide (Thread Director on Intel). Forcing P-cores can help a few older games and hurt others.",
            "configuration-for-hetero-power-scheduling-schedulingpolicy", Cpu, "93b8b6dc-0698-4d1c-9ee4-0644e900c85d", "5", "5", RiskLevel.Medium, EvidenceQuality.Situational,
            [("5", "Automatic", 5), ("2", "Prefer performance cores", 2), ("1", "Performance cores only", 1), ("4", "Prefer efficiency cores", 4)], hardware: hybrid, hwText: "Hybrid CPU");
        yield return Pow("pow.aspm", "PCI Express link power management", "Lets idle PCIe links enter low-power states (ASPM).", "Off removes link wake-up time (microseconds). Saves power when on.",
            "pci-express-settings-link-state-power-management", new("501a4d13-42af-4429-9fd1-a8218c268e20"), "ee12f906-d277-404b-b6da-e5fa1a576df5", "1", hw.IsLaptop ? "1" : "0", RiskLevel.Low, EvidenceQuality.Situational,
            [("0", "Off", 0), ("1", "Moderate savings", 1), ("2", "Maximum savings", 2)], bench: BenchmarkKind.Storage);
        yield return Pow("pow.usb", "USB selective suspend", "Lets Windows suspend idle USB devices.", "Off can fix dropouts from USB audio, Wi-Fi adapters or controllers. No effect on frame rate.",
            "configure-processor-power-management-options", new("2a737441-1930-4402-8d77-b2bebba308a3"), "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", "on",
            hw.Nics.Any(n => n is { Wireless: true, Up: true } && n.PnpId.StartsWith("USB")) ? "off" : "on", RiskLevel.Low, EvidenceQuality.Documented, [("on", "On", 1), ("off", "Off", 0)],
            hw.Nics.Any(n => n is { Wireless: true, Up: true } && n.PnpId.StartsWith("USB")) ? "This PC is online through a USB Wi-Fi adapter, which suspend can interrupt." : "", BenchmarkKind.Latency)
            with { DocUrl = Learn + "windows-hardware/drivers/usbcon/usb-selective-suspend" };
        yield return Pow("pow.disk", "Turn off hard disk after", "Idle time before Windows spins down hard disks.", "Never avoids multi-second stalls when a parked hard disk wakes up.",
            "disk-settings-disk-idle-timeout", new("0012ee47-9041-4b5d-9b77-535fba8b1442"), "6738e2c4-e8a5-4a42-b16a-e040e769756e", "1200", hw.HasHdd ? "0" : "1200", RiskLevel.Low, EvidenceQuality.Documented,
            [("0", "Never", 0), ("1200", "20 minutes", 1200), ("3600", "60 minutes", 3600)], bench: BenchmarkKind.Storage, hardware: h => h.HasHdd ? null : "No hard disk found.", hwText: "Hard disk");
        (string, string, uint)[] hint = [("50", "50% (default)", 50), ("100", "100%", 100)];
        yield return Pow("pow.inputwake", "Cores woken by input", "Share of cores Windows wakes when it detects input such as a mouse click or key press.", "100% has every core ready when you act, without keeping cores awake all the time. No effect if core parking is already off.",
            "options-for-core-parking-cplatencyhintunpark", Cpu, "616cdaa5-695e-4545-97ad-97dc2d1bdd88", "50", "50", RiskLevel.Low, EvidenceQuality.Situational, hint, "Try 100% if you leave core parking on.", BenchmarkKind.None) with { Optional = true };
        yield return Pow("pow.inputwake1", "Cores woken by input (P-cores)", "The same setting for the higher-performance core class.", "100% has every P-core ready when you act.",
            "options-for-core-parking-cplatencyhintunpark", Cpu, "616cdaa5-695e-4545-97ad-97dc2d1bdd89", "50", "50", RiskLevel.Low, EvidenceQuality.Situational, hint, "Try 100% if you leave core parking on.", BenchmarkKind.None, hybrid, "Hybrid CPU") with { Optional = true };
        yield return Pow("pow.idle", "Processor idle states", "Idle cores enter sleep states and need a moment to wake. Turning this off keeps every core running at all times. Microsoft documents it for real-time devices, not for everyday PCs.", "Off removes the microseconds a core needs to wake. The CPU runs much hotter and uses far more power, Task Manager shows 100%, and boost clocks can drop, which may lower frame rates.",
            "", Cpu, "5d76a2ca-e8c0-402f-a133-2158492d58ad", "on", "on", RiskLevel.Medium, EvidenceQuality.Situational, [("on", "On", 0), ("off", "Off (always awake)", 1)], "Leave on. Turn off only for a short test with good cooling, and never on a laptop.", BenchmarkKind.Cpu,
            h => h.IsLaptop ? "Not offered on laptops because of heat." : null, "Desktop PC") with { DocUrl = Learn + "windows/iot/iot-enterprise/soft-real-time/soft-real-time-device", Optional = true };
        const string storageDoc = Learn + "windows-hardware/design/component-guidelines/power-management-for-storage-hardware-devices-";
        yield return Pow("pow.nvme", "NVMe idle latency tolerance", "How slow a wake-up Windows accepts when it lets an idle NVMe SSD enter a sleep state. 0 is the documented value for performance plans.", "0 keeps the drive ready, which can remove tiny pauses after idle moments. No effect on sustained speed. The SSD idles warmer.",
            "", Disk, "fc95af4d-40e7-4b6d-835a-56d131dbc80e", "15", "15", RiskLevel.Low, EvidenceQuality.Situational, [("0", "0 ms (stay ready)", 0), ("15", "15 ms (Balanced default)", 15), ("100", "100 ms (save power)", 100)],
            "Try 0 if the PC hesitates after short pauses, then compare.", BenchmarkKind.Storage, h => h.Disks.Any(d => d.Bus == "NVMe") ? null : "No NVMe drive found.", "NVMe SSD") with { DocUrl = storageDoc + "nvme", Optional = true };
        yield return Pow("pow.sata", "SATA link power management", "Lets the link to an idle SATA drive sleep. The host (HIPM) or the drive (DIPM) can start it.", "Active keeps the link awake, which can cure short freezes with some SATA SSDs. Uses slightly more power.",
            "", Disk, "0b2d69d7-a2a1-449c-9680-f91c70521c60", "1", "1", RiskLevel.Low, EvidenceQuality.Situational, [("0", "Active (no sleep)", 0), ("1", "HIPM (Balanced default)", 1), ("2", "HIPM + DIPM", 2)],
            "Choose Active if a SATA drive freezes for a moment.", BenchmarkKind.Storage, h => h.Disks.Any(d => d.Bus == "SATA") ? null : "No SATA drive found.", "SATA drive") with { DocUrl = storageDoc + "sata", Optional = true };
        yield return Pow("pow.usb3", "USB 3 link power management", "Lets idle USB 3 links enter low-power states (U1 and U2).", "Off can fix dropouts from USB 3 capture cards, drives and headsets. No effect on mice and keyboards, which use USB 2.",
            "", Usb, "d4e98f31-5ffe-4ce1-be31-1b38b384c009", "2", "2", RiskLevel.Low, EvidenceQuality.Situational, [("0", "Off", 0), ("1", "Minimum savings", 1), ("2", "Moderate savings", 2), ("3", "Maximum savings", 3)],
            "Turn off only if a USB 3 device drops out.", BenchmarkKind.None) with { DocUrl = Learn + "windows-hardware/drivers/usbcon/usb-3-0-lpm-mechanism-", Optional = true };
        yield return Pow("pow.wifi", "Wi-Fi adapter power saving", "How much the Wi-Fi adapter may sleep between packets.", "Maximum performance avoids delays while the adapter wakes up. Any other value can add ping spikes.",
            "", new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1"), "12bbebe6-58d6-4636-95bb-3217ef867c1a", "0", "0", RiskLevel.Low, EvidenceQuality.Documented, [("0", "Maximum performance", 0), ("1", "Low savings", 1), ("2", "Medium savings", 2), ("3", "Maximum savings", 3)],
            bench: BenchmarkKind.Latency, hardware: h => h.Nics.Any(n => n.Wireless) ? null : "No Wi-Fi adapter found.", hwText: "Wi-Fi adapter") with { DocUrl = "https://www.intel.com/content/www/us/en/support/articles/000005879/network-and-i-o/wireless.html" };
        yield return Pow("pow.cooling", "System cooling policy", "What Windows does first when the PC gets warm. Active speeds up the fans; Passive slows the CPU.", "Active keeps clocks up at the cost of fan noise. Matters mostly on laptops; many desktops control fans in firmware.",
            "", Cpu, "94d3a615-a899-4ac5-ae2b-e4d8f634367f", "1", "1", RiskLevel.Low, EvidenceQuality.Documented, [("1", "Active (fans first)", 1), ("0", "Passive (slow down first)", 0)]) with { DocUrl = Learn + "windows-hardware/drivers/kernel/passive-and-active-cooling-modes" };
    }

    static IEnumerable<TweakDefinition> MemoryTweaks(HardwareInfo hw)
    {
        var mb = Math.Clamp((int)(hw.TotalRam >> 20), 4096, 32768);
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        yield return new()
        {
            Id = "mem.pagefile", Name = "Page file", Category = Categories.Memory, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot,
            Description = "Backing store for committed memory. APEX never offers 'no page file': many games reserve far more memory than they use and crash without one.",
            ExpectedImpact = "A fixed size avoids growth pauses under heavy commit. Otherwise no speed difference.",
            DocUrl = Learn + "troubleshoot/windows-client/performance/introduction-to-the-page-file", DefaultKey = "auto", RecommendedKey = "auto",
            Operation = new RegistryOperation
            {
                Items = [Lm(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", RegistryValueKind.MultiString)],
                StringPattern = new Regex(@"^([A-Za-z?]:\\pagefile\.sys( \d{1,7} \d{1,7})?)(\|[A-Za-z?]:\\pagefile\.sys( \d{1,7} \d{1,7})?)*$", RegexOptions.IgnoreCase),
                Options = Opts(("auto", "System managed"), ("fixed", $"Fixed {mb / 1024} GB on {drive[..2]}")),
                Values = new() { ["auto"] = [new[] { @"?:\pagefile.sys" }], ["fixed"] = [new[] { $@"{drive}pagefile.sys {mb} {mb}" }] }
            }
        };
        yield return new()
        {
            Id = "mem.compression", Name = "Memory compression", Category = Categories.Memory, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Situational, Restart = RestartNeed.Reboot,
            Description = "Compresses rarely used pages in RAM instead of writing them to disk.",
            ExpectedImpact = "Keep on with 16 GB or less. With plenty of free RAM it hardly runs, so turning it off changes little.",
            DocUrl = Learn + "powershell/module/mmagent/disable-mmagent", DefaultKey = "on", RecommendedKey = "on",
            Operation = new MemoryCompressionOperation { Options = Opts(("on", "On"), ("off", "Off")) }
        };
    }

    static IEnumerable<TweakDefinition> TcpTweaks()
    {
        const string cls = "MSFT_NetTCPSetting", inet = "SettingName='Internet'", tcpDoc = "powershell/module/nettcpip/set-nettcpsetting";
        TweakDefinition Tcp(string id, string name, string desc, string impact, string doc, string c, string? f, string prop, string[] cmd, Dictionary<string, int> v, (string, string)[] o, string def, string rec, RiskLevel risk, EvidenceQuality ev, string note = "") => new()
        {
            Id = id, Name = name, Category = Categories.Network, Description = desc, ExpectedImpact = impact, DocUrl = doc.StartsWith("http") ? doc : Learn + doc, Risk = risk, Evidence = ev, DefaultKey = def, RecommendedKey = rec, RecommendationNote = note,
            Benchmark = BenchmarkKind.Bufferbloat, Operation = new TcpOperation(c, f, prop, cmd, v) { Options = Opts(o) }
        };
        yield return Tcp("net.tcp.autotuning", "TCP receive window auto-tuning", "Grows the TCP receive window to match your connection. Disabling it caps downloads on fast links and is a common mistake in tweak guides.",
            "Normal gives full download speed. 'Highly restricted' can trade throughput for lower latency under load.", "troubleshoot/windows-server/networking/overview-of-tcpip-performance", cls, inet, "AutoTuningLevelLocal",
            ["int", "tcp", "set", "global", "autotuninglevel="], new() { ["disabled"] = 0, ["highlyrestricted"] = 1, ["restricted"] = 2, ["normal"] = 3, ["experimental"] = 4 },
            [("normal", "Normal"), ("restricted", "Restricted"), ("highlyrestricted", "Highly restricted"), ("disabled", "Disabled")], "normal", "normal", RiskLevel.Low, EvidenceQuality.Documented);
        yield return new()
        {
            Id = "net.tcp.congestion", Name = "TCP congestion control", Category = Categories.Network, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Situational, MinBuild = 22000,
            Description = "Algorithm that decides how fast TCP uploads ramp up. BBRv2 paces by measured bandwidth instead of filling queues. Some builds have had problems with BBR2 and local connections.",
            ExpectedImpact = "Affects this PC's TCP uploads only. BBR2 can lower latency while uploading. Most game traffic is UDP and is not affected.",
            DocUrl = Learn + tcpDoc, DefaultKey = "cubic", RecommendedKey = "cubic", RecommendationNote = "Try BBR2 if the bufferbloat test shows high upload latency, then compare.", Benchmark = BenchmarkKind.Bufferbloat,
            Operation = new CongestionOperation { Options = Opts(("cubic", "CUBIC"), ("bbr2", "BBRv2"), ("newreno", "New Reno")) }
        };
        yield return Tcp("net.tcp.ecn", "Explicit Congestion Notification", "Lets routers signal congestion by marking packets instead of dropping them.", "Helps only when your router runs an ECN-aware queue such as CAKE or FQ-CoDel. A few old devices mishandle it.",
            "https://www.rfc-editor.org/rfc/rfc3168", cls, inet, "EcnCapability", ["int", "tcp", "set", "global", "ecncapability="], new() { ["disabled"] = 0, ["enabled"] = 1 }, [("disabled", "Off"), ("enabled", "On")], "disabled", "disabled", RiskLevel.Medium, EvidenceQuality.Situational,
            "Turn on if your router runs CAKE or FQ-CoDel with ECN.");
        yield return Tcp("net.tcp.timestamps", "TCP timestamps", "RFC 1323 timestamps improve round-trip estimates and cost 12 bytes per packet.", "Not measurable on home connections.", tcpDoc, cls, inet, "Timestamps",
            ["int", "tcp", "set", "global", "timestamps="], new() { ["disabled"] = 0, ["enabled"] = 1, ["allowed"] = 2 }, [("allowed", "Allowed"), ("enabled", "On"), ("disabled", "Off")], "allowed", "allowed", RiskLevel.Low, EvidenceQuality.Situational);
        yield return Tcp("net.rss", "Receive Side Scaling (global)", "Spreads network interrupt processing over several cores.", "Should stay on. Off can bottleneck fast links on one core.", TuningDoc, "MSFT_NetOffloadGlobalSetting", null, "ReceiveSideScaling",
            ["int", "tcp", "set", "global", "rss="], new() { ["disabled"] = 0, ["enabled"] = 1 }, [("enabled", "On"), ("disabled", "Off")], "enabled", "enabled", RiskLevel.Low, EvidenceQuality.Documented);
        yield return Tcp("net.rsc", "Receive Segment Coalescing (global)", "Merges incoming TCP segments to save CPU time.", "On lowers CPU use for downloads. Off can shave microseconds from TCP receive latency; UDP games are unaffected.", TuningDoc, "MSFT_NetOffloadGlobalSetting", null, "ReceiveSegmentCoalescing",
            ["int", "tcp", "set", "global", "rsc="], new() { ["disabled"] = 0, ["enabled"] = 1 }, [("enabled", "On"), ("disabled", "Off")], "enabled", "enabled", RiskLevel.Low, EvidenceQuality.Situational);
    }

    /// <summary>Driver properties worth exposing. Values offered are only those the installed driver lists as valid.</summary>
    static readonly (string Keyword, string Slug, string Name, string Desc, string Impact, string? Gaming, RiskLevel Risk, string Doc)[] NicKeywords =
    [
        ("*InterruptModeration", "im", "Interrupt moderation", "Groups packets before interrupting the CPU.", "Off lowers receive latency by tens of microseconds and raises CPU use. Can cost frames when CPU-limited.", null, RiskLevel.Medium, Learn + "windows-hardware/drivers/network/interrupt-moderation"),
        ("*EEE", "eee", "Energy Efficient Ethernet", "Lets the link sleep between packets (802.3az).", "Off avoids wake-up delay and fixes link drops with some switches.", "0", RiskLevel.Low, Learn + "windows-hardware/drivers/network/standardized-inf-keywords-for-power-management"),
        ("EnableGreenEthernet", "green", "Green Ethernet", "Vendor power saving that lowers signal strength on short cables.", "Off can fix unstable links.", "0", RiskLevel.Low, NicDoc),
        ("PowerSavingMode", "psm", "Adapter power saving mode", "Vendor idle power saving.", "Off avoids wake-up delay after idle periods.", "0", RiskLevel.Low, NicDoc),
        ("*SelectiveSuspend", "ss", "Selective suspend", "Lets Windows suspend an idle USB network adapter.", "Off avoids wake-up delay and dropouts after idle periods.", "0", RiskLevel.Low, Learn + "windows-hardware/drivers/network/standardized-inf-keywords-for-ndis-selective-suspend"),
        ("*FlowControl", "flow", "Flow control", "Ethernet pause frames, which let either end stop the other from sending.", "Off can prevent one busy device from stalling the link, at the risk of drops.", null, RiskLevel.Medium, NicDoc),
        ("*RSS", "rss", "Receive Side Scaling", "Spreads receive processing over several cores.", "Keep on.", "1", RiskLevel.Low, Learn + "windows-hardware/drivers/network/standardized-inf-keywords-for-rss"),
        ("*LsoV2IPv4", "lso4", "Large Send Offload (IPv4)", "The adapter splits large TCP sends.", "Saves CPU on uploads. Turn off only if you measure a problem.", "1", RiskLevel.Low, TuningDoc),
        ("*LsoV2IPv6", "lso6", "Large Send Offload (IPv6)", "The adapter splits large TCP sends.", "Saves CPU on uploads. Turn off only if you measure a problem.", "1", RiskLevel.Low, TuningDoc),
        ("*RscIPv4", "rsc4", "Receive Segment Coalescing (IPv4)", "The adapter merges incoming TCP segments.", "Saves CPU on downloads; no effect on UDP games.", "1", RiskLevel.Low, TuningDoc),
        ("*RscIPv6", "rsc6", "Receive Segment Coalescing (IPv6)", "The adapter merges incoming TCP segments.", "Saves CPU on downloads; no effect on UDP games.", "1", RiskLevel.Low, TuningDoc),
        ("*UdpRsc", "uro", "UDP receive offload (URO)", "The adapter merges incoming UDP packets of one connection.", "Saves CPU on fast UDP downloads. Off hands each packet to Windows separately; a gain in games is unproven, so compare.", null, RiskLevel.Low, Learn + "windows-hardware/drivers/network/udp-rsc-offload"),
        ("*UDPChecksumOffloadIPv4", "udpck", "UDP checksum offload (IPv4)", "The adapter computes UDP checksums.", "Keep on; turning it off moves work to the CPU.", "3", RiskLevel.Low, TuningDoc),
        ("*TCPChecksumOffloadIPv4", "tcpck", "TCP checksum offload (IPv4)", "The adapter computes TCP checksums.", "Keep on; other offloads depend on it.", "3", RiskLevel.Low, TuningDoc),
        ("*ReceiveBuffers", "rxbuf", "Receive buffers", "Memory for incoming packets.", "More buffers prevent drops in bursts. No latency cost in normal use.", null, RiskLevel.Low, TuningDoc),
        ("*TransmitBuffers", "txbuf", "Transmit buffers", "Memory for outgoing packets.", "Raise only if uploads are limited by the adapter.", null, RiskLevel.Low, TuningDoc),
    ];

    public static readonly Dictionary<string, (string Name, string[] Servers)> DnsProviders = new()
    {
        ["cloudflare"] = ("Cloudflare", ["1.1.1.1", "1.0.0.1"]), ["google"] = ("Google", ["8.8.8.8", "8.8.4.4"]),
        ["quad9"] = ("Quad9", ["9.9.9.9", "149.112.112.112"]), ["opendns"] = ("OpenDNS", ["208.67.222.222", "208.67.220.220"])
    };

    static IEnumerable<TweakDefinition> NicTweaks(HardwareInfo hw)
    {
        List<(string Id, string Keyword, string? Default, string[] Valid, string[] Labels, string Current, string? Min, string? Max)> props;
        try
        {
            props = HardwareDetector.Query("SELECT * FROM MSFT_NetAdapterAdvancedPropertySettingData", m => (HardwareDetector.S(m, "InstanceID"), HardwareDetector.S(m, "RegistryKeyword"), m["DefaultRegistryValue"] as string,
                m["ValidRegistryValues"] as string[] ?? [], m["ValidDisplayValues"] as string[] ?? [], (m["RegistryValue"] as string[])?.FirstOrDefault() ?? "",
                m["NumericParameterMinValue"]?.ToString(), m["NumericParameterMaxValue"]?.ToString()), @"root\StandardCimv2");
        }
        catch (Exception e) { Log.Error("nic properties", e); props = []; }

        foreach (var nic in hw.Nics)
        {
            var tag = nic.Id.ToString("N")[..8];
            foreach (var k in NicKeywords)
            {
                var p = props.FirstOrDefault(x => x.Keyword == k.Keyword && x.Id.Contains(nic.Id.ToString(), StringComparison.OrdinalIgnoreCase));
                if (p.Keyword is null || p.Default is null) continue;
                var valid = p.Valid;
                var labels = p.Labels;
                if (valid.Length == 0 && int.TryParse(p.Min, out var min) && int.TryParse(p.Max, out var max) && int.TryParse(p.Default, out var def) && max > 0)
                {
                    valid = new[] { min, def, max }.Where(v => v >= min && v <= max).Distinct().Order().Select(v => v.ToString()).ToArray();
                    labels = valid;
                }
                if (valid.Length < 2 || !valid.Contains(p.Default)) continue;
                yield return new()
                {
                    Id = $"net.nic.{tag}.{k.Slug}", Name = $"{k.Name} ({nic.Name})", Category = Categories.Network, Dynamic = true, Description = $"{k.Desc} Adapter: {nic.Description}. The adapter restarts, so the connection drops for a few seconds.",
                    ExpectedImpact = k.Impact, Risk = k.Risk, Evidence = EvidenceQuality.Situational, DocUrl = k.Doc, DefaultKey = p.Default,
                    RecommendedKey = k.Gaming is { } g && valid.Contains(g) ? g : p.Default, Restart = RestartNeed.AdapterRestart, Benchmark = BenchmarkKind.Latency, HardwareText = nic.Description,
                    Operation = new NicPropertyOperation(nic.Id, k.Keyword, valid) { Options = valid.Select((v, i) => new TweakOption(v, i < labels.Length ? labels[i] : v)).ToArray() }
                };
            }
            yield return new()
            {
                Id = $"net.dns.{tag}", Name = $"DNS servers ({nic.Name})", Category = Categories.Network, Dynamic = true, Risk = RiskLevel.Low, Evidence = EvidenceQuality.Situational,
                Description = "IPv4 DNS servers for this adapter. DNS turns names into addresses before a connection starts. If your network also provides IPv6 DNS, Windows may still use that.",
                ExpectedImpact = "Faster lookups can speed up opening pages and matchmaking screens. It does not change in-game ping.", DocUrl = "https://www.rfc-editor.org/rfc/rfc1034",
                DefaultKey = "dhcp", RecommendedKey = "dhcp", MeasureFirst = true, RecommendationNote = "Run the DNS benchmark to see which responds fastest from here.", HardwareText = nic.Description,
                Operation = new DnsOperation(nic.Id, nic.Index, DnsProviders.ToDictionary(d => d.Key, d => d.Value.Servers))
                { Options = [new("dhcp", "Automatic (router)"), .. DnsProviders.Select(d => new TweakOption(d.Key, $"{d.Value.Name} ({d.Value.Servers[0]})"))] }
            };
            yield return new()
            {
                Id = $"net.mtu.{tag}", Name = $"MTU ({nic.Name})", Category = Categories.Network, Dynamic = true, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Documented,
                Description = "Largest packet this adapter sends. Match it to the path MTU found by the MTU test, for example 1492 on PPPoE.",
                ExpectedImpact = "Fixes stalls and fragmentation when the path is smaller than 1500. Lowering it otherwise only adds overhead.", DocUrl = Learn + "troubleshoot/windows-server/networking/overview-of-tcpip-performance",
                DefaultKey = "1500", RecommendedKey = "1500", MeasureFirst = true, RecommendationNote = "Use the MTU test: if it reports less than 1500, choose the closest lower value.", Benchmark = BenchmarkKind.Latency, HardwareText = nic.Description,
                Operation = new MtuOperation(nic.Id, nic.Index) { Options = Opts(("1500", "1500"), ("1492", "1492 (PPPoE)"), ("1472", "1472"), ("1452", "1452"), ("1420", "1420 (VPN)"), ("1400", "1400")) }
            };
            yield return new()
            {
                Id = $"net.ack.{tag}", Name = $"TCP delayed acknowledgment ({nic.Name})", Category = Categories.Network, Dynamic = true, Risk = RiskLevel.Medium, Evidence = EvidenceQuality.Situational, Restart = RestartNeed.Reboot,
                Description = "Acknowledge every TCP segment immediately instead of every second one.", ExpectedImpact = "Can help the few games that use TCP for gameplay. No effect on UDP games; adds upstream packets.",
                DocUrl = Learn + "troubleshoot/windows-server/networking/registry-entry-control-tcp-acknowledgment-behavior", DefaultKey = "default", RecommendedKey = "default", Benchmark = BenchmarkKind.Latency, HardwareText = nic.Description,
                Operation = Reg(Lm($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{nic.Id:B}", "TcpAckFrequency"), "default", ("default", "Windows default (2)", null), ("1", "Every segment", 1))
            };
        }
    }

    static IEnumerable<TweakDefinition> ServiceTweaks(HardwareInfo hw)
    {
        TweakDefinition Svc(string service, string name, string desc, string impact, string def, string rec, RiskLevel risk, string note = "") => new()
        {
            Id = "svc." + service.ToLowerInvariant(), Name = name, Category = Categories.Services, Description = desc, ExpectedImpact = impact, Risk = risk, Evidence = EvidenceQuality.Situational, DocUrl = ServicesDoc,
            DefaultKey = def, RecommendedKey = rec, RecommendationNote = note, Benchmark = BenchmarkKind.Background,
            Operation = new ServiceOperation(service) { Options = Opts(("auto", "Automatic"), ("delayed", "Automatic (delayed)"), ("manual", "Manual"), ("disabled", "Disabled")) }
        };
        yield return Svc("SysMain", "SysMain (Superfetch)", "Preloads apps you use often and manages memory compression.", "Helps hard disks most. On an SSD, disabling it rarely changes anything measurable.", "auto", "auto", RiskLevel.Medium,
            hw.HasHdd ? "This PC has a hard disk, so keep it on." : "");
        yield return Svc("WSearch", "Windows Search indexing", "Indexes files for fast Start and Explorer searches.", "Disabling saves background disk and CPU time; searches become slow.", "delayed", "delayed", RiskLevel.Medium);
        yield return Svc("DiagTrack", "Connected User Experiences and Telemetry", "Uploads Windows diagnostic data.", "Slightly less background activity.", "auto", "auto", RiskLevel.Medium, "Disable if you prefer; some feedback features stop working.");
        yield return Svc("MapsBroker", "Downloaded Maps Manager", "Keeps downloaded offline maps up to date.", "Negligible.", "delayed", "manual", RiskLevel.Low);
        yield return Svc("Fax", "Fax", "Sends and receives faxes.", "Negligible.", "manual", "disabled", RiskLevel.Low);
        yield return Svc("RetailDemo", "Retail Demo", "Runs store demo mode.", "Negligible.", "manual", "disabled", RiskLevel.Low);
        yield return Svc("WMPNetworkSvc", "Windows Media Player network sharing", "Shares media libraries on the network.", "Negligible.", "manual", "manual", RiskLevel.Low);
        yield return Svc("PhoneSvc", "Phone Service", "Manages telephony state for apps such as Phone Link.", "Negligible.", "manual", "manual", RiskLevel.Low);
        yield return Svc("WerSvc", "Windows Error Reporting", "Collects crash reports.", "Runs only after a crash. Keep it for troubleshooting.", "manual", "manual", RiskLevel.Low);
        yield return Svc("RemoteRegistry", "Remote Registry", "Lets other computers edit this registry.", "Security hardening rather than speed.", "disabled", "disabled", RiskLevel.Low);
        yield return Svc("Spooler", "Print Spooler", "Handles every print job, including saving to PDF from many apps.", "Frees a few megabytes. With it disabled you cannot print or see your printers.", "auto", "auto", RiskLevel.Medium, "Disable only if you never print.") with { Optional = true };
        yield return Svc("bthserv", "Bluetooth Support", "Finds and connects Bluetooth devices.", "Negligible. With it disabled, Bluetooth headsets, controllers, mice and keyboards can stop working.", "manual", "manual", RiskLevel.Medium, "Disable only if you use nothing with Bluetooth.") with { Optional = true };
        yield return Svc("PcaSvc", "Program Compatibility Assistant", "Watches older programs and offers a fix when one fails to run.", "Negligible. With it disabled, those offers stop.", "delayed", "delayed", RiskLevel.Low, "Keep it if you play older games.") with { Optional = true };
        yield return Svc("wisvc", "Windows Insider", "Supports Windows preview builds.", "Negligible. It does not run on normal Windows versions.", "manual", "manual", RiskLevel.Low, "Never disable it on a preview build: new builds may stop arriving.") with { Optional = true };
        yield return Svc("TrkWks", "Distributed Link Tracking", "Keeps shortcuts working when files move between NTFS drives or PCs on a network.", "Negligible. With it disabled, some shortcuts break when you move their file.", "auto", "auto", RiskLevel.Low, "Disable if you do not move files between drives or PCs.") with { Optional = true };
        yield return Svc("dmwappushservice", "Device management push messages", "Receives messages for PCs managed by a company or school.", "Negligible. It is normally stopped.", "manual", "manual", RiskLevel.Low, "Keep it on a work or school PC.") with { Optional = true };
    }

    static IEnumerable<TweakDefinition> TaskTweaks()
    {
        TweakDefinition Task(string id, string folder, string task, string name, string desc, string rec) => new()
        {
            Id = "task." + id, Name = name, Category = Categories.Tasks, Description = desc, ExpectedImpact = "Avoids occasional background CPU and disk bursts.", Risk = RiskLevel.Low, Evidence = EvidenceQuality.Situational,
            DocUrl = Learn + "windows/win32/taskschd/task-scheduler-start-page", DefaultKey = "on", RecommendedKey = rec, Benchmark = BenchmarkKind.Background,
            Operation = new TaskOperation(folder, task) { Options = Opts(("on", "Enabled"), ("off", "Disabled")) }
        };
        yield return Task("appraiser", @"\Microsoft\Windows\Application Experience", "Microsoft Compatibility Appraiser", "Compatibility Appraiser", "Scans installed programs for upgrade compatibility. Can use a full core for minutes. Windows uses it to decide feature-update eligibility.", "on");
        yield return Task("ceip", @"\Microsoft\Windows\Customer Experience Improvement Program", "Consolidator", "Customer Experience consolidator", "Collects and sends usage data if you opted in.", "off");
        yield return Task("usbceip", @"\Microsoft\Windows\Customer Experience Improvement Program", "UsbCeip", "USB usage statistics", "Collects USB statistics if you opted in.", "off");
        yield return Task("maps", @"\Microsoft\Windows\Maps", "MapsUpdateTask", "Offline maps updates", "Downloads updates for offline maps.", "off");
        yield return Task("feedback", @"\Microsoft\Windows\Feedback\Siuf", "DmClient", "Feedback prompts", "Schedules Windows feedback questions.", "off");
        yield return Task("autochk", @"\Microsoft\Windows\Autochk", "Proxy", "Disk check statistics", "Uploads disk check statistics if you opted in to the improvement program. Disk checks still work without it.", "off");
        yield return Task("diskdiag", @"\Microsoft\Windows\DiskDiagnostic", "Microsoft-Windows-DiskDiagnosticDataCollector", "Disk information reports", "Sends general disk and system information if you opted in to the improvement program. Warnings about a failing drive come from a different task.", "off");
    }

    static IEnumerable<TweakDefinition> FeatureTweaks()
    {
        TweakDefinition Feature(string slug, string feature, string name, string desc, string impact, string def, string rec, RiskLevel risk) => new()
        {
            Id = "feat." + slug, Name = name, Category = Categories.Features, Description = desc, ExpectedImpact = impact, Risk = risk, Evidence = EvidenceQuality.Documented, Restart = RestartNeed.Reboot,
            DocUrl = Learn + "windows-hardware/manufacture/desktop/enable-or-disable-windows-features-using-dism", DefaultKey = def, RecommendedKey = rec,
            Operation = new FeatureOperation(feature) { Options = Opts(("on", "Installed"), ("off", "Removed")) }
        };
        yield return Feature("workfolders", "WorkFolders-Client", "Work Folders client", "Syncs files with a company Work Folders server.", "Frees a little disk space.", "on", "off", RiskLevel.Low);
        yield return Feature("internetprinting", "Printing-Foundation-InternetPrinting-Client", "Internet Printing client", "Prints to web (IPP) printers. Some modern network printers use IPP.", "Frees a little disk space.", "on", "on", RiskLevel.Medium);
        yield return Feature("smb1", "SMB1Protocol", "SMB 1.0 file sharing", "Obsolete, insecure file sharing protocol. Needed only by very old NAS devices.", "Security improvement when removed.", "off", "off", RiskLevel.Medium);
        yield return Feature("wmp", "WindowsMediaPlayer", "Windows Media Player Legacy", "The classic media player. Some older games use its components to play videos.", "Frees a little disk space.", "on", "on", RiskLevel.Medium);
        yield return Feature("vmp", "VirtualMachinePlatform", "Virtual Machine Platform", "Lets Windows run virtual machines for WSL 2, Docker, Android emulators and similar apps.", "Microsoft lists it as a feature that can lower game performance. The gain varies by PC and is often small.", "off", "off", RiskLevel.Medium) with
        {
            DocUrl = "https://support.microsoft.com/en-us/topic/a255f612-2949-4373-a566-ff6f3f474613", Benchmark = BenchmarkKind.Frames, Optional = true,
            RecommendationNote = "Remove it only if you use none of those apps. It is separate from Memory Integrity, which APEX never turns off."
        };
        yield return Feature("fax", "FaxServicesClientPackage", "Fax and Scan", "The built-in fax and document scanner app.", "Frees a little disk space.", "off", "off", RiskLevel.Low);
    }
}
