using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Apex.App.Controls;
using Apex.Core.Bench;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.Native;
using Apex.Core.Privileged;
using Apex.Core.Tweaks;
using Apex.Core.WindowsTools;

namespace Apex.App.Pages;

public sealed class CpuPage : Page
{
    readonly Graph _g = new(150, 100, "%"); readonly List<(ProgressBar Bar, TextBlock Text)> _cores = []; readonly TextBlock _state = Ui.Text(""); readonly StackPanel _sensors = new(); readonly StackPanel _plans = new();

    public CpuPage()
    {
        var c = S.Hardware.Cpu; var grid = new UniformGrid { Columns = 4 }; var top = c.Sets.Count > 0 ? c.Sets.Max(s => s.Efficiency) : 0;
        for (var i = 0; i < c.Threads; i++)
        {
            var set = c.Sets.FirstOrDefault(s => s.Logical == i); var bar = new ProgressBar { Maximum = 100 }; var t = Ui.Display("0%", 13);
            _cores.Add((bar, t)); grid.Children.Add(Ui.Stack(Ui.Columns([1, 0], Ui.Dim($"{(set is null ? "Thread" : c.IsHybrid ? set.Efficiency == top ? "P-core" : "E-core" : c.MixedCache ? set.L3 == c.Sets.Max(x => x.L3) ? "Large cache" : "Thread" : "Thread")} {i}", 12), t), bar.Gap(top: 4)).Gap(6, 18, 6));
        }
        Add(Ui.Card(c.Name, _g, _state.Gap(top: 8)), Ui.Card("Cores", grid),
            Ui.Card("Temperature and power", Ui.Dim(ExtraSensors.PawnIoInstalled ? "Read through the PawnIO driver. Needs administrator permission." : "Windows does not expose CPU core temperature. APEX can read it through PawnIO, a signed driver you install yourself from pawnio.eu. APEX never installs a driver."),
                _sensors, Ui.Row(Ui.Button("Read sensors", async _ =>
                {
                    var r = await S.Broker.Call<List<SensorReading>>("sensors") ?? []; _sensors.Children.Clear();
                    var cpu = r.Where(x => x.Type is "Temperature" or "Power" or "Fan").ToList();
                    if (cpu.Count == 0) MainWindow.Toast("No extra sensors are readable without PawnIO.", "Warn");
                    else _sensors.Children.Add(Ui.Facts([.. cpu.Take(40).Select(x => ($"{x.Name}", $"{x.Value} {(x.Type == "Temperature" ? "°C" : x.Type == "Power" ? "W" : "RPM")} ({x.Hardware})"))]));
                }), Ui.Button("PawnIO website", () => Ui.Open("https://pawnio.eu"), "Link")).Gap(top: 10)),
            Ui.Card("Power plans", _plans),
            new TweakList(d => d.Category == Categories.Power),
            Ui.Card("CPU undervolting", Ui.Dim("Not available in APEX. Intel and AMD offer no public interface for changing CPU voltage from other programs. Use the BIOS, Intel XTU or AMD Ryzen Master; locked CPUs and recent microcode may block it there too.")));
        Plans();
    }

    void Plans()
    {
        _plans.Children.Clear();
        var active = Power.ActiveScheme();
        foreach (var p in Power.Schemes())
        {
            var row = Ui.Row(Ui.Text(p.Name + (p.Id == active ? "  (active)" : ""), color: p.Id == active ? "Fg" : "Dim").Gap(right: 12));
            if (p.Id != active)
            {
                row.Children.Add(Ui.Button("Use", async _ => { foreach (var r in await S.Engine.ApplyAsync([("pow.plan", p.Id.ToString())])) MainWindow.Toast(r.Success ? $"{p.Name} is active." : r.Message, r.Success ? "Good" : "Bad"); Plans(); }, "Link"));
                if (p.Name.StartsWith(Power.ApexPrefix)) row.Children.Add(Ui.Button("Delete", () => { if (Dialog.Ask($"Delete {p.Name}?", "This removes the plan APEX created.", "Delete", true)) { Power.DeleteApexScheme(p.Id); Plans(); } }, "Link"));
            }
            _plans.Children.Add(row.Gap(3, 0, 3));
        }
        var box = new TextBox { Width = 200, Text = "Gaming", MaxLength = 30, Margin = new(0, 0, 8, 0) };
        _plans.Children.Add(Ui.Row(box, Ui.Button("Create from active plan", () =>
        {
            if (box.Text.Trim().Length == 0) { MainWindow.Toast("Give the plan a name.", "Warn"); return; }
            Power.Duplicate(Power.ActiveScheme(), Power.ApexPrefix + box.Text.Trim()); Plans(); MainWindow.Toast("Plan created. Switch to it, then tune it below; your other plans stay unchanged.");
        })).Gap(top: 10));
    }

