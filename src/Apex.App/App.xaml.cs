using System.IO;
using System.Windows;
using System.Windows.Media;
using Apex.App.Controls;
using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Language;
using Apex.Core.Native;
using Apex.Core.Privileged;
using Apex.Core.Tweaks;

namespace Apex.App;

/// <summary>Everything the pages share, created once at startup.</summary>
public sealed class AppState : IDisposable
{
    public required Store Store { get; init; }
    public required HardwareInfo Hardware { get; init; }
    public required Telemetry Telemetry { get; init; }
    public required BrokerClient Broker { get; init; }
    public required TweakEngine Engine { get; set; }
    public required GameSession Games { get; init; }
    public required Balancer Balancer { get; init; }
    public required bool SafeMode { get; init; }
    public LeakDetector Leaks { get; } = new();
    public GpuCaps? Gpu { get; init; }
    public IReadOnlyList<ProcessRow> Processes { get; private set; } = [];
    public event Action? ProcessesUpdated;
    public List<string> Activity { get; } = [];
    public event Action? ActivityChanged;

    readonly ProcessSampler _sampler = new();
    readonly HashSet<(int, long)> _ruled = [];
    System.Threading.Timer? _loop;
    int _busy; DateTime _lastGames = DateTime.MinValue, _lastPurge = DateTime.MinValue, _lastAlert = DateTime.MinValue;

    /// <param name="simulated">Made-up hardware for page tests, otherwise null.</param>
    public static AppState Create(bool safe, HardwareInfo? simulated = null)
    {
        var store = new Store(AppPaths.Database); var hw = simulated ?? HardwareDetector.Detect(); var broker = new BrokerClient(); var telemetry = new Telemetry(hw, simulated is null);
        var engine = new TweakEngine(store, hw, Catalog.Build(hw), new LocalHost(), broker);
        var s = new AppState
        {
            Store = store, Hardware = hw, Telemetry = telemetry, Broker = broker, Engine = engine, SafeMode = safe, Gpu = telemetry.Nvml?.Caps(),
            Games = new(engine, hw, broker, store), Balancer = new(safe ? new() : store.Get("balancer", new BalancerSettings()))
        };
        engine.BeforeBatch = s.RestorePoint;
        s.Games.Activity += s.Note; s.Balancer.Activity += s.Note;
        s.Games.ProfileChanges = n => s.AllProfiles().FirstOrDefault(p => p.Name == n) is { } p ? Profiles.Resolve(p, engine, hw) : [];
        if (!safe) s._loop = new(_ => _ = s.Loop(), null, 1500, 2000);
        return s;
    }

    public IEnumerable<OptimizationProfile> AllProfiles() => Profiles.BuiltIn.Concat(Store.Get("profiles", new List<OptimizationProfile>()));

    public void Note(string text)
    {
        lock (Activity) { Activity.Insert(0, $"{DateTime.Now:HH:mm:ss}  {text}"); if (Activity.Count > 200) Activity.RemoveAt(200); }
        Log.Write(text); ActivityChanged?.Invoke();
    }

