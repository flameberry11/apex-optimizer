using System.ComponentModel;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Apex.App.Controls;
using Apex.Core.Bench;
using Apex.Core.Engine;
using Apex.Core.Gaming;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Network;
using Apex.Core.Privileged;
using Microsoft.Win32;

namespace Apex.App.Pages;

public sealed class NetworkPage : Page
{
    readonly Graph _g = new(170, null, " ms"); readonly TextBlock _stats = Ui.Text(""), _wifi = Ui.Dim("Reading..."); readonly TextBlock _score = Ui.Display("-", 40); readonly TextBox _host = new() { Width = 240, Text = S.Store.Get("net.host", "1.1.1.1") };
    readonly List<double?> _p = []; CancellationTokenSource? _monitor; double? _added; readonly StackPanel _flows = new(); Dictionary<int, TcpFlow> _last = []; DateTime _lastAt; readonly DispatcherTimer _flowTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public NetworkPage()
    {
        Ui.Named(_host, "Server to monitor");
        Add(Ui.Card("Live ping", Ui.Row(_host.Gap(right: 8), Ui.Button("Monitor this server", async _ => { await NetDiagnostics.Resolve(_host.Text.Trim()); S.Store.Set("net.host", _host.Text.Trim()); Start(); }, "Primary"), Ui.Dim("Any host name or IP, for example your game server")), _g.Gap(top: 14), Ui.Columns([0, 1], Ui.Stack(_score, Ui.Dim("Stability, 0-100")).Gap(right: 24), _stats).Gap(top: 8)),
            Tool("Find where delay comes from", "Pings your router, your provider and the server at the same time, so local, ISP and server delay can be told apart.", "Analyse path", async o =>
            {
                var r = await NetDiagnostics.AnalysePath(_host.Text.Trim()); string L(LatencyStats? s) => s is null ? "not found" : s.Lost == s.Sent ? "does not answer ping" : $"{s.Median:0.0} ms, jitter {s.Jitter:0.0} ms, loss {s.LossPercent:0.#}%";
                o.Children.Add(Ui.Text(r.Diagnosis, 14, bold: true).Gap(bottom: 6)); o.Children.Add(Ui.Facts(("Your router", $"{r.Gateway}: {L(r.Local)}"), ("Provider's first hop", $"{r.IspHop}: {L(r.Isp)}"), ("Server", $"{r.Target}: {L(r.Server)}"), ("Name lookup", r.DnsMs is { } d ? $"{d:0} ms, once before connecting. Not part of ping." : "Not needed for an IP address")));
            }),
            Tool("Bufferbloat", "Measures how much ping rises while the connection is busy. Uses about 10 seconds each of full-speed download and upload with Cloudflare's speed test servers (can use several hundred MB).", "Run test", async o =>
            {
                var s = Ui.Dim("Starting"); o.Children.Add(s); var r = await NetDiagnostics.Bufferbloat(new Progress<string>(x => s.Text = x)); _added = r.Worst; o.Children.Clear();
                o.Children.Add(Ui.Row(Ui.Display(r.Grade, 40, r.Worst < 30 ? "Good" : r.Worst < 60 ? "Warn" : "Bad").Gap(right: 24), Ui.Facts(("Idle", $"{r.Idle.Median:0} ms"), ("Downloading", $"{r.Down.Median:0} ms (+{r.AddedDown:0}) at {r.DownMbps:0} Mbit/s"), ("Uploading", $"{r.Up.Median:0} ms (+{r.AddedUp:0}) at {r.UpMbps:0} Mbit/s")))); o.Children.Add(Ui.Text(r.Advice).Gap(top: 8));
                S.Store.AddBenchmark("Ping while uploading", "ms", false, "network page", [r.Up.Median]);
            }),
            Tool("Route", "Shows every router between you and the server.", "Trace route", async o =>
            {
                var r = await NetDiagnostics.Trace(_host.Text.Trim()); var max = Math.Max(1, r.Max(h => h.Ms ?? 0));
                foreach (var h in r) o.Children.Add(Ui.Columns([.15, 1.6, 1, 0], Ui.Dim(h.Ttl.ToString()), Ui.Text(h.Address is null ? "No reply (many routers stay silent)" : h.Name ?? h.Address, 12.5, h.Address is null ? "Dim" : "Fg"), new ProgressBar { Maximum = max, Value = h.Ms ?? 0 }, Ui.Dim(h.Ms is { } m ? $"{m:0.0} ms" : "").Gap(left: 12)).Gap(3, 0, 3));
            }),
            Tool("Closest region", "Connection time to AWS data centres, where many games host servers.", "Compare regions", async o =>
            {
                var r = await NetDiagnostics.CompareRegions(); var max = Math.Max(1, r.Max(x => x.Ms ?? 0));
                foreach (var (n, ms) in r) o.Children.Add(Ui.Columns([1, 2, 0], Ui.Text(n, 12.5), new ProgressBar { Maximum = max, Value = ms ?? 0 }, Ui.Dim(ms is { } m ? $"{m:0} ms" : "no reply").Gap(left: 12)).Gap(3, 0, 3));
            }),
            Tool("DNS speed", "Times 24 lookups per server. Faster DNS speeds up opening sites and menus; it does not change ping in a match.", "Compare DNS servers", async o =>
            {
                var r = await NetDiagnostics.BenchmarkDns(); o.Children.Add(Ui.Facts([.. r.Select(x => ($"{x.Provider} ({x.Server})", x.MedianMs is { } m ? $"{m:0.0} ms typical, {x.P95Ms:0} ms slow lookups, {x.Failures} failed" : "no reply"))]));
                var cur = r.FirstOrDefault(x => x.Provider == "Current"); var best = r.FirstOrDefault(x => x is { MedianMs: not null, Failures: 0 });
                o.Children.Add(Ui.Text(best is null ? "No server answered reliably." : cur?.MedianMs is { } c && c - best.MedianMs < 5 ? "Your current DNS is as fast as the others. Keep it." : $"{best.Provider} was fastest. You can select it under DNS servers below.").Gap(top: 8));
            }),
            Tool("Packet size (MTU)", "Finds the largest packet that reaches the server in one piece.", "Test MTU", async o =>
            {
                var m = await NetDiagnostics.PathMtu(_host.Text.Trim()); o.Children.Add(Ui.Text(m switch { null => "The server or a firewall blocks this test.", 1500 => "1500: the full Ethernet size. Nothing to change.", var x => $"{x}. If your adapter is set higher, choose the closest lower value under MTU below." }));
            }),
            Ui.Card("Wi-Fi", _wifi),
            Ui.Card("Traffic by app", Ui.Dim("TCP traffic per process. Games mostly use UDP, and browsers may use QUIC, which Windows does not count here."), Ui.Row(Ui.Button("Start", async _ => { await Flows(); _flowTimer.Start(); }), Ui.Button("Stop", () => _flowTimer.Stop())).Gap(10, 0, 8), _flows, Limits()),
            new TweakList(d => d.Category == Categories.Network, false, true),
            Ui.Card("Reset", Ui.Dim("Restores only network settings that APEX changed."), Ui.Row(Ui.Button("Undo network changes", async _ => { var n = 0; foreach (var j in S.Store.Journal(openOnly: true).Select(j => j.TweakId).Distinct().Where(i => i.StartsWith("net.") || i == "pow.usb").ToList()) if ((await S.Engine.RollbackAsync(j)).Success) n++; MainWindow.Toast($"Restored {n} network settings."); })).Gap(top: 10)));
        _flowTimer.Tick += async (_, _) => { try { await Flows(); } catch (Exception e) { _flowTimer.Stop(); MainWindow.Toast(e.Message, "Bad"); } };
    }