    public override void Shown(string? a) { S.Telemetry.Updated += On; Draw(S.Telemetry.Latest); Plans(); }
    public override void Hidden() => S.Telemetry.Updated -= On;
    void On(Sample s) => Dispatcher.InvokeAsync(() => Draw(s), DispatcherPriority.Background);
    void Draw(Sample s)
    {
        for (var i = 0; i < Math.Min(_cores.Count, s.Cores.Length); i++) { _cores[i].Bar.Value = s.Cores[i]; _cores[i].Text.Text = $"{s.Cores[i]:0}%"; }
        _g.Set(("CPU", "Accent", S.Telemetry.History().Select(x => x.Cpu).ToArray()));
        _state.Text = $"{s.CpuMhz / 1000:0.00} GHz average. " + (s.CpuLimitPercent is < 99 and var l ? $"Firmware limits the CPU to {l:0}%: heat, power or current." : "No thermal or power limit active.");
        _state.Res(TextBlock.ForegroundProperty, s.CpuLimitPercent is < 99 ? "Warn" : "Dim");
    }
}

public sealed class GpuPage : Page
{
    readonly GpuCaps? _c = S.Gpu; readonly TextBlock _live = Ui.Dim(""), _hot = Ui.Dim(""), _test = Ui.Dim(""); readonly Graph _g = new(150, 100); readonly ProgressBar _bar = new() { Maximum = 1, Visibility = Visibility.Collapsed };
    Slider? _core, _mem, _pow, _tl, _cap; CheckBox? _useCap; FanCurveEditor? _curve; CancellationTokenSource? _cts; ExtraSensors? _extra; int _tick;

    public GpuPage()
    {
        Add(Ui.Card(_c?.Name ?? S.Hardware.MainGpu?.Name ?? "No GPU found", _g, Graph.Legend(("Load %", "Accent"), ("Temperature °C", "Warn")).Gap(top: 8), _live.Gap(top: 8), _hot.Gap(top: 4)));
        if (_c is null) { Add(Advice(S.Hardware.MainGpu)); if (S.Hardware.Gpus.Count > 0) Add(Stability()); }
        else { Add(Tuning(_c), Stability(), Fans(_c), Undervolt(_c)); if (NvidiaProfiles.Available()) Add(Driver()); }
        Add(new TweakList(d => d.Category == Categories.Gpu));
    }

    /// <summary>APEX cannot change these cards, so say what the maker's own app offers instead of showing dead controls.</summary>
    static UIElement Advice(GpuInfo? g) => g?.Vendor switch
    {
        "AMD" => Ui.Card("Raise the frame rate with AMD Software", Ui.Text("APEX reads this card's sensors but does not change its clocks, power or fans. AMD Software: Adrenalin Edition can. For more frames, look at these there:"),
            Ui.Facts(("HYPR-RX", "One switch for the features below that your card and game support."), ("Radeon Super Resolution", "Renders at a lower resolution and scales up. A clear gain when the GPU is the limit, with a softer image. RX 5000 or newer, exclusive fullscreen."),
                ("Radeon Anti-Lag", "Lowers input delay when the GPU is the limit. It does not add frames."), ("Fluid Motion Frames", "Adds generated frames. Motion looks smoother, but input delay goes up."), ("Smart Access Memory", g.ResizableBar switch { true => "On.", false => "Off. Enable Resizable BAR in the BIOS.", _ => "Not reported for this chip." })).Gap(top: 8),
            Ui.Row(Ui.Button("About HYPR-RX", () => Ui.Open("https://www.amd.com/en/products/software/adrenalin/hypr-rx.html"), "Link"), Ui.Button("AMD drivers", () => Ui.Open("https://www.amd.com/en/support/download/drivers.html"), "Link")).Gap(top: 8)),
        "Intel" => Ui.Card("Raise the frame rate with Intel Graphics Software", Ui.Text("APEX reads this chip's sensors where the driver allows it, but does not change its clocks, power or fans. Intel Graphics Software can on Arc cards."),
            Ui.Facts(("XeSS", "Turn it on in games that offer it. It renders at a lower resolution and scales up."), ("Resizable BAR", g.ResizableBar switch { true => "On.", false => "Off. Intel says Arc cards need it for best performance. Enable it in the BIOS.", _ => "Does not apply to integrated graphics." }),
                ("Memory", g.Integrated ? "Integrated graphics use system memory, so two matched modules and XMP help more than any setting." : "This card has its own memory.")).Gap(top: 8), Ui.Row(Ui.Button("Intel on Resizable BAR", () => Ui.Open("https://www.intel.com/content/www/us/en/support/articles/000092416/graphics.html"), "Link")).Gap(top: 8)),
        "NVIDIA" => Ui.Card("Tuning is not available", Ui.Text("The NVIDIA driver did not answer. Install the current driver from NVIDIA, then restart APEX.")),
        _ => Ui.Card("Tuning is not available", Ui.Text("APEX found no graphics card it can tune."))
    };