    /// <summary>At most one restore point per day, and only when something system-wide is about to change.</summary>
    async Task RestorePoint(string ids)
    {
        if (!Store.Get("restorepoint.auto", true) || !ids.Split(", ").Any(i => Engine.Find(i)?.RequiresAdmin == true) || DateTime.UtcNow - Store.Get("restorepoint.last", DateTime.MinValue) < TimeSpan.FromDays(1)) return;
        try { await Broker.Call("restorepoint", new { name = "Before APEX changes" }, 180); Store.Set("restorepoint.last", DateTime.UtcNow); Note("Created a system restore point"); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { Note("No restore point: " + e.Message + " APEX still saved the original values."); Store.Set("restorepoint.last", DateTime.UtcNow); }
    }

    async Task Loop()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var rows = _sampler.Sample(); Processes = rows;
            var fg = Win32.ForegroundPid(); var now = Telemetry.Latest;
            Balancer.Step(rows, now.Cpu, fg, Games.Games.Select(g => g.Exe).ToHashSet(StringComparer.OrdinalIgnoreCase));
            ApplyRules(rows);
            await Games.Step(rows);
            Leaks.Add(rows, DateTime.UtcNow);
            await MemoryPressure(now);
            if (Store.Get("games.auto", false) && Games.Active is null && DateTime.UtcNow - _lastGames > TimeSpan.FromMinutes(30)) await AddNewGames();
            ProcessesUpdated?.Invoke();
        }
        catch (Exception e) { Log.Error("loop", e); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    void ApplyRules(IReadOnlyList<ProcessRow> rows)
    {
        var rules = Store.Get("rules", new List<ProcessRule>());
        if (rules.Count == 0) return;
        _ruled.IntersectWith(rows.Select(r => (r.Pid, r.Created)));
        foreach (var r in rows)
            if (rules.FirstOrDefault(x => x.Exe.Equals(r.Name, StringComparison.OrdinalIgnoreCase)) is { } rule && _ruled.Add((r.Pid, r.Created)))
                try { ProcessControl.Apply(r.Pid, rule, Hardware.Cpu); Note($"Rule applied to {r.Name}: {rule.Summary}"); }
                catch (System.ComponentModel.Win32Exception e) { Note($"Rule for {r.Name}: {e.Message}"); }
    }
    public void ResetRules() => _ruled.Clear();

    /// <summary>Raised with the names of games APEX found and set up by itself.</summary>
    public event Action<string>? GamesAdded;

    /// <summary>Adds games that are not in the list yet with recommended settings. Games the user removed stay removed.</summary>
    public async Task AddNewGames()
    {
        _lastGames = DateTime.UtcNow; var skip = Store.Get("games.ignored", new List<string>());
        var found = (await Task.Run(GameFinder.Scan)).Where(g => g.Exe is not null && !skip.Contains(g.Exe, StringComparer.OrdinalIgnoreCase) && Games.Games.All(x => !x.Path.Equals(g.Exe, StringComparison.OrdinalIgnoreCase))).ToList();
        if (found.Count == 0) return;
        OptimizeGames(found); var names = string.Join(", ", found.Take(4).Select(g => g.Name)) + (found.Count > 4 ? $" and {found.Count - 4} more" : ""); Note("New games set up: " + names); GamesAdded?.Invoke(names);
    }

    public void OptimizeGames(IEnumerable<FoundGame> games)
    {
        var active = Power.ActiveScheme(); var plans = Power.Schemes().Select(p => p.Id).ToList();
        Games.Save([.. Games.Games, .. games.Where(g => Games.Games.All(x => !x.Path.Equals(g.Exe, StringComparison.OrdinalIgnoreCase))).Select(g => GameFinder.Recommend(g, Hardware, active, plans))]);
        // On PCs with two graphics chips Windows sometimes picks the slow one.
        if (Hardware.Gpus.Count > 1) foreach (var g in games) if (!GpuChoice.IsFast(g.Exe!)) GpuChoice.Set(g.Exe!, true);
    }

    public sealed record PurgeRule(bool Enabled, int FreeMb, int StandbyMb);

    async Task MemoryPressure(Sample s)
    {
        if (s.RamTotal == 0) return;
        var free = (s.RamTotal - s.RamUsed) / 1048576;
        if (s.RamUsed / s.RamTotal > .93 && DateTime.UtcNow - _lastAlert > TimeSpan.FromMinutes(15) && Store.Get("memory.notify", true))
        { _lastAlert = DateTime.UtcNow; Note($"Memory is almost full: {free:0} MB available"); Application.Current?.Dispatcher.InvokeAsync(() => MainWindow.Toast($"Memory is almost full: {free:0} MB available.", "Warn")); }
        // Both conditions must hold, at most every 5 minutes, and never by raising a UAC prompt from the background.
        var p = Store.Get("memory.purge", new PurgeRule(false, 1024, 2048));
        if (p.Enabled && Broker.Connected && s.Free / 1048576 < p.FreeMb && s.Standby / 1048576 > p.StandbyMb && free < p.FreeMb * 3 && DateTime.UtcNow - _lastPurge > TimeSpan.FromMinutes(5))
        { _lastPurge = DateTime.UtcNow; await Broker.Call("mem.purge", new { low = false }); Note($"Cleared standby list ({s.Standby / 1048576:0} MB) under memory pressure"); }
    }

    public void Dispose()
    {
        _loop?.Dispose(); Balancer.ReleaseAll();
        if (Games.Active is not null) Task.Run(Games.End).Wait(15000);
        Telemetry.Dispose(); Broker.Dispose(); Store.Set("session.clean", true);
    }
}

public partial class App : Application
{
    public static AppState State { get; private set; } = null!;
    static Mutex? _single; static EventWaitHandle? _show;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Log.Error("unhandled", x.Exception); x.Handled = true; if (MainWindow is { IsLoaded: true }) Apex.App.MainWindow.Toast(x.Exception.Message, "Bad"); else { MessageBox.Show(x.Exception.Message, "APEX Optimizer"); Shutdown(1); } };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Error("task", x.Exception); x.SetObserved(); };
        if (e.Args is ["--export-docs", var path]) { File.WriteAllText(path, Docs.Markdown(Catalog.Build(HardwareDetector.Detect()))); Shutdown(); return; }
        // "theme:reactor+ar" tests the pages in Arabic.
        var arabic = e.Args is ["--ui-smoke", _, _] && e.Args[2].EndsWith("+ar"); if (arabic) e.Args[2] = e.Args[2][..^3];
        var smoke = e.Args is ["--ui-smoke" or "--admin-test", _] or ["--ui-smoke", _, _] ? e.Args[1] : null; var look = e.Args.Length == 3 && smoke is not null && e.Args[2].StartsWith("theme:") ? Apex.Core.Appearance.Look.All.First(l => "theme:" + l.Id == e.Args[2]) : null; var pretend = e.Args.Length == 3 && smoke is not null && look is null ? SimulatedPc.All[e.Args[2]] : null;
        if (smoke is not null) AppPaths.DataDir = Path.Combine(smoke, "data"); // never the user's own database
        _single = new(true, smoke is null ? @"Local\APEX-Optimizer" : @"Local\APEX-Optimizer-smoke" + (e.Args.Length < 3 ? "" : "-" + e.Args[2].Replace(':', '-') + (arabic ? "-ar" : "")), out var first);
        var background = e.Args is ["--background"]; ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _show = new(false, EventResetMode.AutoReset, @"Local\APEX-Optimizer-show");
        // APEX may be running without a window, so a second start brings that one to the front.
        if (!first) { if (smoke is null && !background) _show.Set(); Shutdown(); return; }

        var reset = e.Args.Contains("--emergency-reset"); var safe = reset || e.Args.Contains("--safe") || (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
        try { Lang.Use(new Store(AppPaths.Database).Get("ui.language", "auto")); } catch (Exception x) { Log.Error("language", x); Lang.Use(null); }
        if (smoke is not null) { Lang.Use("en"); if (arabic) Lang.Missing = []; }
        var splash = new Window { FlowDirection = Ui.Direction, Width = 380, Height = 320, Icon = Ui.Asset("apex.ico"), WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Ui.Brush("Side"), ShowInTaskbar = false, Content = Center(Ui.Stack(Ui.Picture("logo.png", 220), new System.Windows.Controls.Border { Child = Ui.Dim("Reading hardware and settings..."), HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 14, 0, 0) })) };
        if (!background) splash.Show();
        try { State = await Task.Run(() => AppState.Create(safe || pretend is not null, pretend)); }
        catch (Exception x) { Log.Error("startup", x); splash.Close(); MessageBox.Show(Lang.Plain("APEX could not start: " + x.Message), "APEX Optimizer"); Shutdown(1); return; }
        if (smoke is not null) Apex.App.MainWindow.Snapshot(splash, Path.Combine(smoke, "Splash.png"));
        Skin.Apply(Apex.Core.Appearance.Look.Find(State.Store.Get<string?>("ui.theme", null)));
        var crashed = !State.Store.Get("session.clean", true); State.Store.Set("session.clean", false);
        var w = new MainWindow(); MainWindow = w; ShutdownMode = ShutdownMode.OnMainWindowClose; SessionEnding += (_, _) => w.Quitting = true;
        if (background) w.StartHidden(crashed); else w.Show(); splash.Close();
        if (smoke is null) ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.InvokeAsync(w.Reveal), null, -1, false);
        if (smoke is not null) { Shutdown(await (e.Args[0] == "--admin-test" ? AdminTest.Run(smoke) : w.Smoke(smoke, look, arabic))); return; }
        if (reset) await w.EmergencyReset(true); else if (!background) await w.Recover(crashed);
    }

    static UIElement Center(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }

    protected override void OnExit(ExitEventArgs e) { State?.Dispose(); base.OnExit(e); }
}

