using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Tweaks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace Apex.Core.WindowsTools;

public enum DebloatLevel { Safe, Advanced, Aggressive }

public sealed record BloatApp(string Package, string Name, string Category, DebloatLevel Level, string Consequence);
public sealed record InstalledBloat(BloatApp App, string FullName, string Family, string Version);

/// <summary>
/// Removes curated Store apps for the current user only. The list is an allowlist: Store, App Installer, codecs,
/// Xbox/gaming services, WebView, security and shell packages are not on it and cannot be removed here.
/// </summary>
public static class Debloater
{
    const string Ai = "Copilot & AI", Third = "Preinstalled third-party app", Promo = "Promotional", Ms = "Optional Microsoft app", Oem = "Manufacturer app", Priv = "Privacy-related";
    public static readonly BloatApp[] List =
    [
        new("king.com.CandyCrushSaga", "Candy Crush Saga", Promo, DebloatLevel.Safe, "None."),
        new("king.com.CandyCrushSodaSaga", "Candy Crush Soda Saga", Promo, DebloatLevel.Safe, "None."),
        new("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", Promo, DebloatLevel.Safe, "None."),
        new("Microsoft.BingNews", "Microsoft News", Promo, DebloatLevel.Safe, "None."),
        new("Microsoft.BingWeather", "Weather", Ms, DebloatLevel.Safe, "None."),
        new("Microsoft.GetHelp", "Get Help", Ms, DebloatLevel.Advanced, "Some Windows troubleshooters open in this app and will not start."),
        new("Microsoft.Getstarted", "Tips", Ms, DebloatLevel.Safe, "None."),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot (Office hub)", Ms, DebloatLevel.Safe, "Installed Office programs keep working."),
        new("Microsoft.WindowsFeedbackHub", "Feedback Hub", Ms, DebloatLevel.Safe, "You cannot send feedback to Microsoft."),
        new("Microsoft.WindowsMaps", "Windows Maps", Ms, DebloatLevel.Safe, "Links to maps open in the browser."),
        new("Microsoft.ZuneVideo", "Movies & TV", Ms, DebloatLevel.Safe, "Purchased videos need this app."),
        new("Microsoft.ZuneMusic", "Media Player", Ms, DebloatLevel.Advanced, "Audio and video files need another player."),
        new("Microsoft.People", "People", Ms, DebloatLevel.Safe, "None."),
        new("Microsoft.PowerAutomateDesktop", "Power Automate", Ms, DebloatLevel.Safe, "Desktop flows stop working."),
        new("Microsoft.Todos", "Microsoft To Do", Ms, DebloatLevel.Safe, "Tasks stay in your Microsoft account."),
        new("Clipchamp.Clipchamp", "Clipchamp", Ms, DebloatLevel.Safe, "Projects stored only on this PC may be lost."),
        new("Microsoft.MixedReality.Portal", "Mixed Reality Portal", Ms, DebloatLevel.Safe, "Windows Mixed Reality headsets stop working."),
        new("Microsoft.SkypeApp", "Skype", Ms, DebloatLevel.Safe, "None."),
        new("MicrosoftCorporationII.QuickAssist", "Quick Assist", Ms, DebloatLevel.Advanced, "Remote help from friends or support is not available."),
        new("MicrosoftCorporationII.MicrosoftFamily", "Microsoft Family Safety", Ms, DebloatLevel.Advanced, "Family limits cannot be managed on this PC."),
        new("Microsoft.OutlookForWindows", "Outlook (new)", Ms, DebloatLevel.Advanced, "Mail and calendar need another app."),
        new("microsoft.windowscommunicationsapps", "Mail and Calendar (old)", Ms, DebloatLevel.Advanced, "Mail and calendar need another app."),
        new("MSTeams", "Microsoft Teams", Ms, DebloatLevel.Advanced, "Teams meetings open in the browser."),
        new("Microsoft.YourPhone", "Phone Link", Ms, DebloatLevel.Advanced, "Your phone no longer syncs with this PC."),
        new("Microsoft.Copilot", "Copilot", Ai, DebloatLevel.Safe, "The Copilot app is gone. The website still works."),
        new("Microsoft.Windows.Ai.Copilot.Provider", "Copilot provider (old)", Ai, DebloatLevel.Safe, "None."),
        new("Microsoft.BingSearch", "Bing web search", Ai, DebloatLevel.Safe, "Windows Search shows only results from this PC."),
        new("Microsoft.M365Companions", "Microsoft 365 companions", Ms, DebloatLevel.Safe, "The People, Files and Calendar taskbar apps are gone."),
        new("Microsoft.Windows.DevHome", "Dev Home", Ms, DebloatLevel.Safe, "None. Microsoft has ended this app."),
        new("Microsoft.StartExperiencesApp", "MSN news for Widgets", Promo, DebloatLevel.Safe, "Widgets no longer shows news."),
        new("Microsoft.BingSports", "MSN Sports", Promo, DebloatLevel.Safe, "None."), new("Microsoft.BingFinance", "MSN Money", Promo, DebloatLevel.Safe, "None."),
        new("Microsoft.3DBuilder", "3D Builder", Ms, DebloatLevel.Safe, "None."), new("Microsoft.Microsoft3DViewer", "3D Viewer", Ms, DebloatLevel.Safe, "3D model files need another app."),
        new("Microsoft.MSPaint", "Paint 3D", Ms, DebloatLevel.Safe, "The normal Paint app stays."), new("Microsoft.Print3D", "Print 3D", Ms, DebloatLevel.Safe, "None."),
        new("Microsoft.OneConnect", "Mobile Plans", Ms, DebloatLevel.Safe, "None on PCs without a SIM card."), new("Microsoft.Wallet", "Microsoft Pay", Ms, DebloatLevel.Safe, "None."),
        new("Microsoft.NetworkSpeedTest", "Network Speed Test", Ms, DebloatLevel.Safe, "None."), new("Microsoft.Office.OneNote", "OneNote for Windows 10", Ms, DebloatLevel.Advanced, "Notebooks that are not synced are lost."),
        new("Microsoft.Whiteboard", "Whiteboard", Ms, DebloatLevel.Advanced, "Boards stay in your Microsoft account."), new("MicrosoftTeams", "Teams (old, personal)", Ms, DebloatLevel.Safe, "None."),
        new("MicrosoftWindows.CrossDevice", "Cross Device Experience", Ms, DebloatLevel.Advanced, "Your phone no longer appears in File Explorer or as a webcam."),
        new("Microsoft.Edge.GameAssist", "Edge Game Assist", Ms, DebloatLevel.Safe, "No Edge browser inside Game Bar."),
        new("7EE7776C.LinkedInforWindows", "LinkedIn", Third, DebloatLevel.Safe, "None."), new("Disney.37853FC22B2CE", "Disney+", Third, DebloatLevel.Advanced, "Watch in the browser instead."),
        new("SpotifyAB.SpotifyMusic", "Spotify", Third, DebloatLevel.Advanced, "Downloaded songs are lost."), new("4DF9E0F8.Netflix", "Netflix", Third, DebloatLevel.Advanced, "Watch in the browser instead."),
        new("AmazonVideo.PrimeVideo", "Prime Video", Third, DebloatLevel.Advanced, "Downloaded videos are lost."), new("FACEBOOK.FACEBOOK", "Facebook", Third, DebloatLevel.Advanced, "Use the browser instead."),
        new("Facebook.InstagramBeta", "Instagram", Third, DebloatLevel.Advanced, "Use the browser instead."), new("BytedancePte.Ltd.TikTok", "TikTok", Third, DebloatLevel.Advanced, "Use the browser instead."),
        new("Microsoft.549981C3F5F10", "Cortana", Priv, DebloatLevel.Safe, "None."),
        new("Microsoft.WindowsAlarms", "Clock", Ms, DebloatLevel.Aggressive, "No alarms, timers or focus sessions."),
        new("Microsoft.WindowsSoundRecorder", "Sound Recorder", Ms, DebloatLevel.Aggressive, "No built-in audio recorder."),
        new("Microsoft.WindowsCamera", "Camera", Ms, DebloatLevel.Aggressive, "No built-in camera app; other apps still use the camera."),
        new("Microsoft.MicrosoftStickyNotes", "Sticky Notes", Ms, DebloatLevel.Aggressive, "Notes that are not synced are lost."),
        new("Microsoft.XboxGamingOverlay", "Xbox Game Bar", Ms, DebloatLevel.Aggressive, "No Win+G overlay or captures. On AMD X3D CPUs with two CCDs, games may run on the wrong cores. Some games show an 'ms-gamingoverlay' message."),
        new("AD2F1837.HPJumpStarts", "HP JumpStarts", Oem, DebloatLevel.Safe, "None."),
        new("E046963F.LenovoCompanion", "Lenovo Vantage", Oem, DebloatLevel.Advanced, "Lenovo driver updates and battery settings are not available."),
        new("DellInc.PartnerPromo", "Dell promotions", Oem, DebloatLevel.Safe, "None."),
        new("AcerIncorporated.AcerCollection", "Acer Collection", Oem, DebloatLevel.Safe, "None."),
    ];