    // ---- Clocks and limits

    UIElement Tuning(GpuCaps c)
    {
        var cur = S.Telemetry.Nvml!.Current(c); var s = new StackPanel();
        void Row(string label, GpuRange? r, int lo, int hi, double v, double tick, string unit, string key, Action<Slider> set)
        {
            if (r is null) { s.Children.Add(Ui.Columns([1.1, 2.6], Ui.Text(label, color: "Dim"), Ui.Dim(c.Reasons.GetValueOrDefault(key, "Not supported by this card or driver."))).Gap(6, 0, 6)); return; }
            var (p, sl) = Ui.Slider(label, Math.Max(r.Min, lo), Math.Min(r.Max, hi), v, tick, x => key is "core" or "memory" ? $"{x:+0;-0;0} {unit}" : $"{x:0} {unit}"); s.Children.Add(p); set(sl);
        }
        Row("Core clock offset", c.CoreOffset, GpuSettings.MinCore, GpuSettings.MaxCore, cur.CoreOffset, 5, "MHz", "core", x => _core = x); Row("Memory clock offset", c.MemoryOffset, GpuSettings.MinMemory, GpuSettings.MaxMemory, cur.MemoryOffset, 25, "MHz", "memory", x => _mem = x);
        Row("Power limit", c.PowerWatts, 0, 9999, cur.PowerWatts ?? c.DefaultPowerWatts, 1, "W", "power", x => _pow = x); Row("Temperature limit", c.TempLimit, 0, 100, cur.TempLimit ?? c.DefaultTempLimit, 1, "°C", "temp", x => _tl = x);
        if (c.ClockCap is { } k)
        {
            _useCap = Ui.Toggle("Cap the core clock", false, on => _cap!.IsEnabled = on);
            var (p, sl) = Ui.Slider("Highest core clock", Math.Max(k.Min, 600), k.Max, Math.Min(k.Max, 1800), 15, x => $"{x:0} MHz"); sl.IsEnabled = false; _cap = sl; s.Children.Add(_useCap); s.Children.Add(p);
        }
        s.Children.Add(Ui.Row(Ui.Button("Apply", async _ => await ApplyWithCountdown(Read()), "Primary"), Ui.Button("Reset to stock", async _ => { await S.Broker.Call("gpu.reset"); Load(new() { PowerWatts = c.DefaultPowerWatts, TempLimit = c.DefaultTempLimit }); MainWindow.Toast("GPU is at stock settings."); }), Ui.Button("Find a stable core offset", Wizard)).Gap(top: 12));
        s.Children.Add(Ui.Dim("New settings revert after 15 seconds unless you keep them, even if the screen goes black or APEX freezes. They last until you restart Windows. Ctrl+Alt+Shift+F12 resets everything.").Gap(top: 10));
        return Ui.Card("Clocks and limits", s);
    }

    GpuSettings Read() => new() { CoreOffset = (int)(_core?.Value ?? 0), MemoryOffset = (int)(_mem?.Value ?? 0), PowerWatts = _pow is null ? null : (int)_pow.Value, TempLimit = _tl is null ? null : (int)_tl.Value, ClockCap = _useCap?.IsChecked == true ? (int)_cap!.Value : null };
    void Load(GpuSettings s)
    {
        if (_core is not null) _core.Value = s.CoreOffset; if (_mem is not null) _mem.Value = s.MemoryOffset; if (_pow is not null && s.PowerWatts is { } p) _pow.Value = p; if (_tl is not null && s.TempLimit is { } t) _tl.Value = t;
        if (_useCap is not null) { _useCap.IsChecked = s.ClockCap is not null; _cap!.IsEnabled = s.ClockCap is not null; if (s.ClockCap is { } k) _cap.Value = k; }
    }

    async Task ApplyWithCountdown(GpuSettings s)
    {
        await S.Broker.Call("gpu.apply", new GpuArgs(s, 17));
        if (Dialog.Countdown("Keep these GPU settings?", "If you see flicker, artifacts or a black screen, do nothing. The previous settings return by themselves.", 15))
        { await S.Broker.Call("gpu.confirm"); S.Store.Set("gpu.last", s); MainWindow.Toast("GPU settings kept until the next restart."); }
        else { await S.Broker.Call("gpu.revert"); Load(S.Telemetry.Nvml!.Current(_c!)); MainWindow.Toast("Previous GPU settings restored.", "Warn"); }
    }

    // ---- Stability

    UIElement Stability() => Ui.Card("Stability test", Ui.Dim("Runs a repeatable Direct3D calculation and checks every result. A wrong result means the clocks are too high. Passing is a good sign, not proof: games stress other parts of the card, so test those too."), _bar.Gap(top: 12), _test.Gap(top: 8),
        Ui.Row(Ui.Button("Test for 1 minute", b => Stress(1)), Ui.Button("Test for 10 minutes", b => Stress(10)), Ui.Button("Stop", () => _cts?.Cancel())).Gap(top: 10));

