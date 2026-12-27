using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Microsoft.Win32;

namespace Apex.Core.Gaming;

/// <param name="Exe">Full path of the program that runs the game, or null when APEX could not tell.</param>
public sealed record FoundGame(string Name, string? Exe, string Source);

/// <summary>Finds installed games from launcher records and from the list Windows keeps of programs it treated as games. Reads only.</summary>
public static partial class GameFinder
{
    [GeneratedRegex("unins|setup|install|crash|report|redist|launch|helper|anti-?cheat|battleye|beservice|updat|patch|server|editor|prereq|handler|touchup|cleanup|overlay|webview|cef|ffmpeg|vpn|diagnos|config|browser|service|bootstrap|support|tool|sdk|notif", RegexOptions.IgnoreCase)]
    private static partial Regex NotAGame();
    static string Plain(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>Picks the game among the programs in its folder. Returns null rather than guessing between helpers.</summary>
    /// <param name="files">Path below the game folder, size, and whether a Unity data folder with the same name sits beside it.</param>
    public static string? PickExe(string game, IEnumerable<(string Path, long Bytes, bool Unity)> files)
    {
        var name = Plain(game); var initials = string.Concat(game.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToLowerInvariant(w[0])).Where(char.IsLetterOrDigit));
        double Score((string Path, long Bytes, bool Unity) f)
        {
            var stem = Plain(Path.GetFileNameWithoutExtension(f.Path)); var bare = stem.Replace("win64shipping", "").Replace("wingdkshipping", ""); var path = f.Path.ToLowerInvariant();
            return (stem.EndsWith("shipping") ? 50 : 0) + (f.Unity ? 40 : 0) + (bare == name ? 35 : bare.Length > 2 && (name.Contains(bare) || bare.Contains(name)) ? 25 : initials.Length > 1 && bare.StartsWith(initials) ? 12 : 0)
                + 3 * Math.Log2(1 + f.Bytes / 1048576.0) - 2 * path.Count(c => c == '\\') + (path.Contains("win64") || path.Contains("x64") ? 5 : 0) - (path.Contains("win32") || path.Contains("x86") ? 5 : 0);
        }
        // A program that carries the game's own name stays in, whatever word it contains.
        var all = files.Where(f => !NotAGame().IsMatch(Path.GetFileName(f.Path)) || Plain(Path.GetFileNameWithoutExtension(f.Path)) == name).ToList();
        return all.Count == 0 ? null : all.MaxBy(Score).Path;
    }

    static string? PickIn(string game, string folder)
    {
        var o = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var files = new DirectoryInfo(folder).EnumerateFiles("*.exe", o).Take(400).Select(f => (Path.GetRelativePath(folder, f.FullName), f.Length, Directory.Exists(Path.Combine(f.DirectoryName!, Path.GetFileNameWithoutExtension(f.Name) + "_Data")))).ToList();
        return PickExe(game, files) is { } p ? Path.Combine(folder, p) : null;
    }

    public static List<FoundGame> Scan()
    {
        var known = Quiet("windows", Recognised); var list = new List<FoundGame>();
        foreach (var (name, folder, source, exe) in Quiet("launchers", Folders).DistinctBy(f => f.Folder.TrimEnd('\\').ToLowerInvariant()))
            // What Windows saw running beats a guess from the file list.
            list.Add(new(name, exe ?? known.FirstOrDefault(k => Inside(k, folder)) ?? Quiet("folder", () => PickIn(name, folder) is { } p ? [p] : Array.Empty<string>()).FirstOrDefault(), source));
        foreach (var k in known.Where(k => list.All(g => !k.Equals(g.Exe, StringComparison.OrdinalIgnoreCase)))) list.Add(new(NameOf(k), k, "Seen by Windows"));
        // Launchers and tools share the same records.
        list.RemoveAll(g => Regex.IsMatch(g.Name, "launcher|wallpaper engine|steamvr|redistributable|soundtrack|dedicated server|proton", RegexOptions.IgnoreCase));
        return list.DistinctBy(g => (g.Exe ?? g.Name).ToLowerInvariant()).OrderBy(g => g.Exe is null).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static bool Inside(string file, string folder) => file.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    /// <summary>One damaged launcher record must not hide the games of the others.</summary>
    static List<T> Quiet<T>(string what, Func<IEnumerable<T>> read)
    {
        var l = new List<T>();
        try { foreach (var x in read()) l.Add(x); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or FormatException) { Log.Error("game scan " + what, e); }
        return l;
    }

    /// <summary>Programs Windows Game Mode recognised as games on this PC.</summary>
    static IEnumerable<string> Recognised()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        foreach (var n in k?.GetSubKeyNames() ?? [])
        {
            using var c = k!.OpenSubKey(n);
            if (c?.GetValue("MatchedExeFullPath") is string p && File.Exists(p) && !NotAGame().IsMatch(p[(p.TrimEnd('\\').LastIndexOf('\\', p.LastIndexOf('\\') - 1) + 1)..])) yield return p;
        }
    }