    public static List<InstalledBloat> Installed()
    {
        var m = new PackageManager(); var by = List.ToDictionary(b => b.Package, StringComparer.OrdinalIgnoreCase);
        var list = new List<InstalledBloat>();
        foreach (var p in m.FindPackagesForUser(""))
            if (by.TryGetValue(p.Id.Name, out var b) && !p.IsFramework)
                list.Add(new(b, p.Id.FullName, p.Id.FamilyName, $"{p.Id.Version.Major}.{p.Id.Version.Minor}.{p.Id.Version.Build}"));
        return list.OrderBy(x => x.App.Category != Ai).ThenBy(x => x.App.Level).ThenBy(x => x.App.Name).ToList();
    }

    public static async Task Remove(InstalledBloat b, Store store)
    {
        if (List.All(x => x.Package != b.App.Package) || !b.FullName.StartsWith(b.App.Package + "_", StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("This package is not on the removal list.");
        var r = await new PackageManager().RemovePackageAsync(b.FullName);
        if (r.ExtendedErrorCode is { } e) throw new InvalidOperationException(r.ErrorText is { Length: > 0 } t ? t : e.Message);
        var families = store.Get("debloat.removed", new Dictionary<string, string>());
        families[b.App.Package] = b.Family;
        store.Set("debloat.removed", families);
        Log.Write("Removed " + b.FullName);
    }

    /// <summary>Apps few people miss. The page ticks these in advance; everything else waits for a choice.</summary>
    public static bool Unnecessary(InstalledBloat b) => b.App.Level == DebloatLevel.Safe;

    /// <summary>Apps APEX removed that are still missing, with the package family name recorded at removal.</summary>
    public static List<(BloatApp App, string Family)> Removed(Store store)
    {
        var names = store.Get("debloat.removed", new Dictionary<string, string>()); var now = Installed().Select(i => i.App.Package).ToHashSet();
        return List.Where(b => names.ContainsKey(b.Package) && !now.Contains(b.Package)).Select(b => (b, names[b.Package])).ToList();
    }

    /// <summary>Opens the app's own Microsoft Store page, so the package always comes from its publisher.</summary>
    public static void OpenStore(string family) => Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(family)) { UseShellExecute = true });
}
public sealed record StartupItem(string Name, string Command, string Source, bool Enabled, bool AllUsers, string Key);