    int? Temp() => S.Telemetry.Latest.Gpu?.Temp;

    async Task Stress(int minutes)
    {
        if (_cts is not null) { MainWindow.Toast("A test is already running.", "Warn"); return; }
        _cts = new(); _bar.Visibility = Visibility.Visible; _test.Text = "Testing..."; var p = new Progress<double>(v => _bar.Value = v);
        try
        {
            // Two references must agree, otherwise the current clocks are already failing.
            var r = await Task.Run(() => { using var g = new GpuCompute(); var a = g.Reference(); return a != g.Reference() ? new StressResult(false, "Two identical runs gave different results. These clocks are not stable.", default, 2, 0) : g.Stress(TimeSpan.FromMinutes(minutes), a, Temp, p, _cts.Token); });
            _test.Text = $"{(r.Passed ? "Passed" : "Stopped")}: {r.Message}{(r.PeakTemp > 0 ? $" Peak temperature {r.PeakTemp} °C." : "")}"; _test.Res(TextBlock.ForegroundProperty, r.Passed ? "Good" : "Warn");
        }
        finally { _cts = null; _bar.Visibility = Visibility.Collapsed; }
    }

    /// <summary>Raises the offset in small steps. Settings stay unconfirmed the whole time, so a hang always ends at stock.</summary>
    async Task Wizard(Button _)
    {
        if (_c?.CoreOffset is null || _cts is not null) return;
        if (!Dialog.Ask("Find a stable core offset", "APEX raises the core clock in steps of 15 MHz, up to +150, and tests each step for 20 seconds. It stops at the first error and backs off by 30 MHz. This takes up to 5 minutes, and the screen may flicker or the driver may reset once. Save your work and close games first.\n\nMemory clocks are not tuned automatically because errors there are harder to detect.", "Start")) return;
        _cts = new(); _bar.Visibility = Visibility.Visible; var good = 0; var reason = "Reached the +150 MHz ceiling of this wizard.";
        try
        {
            await S.Broker.Call("gpu.reset");
            var stock = Read() with { CoreOffset = 0, MemoryOffset = 0, ClockCap = null };
            var reference = await Task.Run(() => { using var g = new GpuCompute(); return g.Reference(); });
            for (var o = 15; o <= 150; o += 15)
            {
                _test.Text = $"Testing +{o} MHz (stable so far: +{good})"; _bar.Value = o / 150.0;
                await S.Broker.Call("gpu.apply", new GpuArgs(stock with { CoreOffset = o }, 60));
                StressResult r;
                try { r = await Task.Run(() => { using var g = new GpuCompute(); return g.Stress(TimeSpan.FromSeconds(20), reference, Temp, null, _cts.Token, 84); }); } catch (GpuFailure e) { r = new(false, e.Message, default, 0, 0); }
                await S.Broker.Call("gpu.revert");
                if (_cts.IsCancellationRequested) throw new OperationCanceledException("Tuning cancelled. The GPU is at stock settings.");
                if (!r.Passed) { reason = r.Message; break; }
                good = o;
            }
            var pick = Math.Max(0, good - 30); _test.Text = $"Highest passing step: +{good} MHz. {reason} Suggested: +{pick} MHz.";
            Load(stock with { CoreOffset = pick });
            if (pick > 0) await ApplyWithCountdown(stock with { CoreOffset = pick });
        }
        finally { _cts = null; _bar.Visibility = Visibility.Collapsed; }
    }

    // ---- Fans

    UIElement Fans(GpuCaps c)
    {
        if (c.Fan is not { } r) return Ui.Card("Fans", Ui.Dim(c.Reasons["fan"]));
        var saved = S.Store.Get("gpu.curve", FanCurve.Default); _curve = new(FanCurve.Validate(saved, r) is null ? saved : FanCurve.Default, r); var note = Ui.Dim("Drag the points. The dashed line is the current temperature.");
        _curve.Changed += () => { note.Text = _curve.Problem ?? "Not applied yet."; note.Res(TextBlock.ForegroundProperty, _curve.Problem is null ? "Dim" : "Bad"); };
        var (p, sl) = Ui.Slider("Fixed speed", Math.Max(30, r.Min), r.Max, 60, 1, x => $"{x:0}%");
        return Ui.Card("Fans", _curve, note.Gap(6, 0, 10), Ui.Row(Ui.Button("Apply curve", async _ => { await S.Broker.Call("gpu.fan", new FanArgs("curve", 0, _curve.Points)); S.Store.Set("gpu.curve", _curve.Points); MainWindow.Toast("Fan curve active while APEX is open."); }, "Primary"),
            Ui.Button("Automatic fans", async _ => { await S.Broker.Call("gpu.fan", new FanArgs("auto", 0, null)); MainWindow.Toast("The graphics card controls its fans."); }), Ui.Button("Reset curve", () => _curve.Points = FanCurve.Default)),
            p.Gap(12), Ui.Row(Ui.Button("Apply fixed speed", async _ => { await S.Broker.Call("gpu.fan", new FanArgs("manual", (int)sl.Value, null)); MainWindow.Toast("Fixed fan speed active while APEX is open."); })), Ui.Dim("Fans go to 100% at 86 °C whatever you choose, and return to automatic when APEX closes.").Gap(top: 10));
    }