    static Border Tool(string title, string text, string action, Func<StackPanel, Task> run)
    {
        var o = new StackPanel();
        return Ui.Card(title, Ui.Dim(text), Ui.Row(Ui.Button(action, async b => { var label = b.Content; b.Content = "Working..."; o.Children.Clear(); try { await run(o); } finally { b.Content = label; } })).Gap(top: 10), o.Gap(top: 10));
    }

    UIElement Limits()
    {
        var exe = new TextBox { Width = 180, ToolTip = "for example updater.exe" }; Ui.Named(exe, "Executable name"); var (p, sl) = Ui.Slider("Upload limit", 0, 50, 5, .5, v => v == 0 ? "None" : $"{v:0.0} Mbit/s"); var pri = Ui.Toggle("Mark this app's traffic as high priority (DSCP 46)", false, _ => { });
        return Ui.Stack(Ui.Text("Limit or prioritise an app", bold: true).Gap(16, 0, 4), Ui.Dim("Uses Windows QoS policies. They shape uploads only, end at the next restart, and priority marks matter only if your router honours them."), Ui.Row(exe).Gap(top: 8), p, pri,
            Ui.Row(Ui.Button("Apply", async _ => { await S.Broker.Call("qos.set", new QosArgs(exe.Text.Trim(), (int)(sl.Value * 1000), pri.IsChecked == true ? 46 : -1)); MainWindow.Toast($"Policy active for {exe.Text.Trim()}."); }), Ui.Button("Remove all limits", async _ => { await S.Broker.Call("qos.clear"); MainWindow.Toast("All APEX network limits removed."); })).Gap(top: 8));
    }