/// <summary>Startup entries and their on/off state, stored the same way Task Manager and Settings store it.</summary>
public static class Startup
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupItem> All()
    {
        var list = new List<StartupItem>();
        void Reg(RegistryKey root, string path, string approved, bool all, string src)
        {
            using var k = root.OpenSubKey(path);
            foreach (var n in k?.GetValueNames() ?? []) if (n.Length > 0) list.Add(new(n, k!.GetValue(n)?.ToString() ?? "", src, On(root, approved, n), all, approved));
        }
        Reg(Registry.CurrentUser, Run, "Run", false, "Registry (you)");
        Reg(Registry.LocalMachine, Run, "Run", true, "Registry (all users)");
        Reg(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", true, "Registry (all users, 32-bit)");
        void Folder(Environment.SpecialFolder f, RegistryKey root, bool all)
        {
            var d = Environment.GetFolderPath(f);
            if (Directory.Exists(d)) foreach (var x in Directory.EnumerateFiles(d).Where(x => !x.EndsWith("desktop.ini"))) list.Add(new(Path.GetFileName(x), x, all ? "Startup folder (all users)" : "Startup folder", On(root, "StartupFolder", Path.GetFileName(x)), all, "StartupFolder"));
        }
        Folder(Environment.SpecialFolder.Startup, Registry.CurrentUser, false); Folder(Environment.SpecialFolder.CommonStartup, Registry.LocalMachine, true);
        return list.OrderBy(x => x.Name).ToList();
    }

    static bool On(RegistryKey root, string key, string name)
    {
        using var k = root.OpenSubKey(Approved + key);
        return k?.GetValue(name) is not byte[] { Length: > 0 } b || (b[0] & 1) == 0;
    }

    /// <summary>Per-user entries only. All-user entries belong to Task Manager, which asks for elevation itself.</summary>
    public static void Set(StartupItem i, bool on)
    {
        if (i.AllUsers) throw new UnauthorizedAccessException("This entry applies to all users. Change it in Task Manager > Startup apps.");
        var b = new byte[12]; b[0] = (byte)(on ? 2 : 3);
        if (!on) BitConverter.TryWriteBytes(b.AsSpan(4), DateTime.UtcNow.ToFileTimeUtc());
        using var k = Registry.CurrentUser.CreateSubKey(Approved + i.Key);
        k.SetValue(i.Name, b, RegistryValueKind.Binary);
    }
}