    UIElement Undervolt(GpuCaps c)
    {
        var s = Ui.Stack(Ui.Dim(c.Reasons["curve"]));
        if (c is { ClockCap: { } k, CoreOffset: not null })
            s.Children.Add(Ui.Row(Ui.Button("Fill in a mild undervolt", () => { Load(Read() with { CoreOffset = 90, ClockCap = Math.Min(k.Max, 1830) }); MainWindow.Toast("Filled in above: +90 MHz with an 1830 MHz cap. Review it, press Apply, then run the stability test."); })).Gap(top: 10));
        return Ui.Card("Undervolting", s);
    }

    // ---- Driver profiles

    UIElement Driver()
    {
        var games = new[] { "All games (base profile)" }.Concat(S.Games.Games.Select(g => g.Exe)).Distinct().ToList(); var rows = new StackPanel(); string? exe = null;
        var other = new TextBox { Width = 180, Margin = new(8, 0, 8, 0), ToolTip = "Executable name, for example cs2.exe" };
        async Task Show()
        {
            rows.Children.Clear(); Dictionary<uint, uint> v;
            try { v = await Task.Run(() => { using var p = new NvidiaProfiles(); return p.Read(exe); }); } catch (Exception e) { rows.Children.Add(Ui.Dim(e.Message)); return; }
            foreach (var d in NvidiaProfiles.Settings.Where(d => exe is null || d.Id != 0x00AC8497))
            {
                var now = v[d.Id]; var o = d.Options.Select(x => new TweakOption(x.Value.ToString(), x.Label)).ToList(); if (o.All(x => x.Key != now.ToString())) o.Insert(0, new(now.ToString(), $"Custom ({now})"));
                var cb = new ComboBox { ItemsSource = o, SelectedItem = o.First(x => x.Key == now.ToString()), Width = 240 }.Labels(); Ui.Named(cb, d.Name);
                cb.SelectionChanged += async (_, _) =>
                {
                    var val = uint.Parse(((TweakOption)cb.SelectedItem).Key); if (val == now) return;
                    try
                    {
                        var key = $"drs.{exe}|{d.Id}"; if (S.Store.Get<uint?>(key, null) is null) S.Store.Set<uint?>(key, now);
                        await S.Broker.Call("drs.set", new DriverArgs(exe, d.Id, val)); now = val; MainWindow.Toast($"{d.Name} set for {exe ?? "all games"}. Restart the game to use it.");
                    }
                    catch (Exception e) { MainWindow.Toast(e.Message, "Bad"); await Show(); }
                };
                rows.Children.Add(Ui.Columns([1, 0], Ui.Stack(Ui.Text(d.Name, bold: true), Ui.Dim(d.Description)).Gap(right: 16), cb).Gap(8, 0, 8));
            }
        }
        var pick = Ui.Combo(games, games[0], async x => { exe = (string)x! == games[0] ? null : (string)x!; await Show(); });
        rows.Loaded += async (_, _) => { if (rows.Children.Count == 0) await Show(); };
        return Ui.Card("NVIDIA driver profile", Ui.Row(pick, other, Ui.Button("Open", async _ => { if (NvidiaProfiles.Validate(other.Text, 0x1057EB71, 0) is { } bad) { MainWindow.Toast(bad, "Bad"); return; } exe = other.Text; await Show(); })), rows.Gap(top: 8));
    }

    public override void Shown(string? a) { S.Telemetry.Updated += On; Draw(S.Telemetry.Latest); }
    public override void Hidden() => S.Telemetry.Updated -= On;
    void On(Sample s) => Dispatcher.InvokeAsync(() => Draw(s), DispatcherPriority.Background);