    /// <summary>A readable title from the program itself, or its file name.</summary>
    static string NameOf(string exe)
    {
        if (exe.Contains(@"\.minecraft\", StringComparison.OrdinalIgnoreCase)) return "Minecraft (Java)";
        var stem = Regex.Replace(Path.GetFileNameWithoutExtension(exe), "-(Win64|WinGDK)-Shipping$", "", RegexOptions.IgnoreCase); string? p = null;
        try { p = FileVersionInfo.GetVersionInfo(exe).ProductName?.Trim(); } catch (IOException) { }
        return p is { Length: > 2 and < 60 } && !Regex.IsMatch(p, "unreal|bootstrap|java|electron|unity", RegexOptions.IgnoreCase) ? p : stem;
    }

    static IEnumerable<(string Name, string Folder, string Source, string? Exe)> Folders()
    {
        foreach (var (n, f) in GameLibrary.Installed()) yield return (n, f, "Steam or Epic", null);
        foreach (var x in Quiet("gog", () => Keys(@"SOFTWARE\WOW6432Node\GOG.com\Games").Select(k => Row(V(k, "gameName"), V(k, "path"), "GOG", V(k, "exe"))))
            .Concat(Quiet("ubisoft", () => Keys(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs").Select(k => Row(Leaf(V(k, "InstallDir")), V(k, "InstallDir")?.Replace('/', '\\'), "Ubisoft"))))
            .Concat(Quiet("ea", () => Keys(@"SOFTWARE\WOW6432Node\EA Games").Select(k => Row(V(k, "DisplayName") ?? k[(k.LastIndexOf('\\') + 1)..], V(k, "Install Dir"), "EA"))))
            .Concat(Quiet("blizzard", () => Keys(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall").Where(k => V(k, "Publisher")?.StartsWith("Blizzard") == true && V(k, "DisplayName") != "Battle.net").Select(k => Row(V(k, "DisplayName"), V(k, "InstallLocation"), "Battle.net"))))
            .Concat(Quiet("riot", Riot)).Concat(Quiet("xbox", Xbox)))
            if (x.Item1 is { Length: > 0 } n && x.Item2 is { Length: > 3 } d && Directory.Exists(d)) yield return (n, d, x.Item3, File.Exists(x.Item4) ? x.Item4 : null);
    }

    static (string?, string?, string, string?) Row(string? name, string? folder, string source, string? exe = null) => (name, folder, source, exe);
    static string? Leaf(string? path) => path is null ? null : Path.GetFileName(path.Replace('/', '\\').TrimEnd('\\'));
    static string? V(string key, string value) => HardwareDetector.Reg(Registry.LocalMachine, key, value) as string;
    static List<string> Keys(string path) { using var k = Registry.LocalMachine.OpenSubKey(path); return (k?.GetSubKeyNames() ?? []).Select(n => path + "\\" + n).ToList(); }

    static IEnumerable<(string?, string?, string, string?)> Riot()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\Metadata");
        if (!Directory.Exists(root)) yield break;
        foreach (var f in Directory.EnumerateFiles(root, "*.product_settings.yaml", SearchOption.AllDirectories))
        {
            var m = Regex.Match(File.ReadAllText(f), "product_install_full_path:\\s*\"?([^\"\\r\\n]+)"); if (!m.Success) continue;
            var dir = m.Groups[1].Value.Trim().Replace('/', '\\').TrimEnd('\\'); var name = Leaf(dir); if (name is "live" or "pbe") name = Leaf(Path.GetDirectoryName(dir));
            if (name != "Riot Client") yield return (name, dir, "Riot", null);
        }
    }

    static IEnumerable<(string?, string?, string, string?)> Xbox()
    {
        foreach (var d in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }))
        {
            var mark = Path.Combine(d.Name, ".GamingRoot"); if (!File.Exists(mark)) continue;
            var b = File.ReadAllBytes(mark); if (b.Length is < 10 or > 4096) continue; // "RGBX", a count, then the folder in UTF-16
            var rel = Encoding.Unicode.GetString(b, 8, b.Length - 8).Split('\0')[0]; var root = Path.GetFullPath(Path.Combine(d.Name, rel)); if (rel.Length == 0 || !Inside(root, d.Name) || !Directory.Exists(root)) continue;
            foreach (var g in Directory.EnumerateDirectories(root))
            {
                var c = Path.Combine(g, "Content"); var cfg = Path.Combine(c, "MicrosoftGame.config"); if (!File.Exists(cfg)) continue;
                var exe = Regex.Match(File.ReadAllText(cfg), "<Executable[^>]*\\sName=\"([^\"]+)\""); yield return (Path.GetFileName(g), c, "Xbox", exe.Success ? Path.Combine(c, exe.Groups[1].Value) : null);
            }
        }
    }

    static readonly Guid High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    /// <summary>
    /// Settings for a game nobody has configured: a mild priority raise, the High performance plan on desktops that run Balanced, and lower
    /// priority for animated wallpapers. All of it lasts only while the game runs and none of it asks for administrator rights.
    /// </summary>
    public static GameProfile Recommend(FoundGame g, HardwareInfo hw, Guid activePlan, IReadOnlyCollection<Guid> plans) => new()
    {
        Name = g.Name, Path = g.Exe ?? throw new ArgumentException("The game has no program file."), Priority = Win32.AboveNormal,
        // AMD's two-chiplet gaming CPUs need Balanced, laptops their battery, and a plan the user picked stays.
        PowerPlan = !hw.IsLaptop && !hw.Cpu.ParkingManaged && activePlan == Power.Balanced && plans.Contains(High) ? High.ToString() : null,
        Restrict = ["wallpaper32.exe", "wallpaper64.exe"]
    };

    /// <summary>Low-risk Windows gaming settings that differ from what APEX recommends and need neither a choice nor administrator rights.</summary>
    public static List<TweakStatus> WindowsSettings(IEnumerable<TweakStatus> all) =>
        all.Where(s => s is { IsAvailable: true, IsRecommended: false } && s.Definition is { Category: Categories.Gaming, Optional: false, MeasureFirst: false, RequiresAdmin: false, Risk: RiskLevel.Low }).ToList();
}