public sealed record CleanTarget(string Name, string Description, string[] Folders, bool OlderThanDay);
public sealed record CleanResult(long Bytes, int Files, int Skipped);

/// <summary>Deletes files only inside fixed cache and temp folders. Links are never followed.</summary>
public static class Cleaner
{
    static string L(string p) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), p);
    static string LocalLow(string p) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow", p);
    public static readonly CleanTarget[] Targets =
    [
        new("Temporary files", "Your Temp folder. Files changed in the last 24 hours are kept.", [L("Temp")], true),
        new("Crash dumps", "Memory dumps from crashed apps. Keep them if you are troubleshooting.", [L("CrashDumps")], false),
        new("DirectX shader cache", "Rebuilt automatically. Games may stutter the first time after clearing.", [L("D3DSCache")], false),
        new("NVIDIA shader cache", "Clear only to fix shader corruption or after a driver change. Games stutter until it is rebuilt.", [L(@"NVIDIA\DXCache"), L(@"NVIDIA\GLCache"), LocalLow(@"NVIDIA\PerDriverVersion\DXCache")], false),
        new("AMD shader cache", "Clear only to fix shader corruption or after a driver change.", [L(@"AMD\DxCache"), L(@"AMD\DxcCache"), L(@"AMD\VkCache")], false),
    ];

    static IEnumerable<FileInfo> Files(CleanTarget t)
    {
        var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var limit = DateTime.UtcNow.AddDays(-1);
        foreach (var f in t.Folders.Where(Directory.Exists).Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0))
            foreach (var x in new DirectoryInfo(f).EnumerateFiles("*", o))
                if (!t.OlderThanDay || x.LastWriteTimeUtc < limit && x.CreationTimeUtc < limit) yield return x;
    }

    public static CleanResult Measure(CleanTarget t) { long b = 0; var n = 0; foreach (var f in Files(t)) try { b += f.Length; n++; } catch (IOException) { } return new(b, n, 0); }

    public static CleanResult Clean(CleanTarget t, CancellationToken ct = default)
    {
        long bytes = 0; int n = 0, skipped = 0;
        foreach (var f in Files(t).ToList())
        {
            ct.ThrowIfCancellationRequested();
            try { var l = f.Length; f.Delete(); bytes += l; n++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; } // in use
        }
        Log.Write($"Cleaned {t.Name}: {n} files, {bytes / 1048576} MB");
        return new(bytes, n, skipped);
    }

    public static List<(string Path, long Bytes, DateTime Used)> LargeFiles(string root, int top, CancellationToken ct)
    {
        var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var q = new PriorityQueue<(string, long, DateTime), long>();
        foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", o))
        {
            ct.ThrowIfCancellationRequested();
            if (f.Length < 50 << 20 || q.Count == top && f.Length <= q.Peek().Item2) continue;
            q.Enqueue((f.FullName, f.Length, f.LastWriteTime), f.Length);
            if (q.Count > top) q.Dequeue();
        }
        return q.UnorderedItems.Select(x => x.Element).OrderByDescending(x => x.Item2).ToList();
    }

    public static List<(string Name, long Bytes)> FolderSizes(string root, CancellationToken ct)
    {
        var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return new DirectoryInfo(root).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).AsParallel().WithDegreeOfParallelism(4).WithCancellation(ct)
            .Select(d => { long s = 0; foreach (var f in d.EnumerateFiles("*", o)) { ct.ThrowIfCancellationRequested(); s += f.Length; } return (d.Name, s); }).OrderByDescending(x => x.s).ToList();
    }
}