    async void Draw(Sample s)
    {
        if (s.Gpu is not { } g) return;
        var h = S.Telemetry.History(); _g.Set(("Load", "Accent", h.Select(x => x.Gpu?.Load ?? double.NaN).ToArray()), ("Temperature", "Warn", h.Select(x => (double?)x.Gpu?.Temp ?? double.NaN).ToArray()));
        _live.Text = _c is null ? string.Join(", ", new[] { $"{g.Load:0}% load", $"{Ui.Bytes(g.VramUsed)} video memory in use", g.CoreMhz is { } cm ? $"{cm} MHz core" : null, g.MemoryMhz is { } mm ? $"{mm} MHz memory" : null, g.Temp is { } gt ? $"{gt} °C" : null, g.Watts is { } gw ? $"{gw:0} W" : null, g.FanPercent is { } gf ? $"fan {gf}%" : null }.OfType<string>()) + "." : $"{g.CoreMhz} MHz core, {g.MemoryMhz} MHz memory, {g.Temp} °C, {g.Watts:0} of {g.LimitWatts:0} W, fan {g.FanPercent}%, state P{g.PState}, PCIe {g.Pcie}. Limited by: {g.Limiter}.";
        if (_curve is not null) { _curve.CurrentTemp = g.Temp; _curve.InvalidateVisual(); }
        if (_tick++ % 5 != 0) return;
        try
        {
            var r = Telemetry.Of(await Task.Run(() => (_extra ??= new(true, false)).Read()), _c?.Name ?? S.Hardware.MainGpu?.Name, S.Hardware.Gpus.Count == 1); string? T(params string[] n) => r.FirstOrDefault(x => x.Type == "Temperature" && n.Any(k => x.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))?.Value.ToString("0");
            _hot.Text = $"Hotspot: {(T("Hot Spot", "Hotspot") is { } a ? a + " °C" : "not reported")}.   Memory temperature: {(T("Memory", "Junction") is { } b ? b + " °C" : "not reported by this card")}.   Resizable BAR: {((S.Hardware.MainGpu?.ResizableBar ?? _c?.ResizableBar) switch { true => "on", false => "off", _ => "unknown" })}.";
        }
        catch (Exception e) { Log.Error("gpu sensors", e); _hot.Text = "Extra GPU sensors are not available."; }
    }
}

public sealed class MemoryPage : Page
{
    readonly Graph _g = new(160, 100, "%"); readonly TextBlock _now = Ui.Text(""), _leaks = Ui.Dim(""); readonly DataGrid _top = Ui.Table(260, ("App", "Name", 2, null), ("Processes", "Count", 1, "{0}"), ("Private memory (MB)", "Mb", 1, "{0:N0}"), ("In RAM (MB)", "Ws", 1, "{0:N0}"));

    public MemoryPage()
    {
        var h = S.Hardware; var rule = S.Store.Get("memory.purge", new AppState.PurgeRule(false, 1024, 2048));
        var (fp, fs) = Ui.Slider("When free memory drops below", 256, 4096, rule.FreeMb, 256, v => $"{v:0} MB"); var (sp, ss) = Ui.Slider("and the standby list is above", 512, 16384, rule.StandbyMb, 512, v => $"{v:0} MB");
        void Save(bool on) => S.Store.Set("memory.purge", new AppState.PurgeRule(on, (int)fs.Value, (int)ss.Value));
        var auto = Ui.Toggle("Clear the standby list automatically under memory pressure", rule.Enabled, Save); fs.ValueChanged += (_, _) => Save(auto.IsChecked == true); ss.ValueChanged += (_, _) => Save(auto.IsChecked == true);
        Add(Ui.Card("Usage, last 5 minutes", _g, Graph.Legend(("In use", "Accent"), ("Standby (cache)", "Good"), ("Commit", "Warn")).Gap(top: 8), _now.Gap(top: 8)),
            Ui.Card("Standby list", Ui.Dim("Standby memory is cache that Windows hands to programs instantly, so it is not wasted. Clearing it makes files load from disk again. It helps only in the rare case where a game stutters while free memory is near zero."), auto.Gap(12), fp, sp,
                Ui.Dim("Runs at most every 5 minutes, and only while administrator access is active.").Gap(6, 0, 10), Ui.Row(Ui.Button("Clear now", async _ => { var b = S.Telemetry.Latest.Standby; await S.Broker.Call("mem.purge", new { low = false }); await Task.Delay(1500); MainWindow.Toast($"Standby list went from {Ui.Bytes(b)} to {Ui.Bytes(S.Telemetry.Latest.Standby)}."); })),
                Ui.Toggle("Tell me when memory is almost full", S.Store.Get("memory.notify", true), v => S.Store.Set("memory.notify", v)).Gap(10)),
            Ui.Card("Apps using the most memory", _top, _leaks.Gap(top: 10)),
            Ui.Card("Modules", Ui.Facts([.. h.Memory.Select(m => (m.Slot.Replace("Controller0-", ""), $"{Ui.Bytes(m.Bytes)}, {m.Maker} {m.Part}, running at {m.ConfiguredMhz} MT/s (rated {m.RatedMhz})")), ("Slots", $"{h.Memory.Count} of {h.MemorySlots} used" + (h.Memory.Count == 1 ? ": single channel, which halves memory bandwidth" : "")),
                ("XMP / EXPO", h.Memory.Any(m => m.ConfiguredMhz < m.RatedMhz) ? "Probably off: memory runs below its rated speed. Turn it on in the BIOS." : "Memory runs at the speed its firmware reports. Windows does not expose whether an XMP or EXPO profile is selected."), ("Timings", "Windows does not expose memory timings. Check the BIOS or CPU-Z.")])),
            new TweakList(d => d.Category == Categories.Memory));
    }