public static class Docs
{
    public static string Markdown(IEnumerable<TweakDefinition> all)
    {
        var s = new System.Text.StringBuilder("# Tweak database\n\nGenerated from the catalog with `Apex.exe --export-docs docs/TWEAKS.md`. Adapter and power-plan entries reflect the PC it ran on.\n");
        foreach (var g in all.GroupBy(d => d.Category))
        {
            s.Append($"\n## {g.Key}\n");
            foreach (var d in g)
                s.Append($"\n### {d.Name}\n\n`{d.Id}`: {d.Description}\n\n- Expected effect: {d.ExpectedImpact}\n- Options: {string.Join(", ", d.Operation.Options.Select(o => o.Label))}\n- Windows default: {d.Label(d.DefaultKey)}; recommended: {d.Label(d.RecommendedKey)}{(d.RecommendationNote.Length > 0 ? " (" + d.RecommendationNote + ")" : "")}\n- Risk: {d.Risk}; evidence: {d.Evidence}; restart: {d.Restart}; administrator: {(d.RequiresAdmin ? "yes" : "no")}\n- Requires: {d.OsText}; hardware: {d.HardwareText}\n- Changes: {string.Join(", ", d.Operation.Targets.Select(t => $"`{t}`"))}\n- Source: <{d.DocUrl}>\n");
        }
        return s.ToString();
    }
}