public static class Backup
{
    /// <summary>Writes a readable snapshot of everything APEX can change, plus native exports that work without APEX.</summary>
    public static async Task<(string Folder, List<string> Problems)> Create(TweakEngine engine, HardwareInfo hw, GpuSettings? gpu)
    {
        var dir = Path.Combine(AppPaths.Backups, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")); Directory.CreateDirectory(dir);
        var problems = new List<string>();
        await Task.Run(() =>
        {
            var states = new SortedDictionary<string, SortedDictionary<string, string?>>();
            foreach (var d in engine.Catalog.Where(d => d.Incompatibility(hw) is null))
                try { states[d.Id] = d.Operation.Capture(); } catch (Exception e) { problems.Add($"{d.Name}: {e.Message}"); }
            var o = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(Path.Combine(dir, "settings.json"), JsonSerializer.Serialize(states, o));
            if (gpu is not null) File.WriteAllText(Path.Combine(dir, "gpu.json"), JsonSerializer.Serialize(gpu, o));
            void Try(string what, Action a) { try { a(); } catch (Exception e) when (e is InvalidOperationException or TimeoutException) { problems.Add($"{what}: {e.Message}"); } }
            Try("Power plan", () => Cmd.Run("powercfg.exe", 20000, "/export", Path.Combine(dir, "power-plan.pow"), Native.Power.ActiveScheme().ToString()));
            Try("Network", () => File.WriteAllText(Path.Combine(dir, "network.txt"), Cmd.Run("netsh.exe", 20000, "interface", "ipv4", "dump")));
            // Whole parent keys, so a double-click restores them even if APEX is gone.
            var keys = engine.Catalog.Where(d => d.Operation is RegistryOperation).SelectMany(d => ((RegistryOperation)d.Operation).Items).Select(i => (i.Hive == RegistryHive.LocalMachine ? @"HKLM\" : @"HKCU\") + i.Path).Distinct();
            var reg = Directory.CreateDirectory(Path.Combine(dir, "registry")).FullName; var n = 0;
            foreach (var k in keys)
            {
                using var open = (k.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(k[5..]);
                if (open is not null) Try(k, () => Cmd.Run("reg.exe", 20000, "export", k, Path.Combine(reg, $"{++n:00} {k.Split('\\')[^1]}.reg"), "/y"));
            }
        });
        Log.Write("Backup created: " + dir);
        return (dir, problems);
    }
}