    public override void Shown(string? a) { S.Telemetry.Updated += On; S.ProcessesUpdated += Later; Draw(S.Telemetry.Latest); Procs(); }
    public override void Hidden() { S.Telemetry.Updated -= On; S.ProcessesUpdated -= Later; }
    void On(Sample s) => Dispatcher.InvokeAsync(() => Draw(s), DispatcherPriority.Background);
    void Later() => Dispatcher.InvokeAsync(Procs, DispatcherPriority.Background);
    void Procs()
    {
        _top.ItemsSource = S.Processes.GroupBy(p => p.Name).Select(g => new { Name = g.Key, Count = g.Count(), Mb = g.Sum(p => p.Private) / 1048576.0, Ws = g.Sum(p => p.WorkingSet) / 1048576.0 }).OrderByDescending(x => x.Mb).Take(20).ToList();
        var l = S.Leaks.Suspects(); _leaks.Text = l.Count == 0 ? "No app shows steady memory growth. Detection needs at least 10 minutes of data." : "Growing steadily, possibly a leak: " + string.Join(", ", l.Select(x => $"{x.Name} (+{x.MbPerMinute:0} MB per minute)"));
    }
    void Draw(Sample s)
    {
        if (s.RamTotal == 0) return;
        var h = S.Telemetry.History(); _g.Set(("In use", "Accent", h.Select(x => 100 * x.RamUsed / x.RamTotal).ToArray()), ("Standby", "Good", h.Select(x => 100 * x.Standby / x.RamTotal).ToArray()), ("Commit", "Warn", h.Select(x => 100 * x.Commit / x.CommitLimit).ToArray()));
        _now.Text = $"{Ui.Bytes(s.RamUsed)} of {Ui.Bytes(s.RamTotal)} in use, {Ui.Bytes(s.Standby)} standby, {Ui.Bytes(s.Free)} free. Commit {Ui.Bytes(s.Commit)} of {Ui.Bytes(s.CommitLimit)}. Hard faults {s.HardFaults:0}/s.";
    }
}

public sealed class StoragePage : Page
{
    readonly StackPanel _disks = new(), _clean = new(), _found = new(); readonly TextBlock _now = Ui.Dim(""); CancellationTokenSource? _cts;