    async Task Flows()
    {
        var f = (await S.Broker.Call<List<TcpFlow>>("net.flows") ?? []).ToDictionary(x => x.Pid); var dt = (DateTime.UtcNow - _lastAt).TotalSeconds; var names = S.Processes.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First().Name);
        var rates = f.Values.Where(x => _last.ContainsKey(x.Pid)).Select(x => (Name: names.GetValueOrDefault(x.Pid, "PID " + x.Pid), In: Math.Max(0, x.BytesIn - _last[x.Pid].BytesIn) / dt, Out: Math.Max(0, x.BytesOut - _last[x.Pid].BytesOut) / dt)).GroupBy(x => x.Name).Select(g => (g.Key, In: g.Sum(x => x.In), Out: g.Sum(x => x.Out))).Where(x => x.In + x.Out > 1000).OrderByDescending(x => x.In + x.Out).Take(8).ToList();
        (_last, _lastAt) = (f, DateTime.UtcNow); _flows.Children.Clear();
        _flows.Children.Add(rates.Count == 0 ? Ui.Dim("No significant TCP traffic.") : Ui.Facts([.. rates.Select(r => (r.Key, $"down {Ui.Rate(r.In)}, up {Ui.Rate(r.Out)}"))]));
    }

    async void Start()
    {
        _monitor?.Cancel(); _monitor = new(); var ct = _monitor.Token; _p.Clear();
        try
        {
            var a = await NetDiagnostics.Resolve(_host.Text.Trim());
            while (!ct.IsCancellationRequested)
            {
                var v = await NetDiagnostics.PingOnce(a); if (ct.IsCancellationRequested) return;
                _p.Add(v); if (_p.Count > 240) _p.RemoveAt(0);
                var s = LatencyStats.From(_p); _g.Set(("Ping", "Accent", _p.Select(x => x ?? double.NaN).ToArray()));
                _score.Text = _p.Count < 10 ? "-" : NetDiagnostics.StabilityScore(s, _added).ToString();
                _stats.Text = s.Lost == s.Sent ? "No reply. This server may block ping; games on it can still work." : $"Now {(v is null ? "lost" : $"{v:0.0} ms")}.  Typical {s.Median:0.0} ms, range {s.Min:0}-{s.Max:0} ms.\nJitter {s.Jitter:0.0} ms.  Lost {s.LossPercent:0.#}% of {s.Sent}." + (_added is { } b ? $"  Bufferbloat +{b:0} ms." : "");
                await Task.Delay(500, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _stats.Text = e.Message; }
    }

    public override async void Shown(string? a)
    {
        Start();
        try { var w = await Task.Run(Wifi.Read); _wifi.Text = w is null ? "No Wi-Fi connection." : $"{w.Ssid}: {w.SignalPercent}% signal{(w.RssiDbm is { } r ? $" ({r} dBm)" : "")}, {w.Band}, channel {w.Channel}, {w.Standard}, link {w.RxMbps:0}/{w.TxMbps:0} Mbit/s. {w.NetworksOnChannel} other networks on this channel.\n{w.Advice}"; }
        catch (Exception e) { _wifi.Text = e.Message; }
    }
    public override void Hidden() { _monitor?.Cancel(); _flowTimer.Stop(); }
}

public sealed class GamingPage : Page
{
    readonly StackPanel _games = new(), _log = new(), _found = new(); readonly TextBlock _state = Ui.Dim(""); readonly CheckBox _mode, _auto;

    public GamingPage()
    {
        _mode = Ui.Toggle("Apply a game's settings when it starts and undo them when it closes", S.Games.Enabled, v => { S.Games.SetEnabled(v); State(); });
        _auto = Ui.Toggle("Look for new games every 30 minutes and set them up automatically", S.Store.Get("games.auto", false), v => { S.Store.Set("games.auto", v); if (v) { S.Games.SetEnabled(true); _mode.IsChecked = true; _ = Now(); } State(); }); async Task Now() { await S.AddNewGames(); Games(); }
        var stay = Ui.Toggle("Keep APEX running in the background when I close the window", S.Store.Get("ui.background", false), MainWindow.KeepRunning);
        Add(Ui.Card("Scan and optimize", Ui.Dim("Finds games from Steam, Epic, Xbox, GOG, EA, Ubisoft, Battle.net and Riot, plus anything Windows has recognised as a game. Then it gives each one settings that suit this PC. The scan only reads."), Ui.Row(Ui.Button("Scan for games", Scan, "Primary")).Gap(12, 0, 4), _found, _auto),
            Ui.Card("Gaming mode", _mode, stay, _state.Gap(top: 4)),
            Ui.Card("Games", _games, Ui.Row(Ui.Button("Add from Steam or Epic", AddInstalled), Ui.Button("Browse for a game", () => { var d = new OpenFileDialog { Filter = Apex.Core.Language.Lang.Plain("Programs") + " (*.exe)|*.exe", Title = Apex.Core.Language.Lang.Plain("Choose the game's program file") }; if (d.ShowDialog() == true) AddGame(d.FileName, Path.GetFileNameWithoutExtension(d.FileName)); })).Gap(top: 10)),
            Ui.Card("Recent activity", _log), new TweakList(d => d.Category == Categories.Gaming));
    }

    async Task Scan(Button b)
    {
        _found.Children.Clear(); _found.Children.Add(Ui.Dim("Looking for games...")); var all = await Task.Run(GameFinder.Scan); var windows = GameFinder.WindowsSettings(await Task.Run(() => S.Engine.StatusAll(d => d.Category == Categories.Gaming))); _found.Children.Clear();
        var fresh = all.Where(g => g.Exe is not null && S.Games.Games.All(x => !x.Path.Equals(g.Exe, StringComparison.OrdinalIgnoreCase))).ToList(); var lost = all.Where(g => g.Exe is null).ToList(); var have = all.Count - fresh.Count - lost.Count;
        _found.Children.Add(Ui.Text($"Found {all.Count} {(all.Count == 1 ? "game" : "games")}." + (have > 0 ? $" {have} already in your list." : ""), bold: true).Gap(8, 0, 6));
        var picks = fresh.Select(g => (Box: new CheckBox { IsChecked = true, Margin = new(0, 5, 0, 5), Content = Ui.Stack(Ui.Wrap(Ui.Text(g.Name, bold: true).Gap(right: 8), Ui.Chip(g.Source, "Dim")), Ui.Dim(g.Exe!, 11.5)) }, Game: g)).ToList(); foreach (var x in picks) _found.Children.Add(x.Box);
        foreach (var g in lost) _found.Children.Add(Ui.Dim($"{g.Name} ({g.Source}): the program file was not clear. Add it with Browse for a game."));
        var also = new CheckBox { IsChecked = true, Margin = new(0, 8, 0, 4), Content = Ui.Stack(Ui.Text($"Also set {windows.Count} Windows gaming {(windows.Count == 1 ? "setting" : "settings")} as recommended"), Ui.Dim(string.Join(", ", windows.Select(w => $"{w.Definition.Name}: {w.Definition.Label(w.Definition.RecommendedKey)}")))) }; if (windows.Count > 0) _found.Children.Add(also);
        if (picks.Count == 0 && windows.Count == 0) { _found.Children.Add(Ui.Dim(all.Count == 0 ? "Add a game with Browse for a game below." : "Everything found is already set up.").Gap(bottom: 10)); return; }
        _found.Children.Add(Ui.Dim("While a selected game runs: slightly higher priority, the High performance power plan on desktops that use Balanced, and lower priority for animated wallpaper. All of it is undone when the game closes. You can change each game below.").Gap(6, 0, 10));
        _found.Children.Add(Ui.Row(Ui.Button("Optimize selected", async _ =>
        {
            var sel = picks.Where(x => x.Box.IsChecked == true).Select(x => x.Game).ToList(); var set = windows.Count > 0 && also.IsChecked == true; if (sel.Count == 0 && !set) { MainWindow.Toast("Select at least one game.", "Warn"); return; }
            if (sel.Count > 0) { S.OptimizeGames(sel); var back = sel.Select(g => g.Exe!).ToHashSet(StringComparer.OrdinalIgnoreCase); S.Store.Set("games.ignored", S.Store.Get("games.ignored", new List<string>()).Where(x => !back.Contains(x)).ToList()); S.Games.SetEnabled(true); _mode.IsChecked = true; }
            var bad = set ? (await S.Engine.ApplyAsync(windows.Select(w => (w.Definition.Id, w.Definition.RecommendedKey)).ToList())).Where(r => !r.Success).ToList() : [];
            _found.Children.Clear(); Games(); State(); if (bad.Count > 0) Dialog.Tell("Some settings were not changed", string.Join("\n", bad.Select(r => $"{r.Name}: {r.Message}"))); else MainWindow.Toast($"{sel.Count} {(sel.Count == 1 ? "game" : "games")} optimized{(set ? $" and {windows.Count} Windows settings changed" : "")}.");
        }, "Primary")).Gap(bottom: 10));
    }

    void AddInstalled()
    {
        var all = GameLibrary.Installed(); if (all.Count == 0) { MainWindow.Toast("No Steam or Epic games were found.", "Warn"); return; }
        var names = all.Select(g => g.Name).ToList(); var pick = Ui.Combo(names, names[0]); var d = new Dialog("Add a game", Ui.Stack(Ui.Dim("Next, choose the program file that runs the game."), pick.Gap(top: 12)), "Continue");
        if (d.ShowDialog() != true) return;
        var g = all[pick.SelectedIndex]; var o = new OpenFileDialog { Filter = Apex.Core.Language.Lang.Plain("Programs") + " (*.exe)|*.exe", InitialDirectory = g.Folder, Title = Apex.Core.Language.Lang.Plain($"Choose the program file for {g.Name}") }; if (o.ShowDialog() == true) AddGame(o.FileName, g.Name);
    }

    void AddGame(string path, string name)
    {
        if (S.Games.Games.Any(g => g.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) { MainWindow.Toast("That game is already in the list.", "Warn"); return; }
        var p = new GameProfile { Name = name, Path = path }; if (Edit(p) is { } e) { S.Games.Save([.. S.Games.Games, e]); Games(); }
    }

    GameProfile? Edit(GameProfile g)
    {
        const string keep = "Do not change"; var plans = Power.Schemes(); var planBox = Ui.Combo(plans.Select(p => p.Name).Prepend(keep).ToList(), plans.FirstOrDefault(p => p.Id.ToString() == g.PowerPlan)?.Name ?? keep);
        (string, uint?)[] pr = [(keep, null), ("Above normal", Win32.AboveNormal), ("High", Win32.High)]; var prio = Ui.Combo(pr.Select(x => x.Item1).ToList(), pr.First(x => x.Item2 == g.Priority).Item1);
        var groups = ProcessControl.Choices(S.Hardware.Cpu); var cores = Ui.Combo(groups.Select(x => x.Label).ToList(), null); cores.SelectedIndex = Math.Max(0, groups.FindIndex(x => x.Choice == g.Cores)); cores.IsEnabled = groups.Count > 1;
        var many = S.Hardware.Gpus.Count > 1; var fast = Ui.Toggle("Always run on the high-performance graphics card", GpuChoice.IsFast(g.Path), _ => { }); fast.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        var profs = S.AllProfiles().Select(p => p.Name).Prepend("None").ToList(); var prof = Ui.Combo(profs, g.Profile ?? "None");
        var last = S.Store.Get<GpuSettings?>("gpu.last", null); var gpu = Ui.Toggle(last is null && g.Gpu is null ? "Use GPU settings (keep some on the GPU Tuning page first)" : $"Use GPU settings ({Describe(g.Gpu ?? last!)})", g.Gpu is not null, _ => { }); gpu.IsEnabled = last is not null || g.Gpu is not null;
        var down = Ui.Toggle("Limit background Windows downloads to 10% (asks for administrator)", g.PauseDownloads, _ => { }); var wifi = Ui.Toggle("Pause Wi-Fi scanning (helps only if ping spikes at regular intervals)", g.QuietWifi, _ => { }); wifi.IsEnabled = g.QuietWifi || S.Hardware.Nics.Any(n => n.Wireless); var fso = Ui.Toggle("Turn off fullscreen optimizations for this game", GameLibrary.FullscreenOptimizationsDisabled(g.Path), _ => { });
        var restrict = new TextBox { Text = string.Join(", ", g.Restrict) }; Ui.Named(restrict, "Background apps to slow down"); UIElement F(string l, UIElement e) => Ui.Columns([1, 1.3], Ui.Text(l), e).Gap(5, 0, 5);
        var body = Ui.Stack(F("Power plan", planBox), F("Process priority", prio), F("CPU cores", cores), F("Optimization profile", prof), Ui.Dim("Only profile settings that work without a restart are used."), fast, gpu, down, wifi, fso, Ui.Text("Background apps to slow down while playing").Gap(top: 10), Ui.Dim("Program names separated by commas, for example chrome.exe, wallpaper64.exe"), restrict.Gap(top: 4));
        if (new Dialog(g.Name, body, "Save").ShowDialog() != true) return null;
        try { if ((fso.IsChecked == true) != GameLibrary.FullscreenOptimizationsDisabled(g.Path)) GameLibrary.SetFullscreenOptimizations(g.Path, fso.IsChecked == true); } catch (UnauthorizedAccessException e) { MainWindow.Toast(e.Message, "Bad"); }
        if (many && fast.IsChecked == true != GpuChoice.IsFast(g.Path)) GpuChoice.Set(g.Path, fast.IsChecked == true);
        return g with { PowerPlan = plans.FirstOrDefault(p => p.Name == (string)planBox.SelectedItem)?.Id.ToString(), Priority = pr[prio.SelectedIndex].Item2, Cores = groups[Math.Max(0, cores.SelectedIndex)].Choice, Profile = (string)prof.SelectedItem == "None" ? null : (string)prof.SelectedItem, Gpu = gpu.IsChecked == true ? last ?? g.Gpu : null, PauseDownloads = down.IsChecked == true, QuietWifi = wifi.IsChecked == true, Restrict = restrict.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(x => x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToArray() };
    }

    static string Describe(GpuSettings s) => $"core {s.CoreOffset:+0;-0;0}, memory {s.MemoryOffset:+0;-0;0}" + (s.PowerWatts is { } p ? $", {p} W" : "") + (s.ClockCap is { } c ? $", cap {c} MHz" : "");

    void Games()
    {
        _games.Children.Clear(); if (S.Games.Games.Count == 0) _games.Children.Add(Ui.Dim("No games yet. Scan above, or add one yourself."));
        foreach (var g in S.Games.Games)
        {
            var parts = new[] { g.PowerPlan is { } p ? Power.Schemes().FirstOrDefault(s => s.Id.ToString() == p)?.Name : null, g.Priority is { } r ? ProcessControl.PriorityName(r) + " priority" : null, g.Cores != CoreChoice.Default ? g.Cores switch { CoreChoice.PerformanceCores => "P-cores", CoreChoice.CacheCores => "large-cache cores", _ => "E-cores" } : null, g.Gpu is { } u ? "GPU " + Describe(u) : null, g.Profile, g.Restrict.Length > 0 ? $"slows {g.Restrict.Length} apps" : null, g.PauseDownloads ? "limits downloads" : null, g.QuietWifi ? "pauses Wi-Fi scanning" : null }.OfType<string>().ToList();
            _games.Children.Add(Ui.Columns([1, 0], Ui.Stack(Ui.Text(g.Name, bold: true), Ui.Dim(parts.Count == 0 ? "No actions chosen" : string.Join(", ", parts)), Ui.Dim(g.Path, 11.5)),
                Ui.Row(Ui.Button("Measure FPS", () => MainWindow.Go("Benchmarks", "fps:" + g.Exe)), Ui.Button("Edit", () => { if (Edit(g) is { } e) { S.Games.Save(S.Games.Games.Select(x => x == g ? e : x).ToList()); Games(); } }), Ui.Button("Remove", () => { S.Games.Save(S.Games.Games.Where(x => x != g).ToList()); S.Store.Set("games.ignored", S.Store.Get("games.ignored", new List<string>()).Append(g.Path).Distinct().ToList()); Games(); }))).Gap(8, 0, 8));
        }
    }

    void State()
    {
        _state.Text = S.SafeMode ? "Off in safe mode." : !S.Games.Enabled ? "Off." : S.Games.Active is { } g ? $"{g.Name} is running with its settings applied." : "Waiting for a game from your list. APEX must be open or running in the background.";
        _log.Children.Clear(); lock (S.Activity) foreach (var a in S.Activity.Take(12)) _log.Children.Add(Ui.Dim(a).Gap(2, 0, 2)); if (_log.Children.Count == 0) _log.Children.Add(Ui.Dim("Nothing yet."));
    }
    void Later() => Dispatcher.InvokeAsync(State);
    public override void Shown(string? a) { S.ActivityChanged += Later; S.Games.Changed += Later; _mode.IsChecked = S.Games.Enabled; _auto.IsChecked = S.Store.Get("games.auto", false); Games(); State(); }
    public override void Hidden() { S.ActivityChanged -= Later; S.Games.Changed -= Later; }
}

public sealed class ProcessPage : Page
{
    readonly DataGrid _t = Ui.Table(400, ("Name", "Name", 2.4, null), ("PID", "Pid", .8, "{0}"), ("CPU %", "Cpu", .8, "{0:0.0}"), ("Memory (MB)", "Mb", 1, "{0:N0}"), ("I/O (KB/s)", "Io", 1, "{0:N0}"), ("Threads", "Threads", .8, "{0}"));
    readonly TextBox _q = new() { Width = 240, HorizontalAlignment = HorizontalAlignment.Left }; readonly StackPanel _rules = new(); readonly TextBlock _bal = Ui.Dim("");
    sealed record Row(string Name, int Pid, double Cpu, double Mb, double Io, int Threads);

    public ProcessPage()
    {
        Ui.Named(_q, "Filter processes"); _q.TextChanged += (_, _) => Fill(); _q.ToolTip = "Filter by name"; var b = S.Balancer.Settings;
        (string, uint)[] pr = [("Idle", Win32.Idle), ("Below normal", Win32.BelowNormal), ("Normal", Win32.Normal), ("Above normal", Win32.AboveNormal), ("High", Win32.High)]; var prio = Ui.Combo(pr.Select(x => x.Item1).ToList(), "Normal"); var groups = ProcessControl.Choices(S.Hardware.Cpu); var core = Ui.Combo(groups.Select(x => x.Label).ToList()); core.SelectedIndex = 0; core.IsEnabled = groups.Count > 1;
        var eco = Ui.Toggle("Efficiency mode", false, _ => { }); _t.SelectionChanged += (_, _) => { if (_t.SelectedItem is Row r) try { var p = Win32.GetPriority(r.Pid); prio.SelectedItem = ProcessControl.PriorityName(p); } catch (Win32Exception) { } };
        Row Sel() => _t.SelectedItem as Row ?? throw new InvalidOperationException("Select a process first."); ProcessRule Rule(Row r) => new(r.Name, pr[Math.Max(0, prio.SelectedIndex)].Item2, groups[Math.Max(0, core.SelectedIndex)].Choice, eco.IsChecked == true);
        void Guard(Row r) { if (ProcessControl.Protected.Contains(r.Name)) throw new InvalidOperationException($"{r.Name} is a system, security or anti-cheat process, so APEX leaves it alone."); }
        void Set(BalancerSettings n) { S.Balancer.Settings = n; S.Store.Set("balancer", n); }
        var (lp, ls) = Ui.Slider("Act when total CPU use is above", 50, 95, b.SystemLoad, 5, v => $"{v:0}%"); var (pp, ps) = Ui.Slider("on background apps using more than", 5, 50, b.ProcessLoad, 1, v => $"{v:0}%"); ls.ValueChanged += (_, e) => Set(S.Balancer.Settings with { SystemLoad = (int)e.NewValue }); ps.ValueChanged += (_, e) => Set(S.Balancer.Settings with { ProcessLoad = (int)e.NewValue });
        Add(Ui.Card("Automatic balancing", Ui.Toggle("Lower background apps that compete with what you are using", b.Enabled, v => Set(S.Balancer.Settings with { Enabled = v })), lp, pp, Ui.Toggle("Also use Windows efficiency mode on them", b.UseEfficiencyMode, v => Set(S.Balancer.Settings with { UseEfficiencyMode = v })), _bal.Gap(top: 6)),
            Ui.Card("Processes", _q.Gap(bottom: 10), _t, Ui.Wrap(prio.Gap(right: 8), core.Gap(right: 14), eco.Gap(right: 14), Ui.Button("Apply now", () => { var r = Sel(); Guard(r); ProcessControl.Apply(r.Pid, Rule(r), S.Hardware.Cpu); if (core.SelectedIndex == 0) Win32.SetCpuSets(r.Pid, []); if (eco.IsChecked != true) Win32.SetEfficiency(r.Pid, null); MainWindow.Toast($"{r.Name}: {Rule(r).Summary}. Lasts until it closes."); }, "Primary"),
                Ui.Button("Always apply to this app", () => { var r = Sel(); Guard(r); var l = S.Store.Get("rules", new List<ProcessRule>()); l.RemoveAll(x => x.Exe.Equals(r.Name, StringComparison.OrdinalIgnoreCase)); l.Add(Rule(r)); S.Store.Set("rules", l); S.ResetRules(); Rules(); MainWindow.Toast($"Rule saved for {r.Name}."); }),
                Ui.Button("Pin to exact cores", Affinity)).Gap(top: 12), Ui.Dim("CPU core choices use CPU Sets, a preference Windows can override. Pinning is strict and can hurt performance. Real-time priority is not offered.").Gap(top: 10)),
            Ui.Card("Saved rules", _rules));

        void Affinity()
        {
            var r = Sel(); Guard(r); var now = Win32.GetAffinity(r.Pid); var boxes = Enumerable.Range(0, Math.Min(64, Environment.ProcessorCount)).Select(i => new CheckBox { Content = Ui.Text("CPU " + i), IsChecked = (now >> i & 1) == 1, Width = 110, Margin = new(0, 4, 0, 4) }).ToArray(); var w = new WrapPanel(); foreach (var x in boxes) w.Children.Add(x);
            if (new Dialog($"Pin {r.Name}", w, "Apply").ShowDialog() != true) return;
            var mask = boxes.Select((x, i) => x.IsChecked == true ? 1UL << i : 0).Aggregate(0UL, (a, c) => a | c); if (mask == 0) throw new InvalidOperationException("Choose at least one core."); Win32.SetAffinity(r.Pid, mask); MainWindow.Toast($"{r.Name} pinned until it closes.");
        }
    }

    void Rules()
    {
        _rules.Children.Clear(); var l = S.Store.Get("rules", new List<ProcessRule>()); if (l.Count == 0) _rules.Children.Add(Ui.Dim("No rules. Select a process above and choose Always apply."));
        foreach (var r in l) _rules.Children.Add(Ui.Columns([1, 0], Ui.Stack(Ui.Text(r.Exe, bold: true), Ui.Dim(r.Summary)), Ui.Button("Remove", () => { S.Store.Set("rules", S.Store.Get("rules", new List<ProcessRule>()).Where(x => x.Exe != r.Exe).ToList()); Rules(); })).Gap(5, 0, 5));
    }

    void Fill()
    {
        var keep = (_t.SelectedItem as Row)?.Pid; var sort = _t.Items.SortDescriptions.ToList(); var rows = S.Processes.Where(p => p.Name.Contains(_q.Text, StringComparison.OrdinalIgnoreCase)).Select(p => new Row(p.Name, p.Pid, Math.Round(p.Cpu, 1), p.Private / 1048576.0, p.IoBytesPerSecond / 1024.0, p.Threads)).OrderByDescending(r => r.Cpu).ThenByDescending(r => r.Mb).ToList();
        _t.ItemsSource = rows; foreach (var s in sort) _t.Items.SortDescriptions.Add(s); if (keep is not null) _t.SelectedItem = rows.FirstOrDefault(r => r.Pid == keep);
        var n = S.Balancer.Restrained; _bal.Text = S.SafeMode ? "Off in safe mode." : n.Count > 0 ? "Currently lowered: " + string.Join(", ", n) : "Nothing is lowered right now. System, audio, security and anti-cheat processes are never touched.";
    }
    void Later() => Dispatcher.InvokeAsync(Fill, DispatcherPriority.Background);
    public override void Shown(string? a) { S.ProcessesUpdated += Later; Fill(); Rules(); }
    public override void Hidden() => S.ProcessesUpdated -= Later;
}

public sealed class BenchmarkPage : Page
{
    readonly StackPanel _result = new(), _history = new(), _fpsOut = new(); readonly TextBlock _status = Ui.Dim(""); readonly ProgressBar _bar = new() { IsIndeterminate = true, Visibility = Visibility.Collapsed }; CancellationTokenSource? _cts;
    static readonly BenchmarkKind[] Kinds = [BenchmarkKind.Cpu, BenchmarkKind.Memory, BenchmarkKind.Storage, BenchmarkKind.Gpu, BenchmarkKind.Latency, BenchmarkKind.Bufferbloat, BenchmarkKind.Background];
    static string Title(BenchmarkKind k) => k switch { BenchmarkKind.Latency => "Network latency", BenchmarkKind.Bufferbloat => "Bufferbloat (uses data)", BenchmarkKind.Background => "Background load", BenchmarkKind.Cpu => "CPU", BenchmarkKind.Gpu => "GPU", _ => k.ToString() };
    readonly ComboBox _kind = Ui.Combo(Kinds.Select(Title).ToList(), Title(Kinds[0])), _tweak, _to = new ComboBox { Margin = new(8, 0, 8, 0) }.Labels(), _proc = Ui.Combo(Array.Empty<string>()), _secs = Ui.Combo(new[] { "30 seconds", "60 seconds", "120 seconds" }, "60 seconds"); readonly (Grid Panel, Slider Slider) _n = Ui.Slider("Trials per side", 3, 15, 5, 1, v => $"{v:0}");
    readonly List<TweakDefinition> _list; FrameStats? _before;

    public BenchmarkPage()
    {
        _list = S.Engine.Catalog.Where(d => d.Benchmark is not (BenchmarkKind.None or BenchmarkKind.Frames) && d.Restart is RestartNeed.None or RestartNeed.AdapterRestart && d.Benchmark != BenchmarkKind.None && d.Benchmark != BenchmarkKind.Frames).ToList();
        _tweak = Ui.Combo(_list.Select(d => d.Name).ToList(), null, _ => { if (_tweak!.SelectedIndex >= 0) { var d = _list[_tweak.SelectedIndex]; _to.ItemsSource = d.Operation.Options; _to.SelectedItem = d.Operation.Options.First(o => o.Key == d.RecommendedKey); } }); _tweak.Width = 340;
        Add(Ui.Card("Test one change", Ui.Dim("Measures, applies the change, measures again and compares. A result counts only when it is larger than normal variation. If things get worse, APEX offers to undo it."), Ui.Wrap(_tweak, _to, Ui.Button("Run test", TestTweak, "Primary")).Gap(top: 12), _n.Panel),
            Ui.Card("Measure now", Ui.Row(_kind.Gap(right: 8), Ui.Button("Run", async _ => await Busy(async ct => { var m = await Benchmarks.Run(Kinds[_kind.SelectedIndex], (int)_n.Slider.Value, new Progress<string>(Say), ct); foreach (var x in m) S.Store.AddBenchmark(x.Name, x.Unit, x.HigherIsBetter, "manual", x.Trials); Show(m); })), Ui.Button("Stop", () => _cts?.Cancel()))),
            Ui.Card("Result", _bar, _status, _result),
            Ui.Card("Frame rate in a game", Ui.Dim("Uses Intel's PresentMon, which listens to Windows graphics events. It does not touch the game. Start the game, play the same scene each time, and capture before and after a change."), Ui.Row(_proc.Gap(right: 8), Ui.Button("Refresh list", Procs), _secs.Gap(right: 8), Ui.Button("Capture before", b => Capture(true)), Ui.Button("Capture after", b => Capture(false))).Gap(top: 12), _fpsOut.Gap(top: 12)),
            Ui.Card("History", _history));
        _status.Text = "No measurement yet.";
    }

    void Say(string s) => _status.Text = s;
    async Task Busy(Func<CancellationToken, Task> f)
    {
        if (_cts is not null) { MainWindow.Toast("A benchmark is already running.", "Warn"); return; }
        _cts = new(); _bar.Visibility = Visibility.Visible; _result.Children.Clear();
        try { await f(_cts.Token); Say($"Finished at {DateTime.Now:t}."); } catch { Say("Stopped."); throw; } finally { _cts = null; _bar.Visibility = Visibility.Collapsed; History(); }
    }
    void Show(List<Metric> m) { _result.Children.Add(Ui.Facts([.. m.Select(x => (x.Name, $"{x.Trials.Average():N1} {x.Unit}, varies {Stats.Cv(x.Trials):0.0}% over {x.Trials.Length} trials"))]).Gap(top: 8)); }

    static (string, string) Word(Verdict v) => v switch { Verdict.Improved => ("Improved", "Good"), Verdict.Degraded => ("Worse", "Bad"), Verdict.NoDifference => ("No measurable difference", "Dim"), _ => ("Inconclusive", "Warn") };

    async Task TestTweak(Button _)
    {
        if (_tweak.SelectedIndex < 0 || _to.SelectedItem is not TweakOption o) { MainWindow.Toast("Choose a setting first.", "Warn"); return; }
        var d = _list[_tweak.SelectedIndex]; var s = await Task.Run(() => S.Engine.Status(d));
        if (!s.IsAvailable) { MainWindow.Toast(s.Unavailable!, "Warn"); return; } if (s.CurrentKey == o.Key) { MainWindow.Toast($"{d.Name} is already set to {o.Label}.", "Warn"); return; }
        await Busy(async ct =>
        {
            var n = (int)_n.Slider.Value; var p = new Progress<string>(x => Say(x)); var a = await Benchmarks.Run(d.Benchmark, n, p, ct); var r = (await S.Engine.ApplyAsync([(d.Id, o.Key)]))[0];
            if (!r.Success) throw new InvalidOperationException(r.Message);
            List<Metric> b;
            try { Say("Waiting for the change to settle"); await Task.Delay(d.Restart == RestartNeed.AdapterRestart ? 12000 : 3000, ct); b = await Benchmarks.Run(d.Benchmark, n, p, ct); }
            catch { await S.Engine.RollbackAsync(d.Id); MainWindow.Toast("The test did not finish, so the change was undone.", "Warn"); throw; }
            var worse = false; var better = false;
            foreach (var (x, y) in a.Zip(b))
            {
                S.Store.AddBenchmark(x.Name, x.Unit, x.HigherIsBetter, $"before {d.Id}", x.Trials); S.Store.AddBenchmark(y.Name, y.Unit, y.HigherIsBetter, $"after {d.Id}={o.Key}", y.Trials);
                var c = Stats.Compare(x.Trials, y.Trials, x.HigherIsBetter, x.MinEffect); worse |= c.Verdict == Verdict.Degraded; better |= c.Verdict == Verdict.Improved; var (w, col) = Word(c.Verdict);
                _result.Children.Add(Ui.Stack(Ui.Wrap(Ui.Text(x.Name, bold: true).Gap(right: 10), Ui.Chip(w, col)), Ui.Text($"{c.BeforeMean:N1} to {c.AfterMean:N1} {x.Unit}"), Ui.Dim(c.Explanation)).Gap(8, 0, 4));
            }
            if (worse && Dialog.Ask("Performance got worse", $"{d.Name} set to {o.Label} made at least one result measurably worse. Undo it?", "Undo the change")) await S.Engine.RollbackAsync(d.Id);
            else if (!better && !worse && Dialog.Ask("No clear benefit", $"{d.Name} set to {o.Label} did not measurably improve anything. Undo it?", "Undo the change")) await S.Engine.RollbackAsync(d.Id);
        });
    }

    void Procs()
    {
        var shown = System.Diagnostics.Process.GetProcesses().Where(p => { try { return p.MainWindowHandle != 0 && p.Id != Environment.ProcessId; } catch (InvalidOperationException) { return false; } }).Select(p => $"{p.ProcessName}.exe ({p.Id})").Order().ToList();
        _proc.ItemsSource = shown; _proc.SelectedItem = shown.FirstOrDefault(x => S.Games.Games.Any(g => x.StartsWith(g.Exe + " ", StringComparison.OrdinalIgnoreCase))) ?? shown.FirstOrDefault();
    }

    async Task Capture(bool before)
    {
        if (_proc.SelectedItem is not string p) { MainWindow.Toast("Choose the game first.", "Warn"); return; }
        var pid = int.Parse(p[(p.LastIndexOf('(') + 1)..^1]); var sec = int.Parse(((string)_secs.SelectedItem).Split(' ')[0]); if (before) _fpsOut.Children.Clear();
        var wait = Ui.Dim($"Capturing {sec} seconds. Switch to the game now."); _fpsOut.Children.Add(wait); FrameData d;
        try { d = await S.Broker.Call<FrameData>("frames", new FrameArgs(pid, sec), sec + 40) ?? new([], []); } finally { _fpsOut.Children.Remove(wait); }
        var s = FrameStats.From(d); var g = new Graph(140, null, " ms"); g.Set(("Frame time", before ? "Accent" : "Good", d.FrameMs));
        _fpsOut.Children.Add(Ui.Stack(Ui.Text(before ? "Before" : "After", 14, bold: true), g.Gap(top: 6), Ui.Facts(("Average", $"{s.AvgFps:0.0} FPS over {s.Frames:N0} frames"), ("1% low", $"{s.Low1Fps:0.0} FPS"), ("0.1% low", s.Frames >= 3000 ? $"{s.Low01Fps:0.0} FPS" : $"{s.Low01Fps:0.0} FPS (few frames; capture longer)"), ("Frame time", $"{s.AvgMs:0.0} ms average, {s.P99Ms:0.0} ms at the 99th percentile"), ("Stutters", $"{s.StutterPercent:0.00}% of frames"), ("Limit", s.Bottleneck)).Gap(top: 6)).Gap(bottom: 14));
        // Ten equal slices act as trials, so the comparison knows how much the scene itself varies.
        double[] Slices(Func<double[], double> f) => d.FrameMs.Chunk(Math.Max(1, d.FrameMs.Length / 10)).Take(10).Select(f).ToArray(); var fps = Slices(c => 1000 / c.Average()); var low = Slices(c => 1000 / c.OrderDescending().Take(Math.Max(1, c.Length / 100)).Average());
        S.Store.AddBenchmark("FPS " + p.Split(' ')[0], "FPS", true, before ? "before" : "after", fps); S.Store.AddBenchmark("1% low " + p.Split(' ')[0], "FPS", true, before ? "before" : "after", low);
        if (before) { _before = s; (_fps, _low) = (fps, low); }
        else if (_before is not null) foreach (var (n, a, b) in new[] { ("Average FPS", _fps, fps), ("1% low", _low, low) }) { var c = Stats.Compare(a, b, true, 2); var (w, col) = Word(c.Verdict); _fpsOut.Children.Add(Ui.Row(Ui.Text(n, bold: true).Gap(right: 10), Ui.Chip(w, col), Ui.Dim(c.Explanation)).Gap(4, 0, 4)); }
        History();
    }
    double[] _fps = [], _low = [];

    void History()
    {
        _history.Children.Clear(); var all = S.Store.Benchmarks(); if (all.Count == 0) { _history.Children.Add(Ui.Dim("Results you collect appear here.")); return; }
        foreach (var g in all.GroupBy(b => b.Metric))
        {
            var o = g.Reverse().ToList(); var last = o[^1];
            var line = Ui.Columns([1.3, 0], Ui.Text(g.Key, bold: true), Ui.Dim($"latest {last.Mean:N1} {last.Unit}, {o.Count} runs")).Gap(top: 8); _history.Children.Add(line);
            if (o.Count > 1) { var gr = new Graph(80, null) { XLabel = (i, _) => $"{o[i].CreatedUtc.ToLocalTime():g}, {o[i].Tag}" }; gr.Set((last.Unit, "Accent", o.Select(b => b.Mean).ToArray())); _history.Children.Add(gr.Gap(top: 4)); }
        }
    }

    public override void Shown(string? a)
    {
        Procs(); History(); if (a is null) return;
        if (a.StartsWith("fps:")) { if (_proc.Items.Cast<string>().FirstOrDefault(x => x.StartsWith(a[4..] + " ", StringComparison.OrdinalIgnoreCase)) is { } x) _proc.SelectedItem = x; else MainWindow.Toast("Start the game, then press Refresh list.", "Warn"); }
        else if (_list.FindIndex(d => d.Id == a) is var i and >= 0) _tweak.SelectedIndex = i; else MainWindow.Toast("This setting needs a restart, so compare it with Measure now before and after restarting.", "Warn");
    }
    public override void Hidden() { }
}