    public StoragePage()
    {
        var drives = DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).Select(d => d.Name).ToList(); var pick = Ui.Combo(drives, drives[0]);
        Add(Ui.Card("Drives", _disks, _now.Gap(top: 8), Ui.Row(Ui.Button("Read health and temperature", async _ => Disks(await S.Broker.Call<List<SmartReading>>("smart")))).Gap(top: 10)),
            Ui.Card("Clean up", _clean),
            Ui.Card("Find what uses space", Ui.Row(pick, Ui.Button("Largest files", b => Find((string)pick.SelectedItem, true)).Gap(left: 8, right: 8), Ui.Button("Folder sizes", b => Find((string)pick.SelectedItem, false)), Ui.Button("Stop", () => _cts?.Cancel())), _found.Gap(top: 10)),
            new TweakList(d => d.Category == Categories.Storage));
        Disks(null);
    }

    void Disks(List<SmartReading>? smart)
    {
        _disks.Children.Clear();
        var vol = DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).ToDictionary(d => d.Name[..2]);
        foreach (var d in S.Hardware.Disks)
        {
            var r = smart?.FirstOrDefault(x => x.Disk == d.Number);
            var head = Ui.Wrap(Ui.Text(d.Name, 13.5, bold: true).Gap(right: 10), Ui.Chip($"{d.Bus} {d.Media}", "Dim"), Ui.Chip(d.Health, d.Health == "Healthy" ? "Good" : "Bad"));
            var box = Ui.Stack(head);
            if (smart is not null) box.Children.Add(Ui.Dim(r is null ? "This drive does not report health counters to Windows." : string.Join(", ", new[] { r.Temperature is { } t ? $"{t} °C" : null, d.Media == "SSD" && r.WearPercent is { } w ? $"{w}% of rated wear used" : null, r.PowerOnHours is { } p ? $"{p:N0} hours powered on" : null, r.ReadErrors is { } e ? $"{e} uncorrected read errors" : null }.OfType<string>().DefaultIfEmpty("No counters reported."))).Gap(top: 3));
            foreach (var l in d.Letters.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(vol.ContainsKey))
            {
                var v = vol[l]; var used = 1 - (double)v.AvailableFreeSpace / v.TotalSize;
                box.Children.Add(Ui.Columns([0, 1, 0], Ui.Text(l).Gap(right: 12), new ProgressBar { Maximum = 1, Value = used }.Res(ProgressBar.ForegroundProperty, used > .9 ? "Bad" : "Accent"), Ui.Dim($"{Ui.Bytes(v.AvailableFreeSpace)} free of {Ui.Bytes(v.TotalSize)}").Gap(left: 12)).Gap(top: 6));
            }
            var acts = Ui.Row(Ui.Button("Benchmark", async b => { var folder = d.Letters.Split(' ').FirstOrDefault(vol.ContainsKey) is { } l ? l == Path.GetTempPath()[..2] ? Path.GetTempPath() : l + "\\" : throw new InvalidOperationException("This drive has no volume to test."); var m = await Task.Run(() => Benchmarks.Storage(folder, 3, null, default)); foreach (var x in m) S.Store.AddBenchmark(x.Name, x.Unit, x.HigherIsBetter, "storage page", x.Trials); Dialog.Tell(d.Name, string.Join("\n", m.Select(x => $"{x.Name}: {x.Trials.Average():N0} {x.Unit} (varies {Stats.Cv(x.Trials):0.0}%)"))); }, "Link"));
            if (d.Media == "SSD") foreach (var l in d.Letters.Split(' ', StringSplitOptions.RemoveEmptyEntries)) acts.Children.Add(Ui.Button($"Send TRIM to {l}", async _ => { await S.Broker.Call("trim", new { drive = l[..1] }, 660); MainWindow.Toast($"TRIM sent to {l}."); }, "Link"));
            box.Children.Add(acts.Gap(top: 4)); _disks.Children.Add(box.Gap(6, 0, 10));
        }
    }

    async Task Clean()
    {
        var all = await Task.Run(() => Cleaner.Targets.Select(t => (t, Cleaner.Measure(t))).ToList()); _clean.Children.Clear();
        foreach (var (t, m) in all.Where(x => x.Item2.Files > 0))
            _clean.Children.Add(Ui.Columns([1, 0], Ui.Stack(Ui.Text($"{t.Name}: {Ui.Bytes(m.Bytes)}", bold: true), Ui.Dim(t.Description)), Ui.Button("Delete", async _ =>
            {
                if (!Dialog.Ask($"Delete {t.Name.ToLowerInvariant()}?", $"{t.Description}\n\nThis permanently deletes about {m.Files:N0} files ({Ui.Bytes(m.Bytes)}) from:\n{string.Join("\n", t.Folders.Where(Directory.Exists))}\n\nFiles in use are skipped.", "Delete", true)) return;
                var r = await Task.Run(() => Cleaner.Clean(t)); MainWindow.Toast($"Freed {Ui.Bytes(r.Bytes)}. {r.Skipped} files were in use."); await Clean();
            })).Gap(6, 0, 6));
        if (_clean.Children.Count == 0) _clean.Children.Add(Ui.Dim("Nothing to clean."));
    }

    async Task Find(string root, bool files)
    {
        _cts?.Cancel(); _cts = new(); var ct = _cts.Token; _found.Children.Clear(); _found.Children.Add(Ui.Dim($"Searching {root}..."));
        if (files)
        {
            var r = await Task.Run(() => Cleaner.LargeFiles(root, 50, ct), ct); var t = Ui.Table(340, ("File", "Path", 4, null), ("Size (MB)", "Mb", 1, "{0:N0}"), ("Changed", "When", 1, "{0:d}"));
            t.ItemsSource = r.Select(x => new { x.Path, Mb = x.Bytes / 1048576.0, When = x.Used }).ToList(); t.MouseDoubleClick += (_, _) => { if (t.SelectedItem is { } i) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{((dynamic)i).Path}\""); };
            _found.Children.Clear(); _found.Children.Add(t); _found.Children.Add(Ui.Dim("Double-click a file to show it in Explorer. APEX does not delete these."));
        }
        else
        {
            var r = await Task.Run(() => Cleaner.FolderSizes(root, ct), ct); var max = Math.Max(1, r.Select(x => x.Bytes).DefaultIfEmpty().Max()); _found.Children.Clear();
            foreach (var (n, b) in r.Take(20)) _found.Children.Add(Ui.Columns([1, 2, 0], Ui.Text(n), new ProgressBar { Maximum = max, Value = b }, Ui.Dim(Ui.Bytes(b)).Gap(left: 12)).Gap(4, 0, 4));
        }
    }

    public override async void Shown(string? a) { S.Telemetry.Updated += On; try { await Clean(); } catch (Exception e) { MainWindow.Toast(e.Message, "Bad"); } }
    public override void Hidden() => S.Telemetry.Updated -= On;
    void On(Sample s) => Dispatcher.InvokeAsync(() => _now.Text = $"Now: busiest drive {s.DiskActive:0}% active, {s.DiskLatencyMs:0.0} ms per operation, read {Ui.Rate(s.DiskRead)}, write {Ui.Rate(s.DiskWrite)}.");
}
