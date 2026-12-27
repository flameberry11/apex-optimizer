using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Apex.App.Controls;
using Apex.App.Pages;
using Apex.Core.Appearance;
using Apex.Core.Language;
using Apex.Core.Engine;

namespace Apex.App;

public abstract class Page : StackPanel
{
    public virtual void Shown(string? argument) { }
    public virtual void Hidden() { }
    protected static AppState S => App.State;
    protected void Add(params UIElement[] e) { foreach (var x in e) Children.Add(x); }
}

public sealed class MainWindow : Window, ISkinned
{
    static readonly (string Name, string Short, string? Group, string Icon, string About, Func<Page> Make)[] Pages =
    [
        ("Dashboard", "Home", null, "\uE80F", "Live readings from this PC", () => new DashboardPage()), ("Quick Optimization", "Quick", null, "\uE945", "Scan first, then change only what you tick", () => new QuickPage()),
        ("CPU Tuning", "CPU", "Hardware", "\uE950", "Power plan, core behaviour and processor limits", () => new CpuPage()), ("GPU Tuning", "GPU", null, "\uE7F4", "Clocks, power limit and fan curve", () => new GpuPage()), ("Memory Optimization", "Memory", null, "\uE964", "What uses your memory, and real pressure", () => new MemoryPage()), ("Storage Optimization", "Storage", null, "\uEDA2", "Drive health, TRIM and clean-up", () => new StoragePage()),
        ("Network & Ping", "Network", "Performance", "\uE774", "Latency, packet loss and adapter settings", () => new NetworkPage()), ("Gaming Optimization", "Gaming", null, "\uE7FC", "Per-game changes that undo themselves", () => new GamingPage()), ("Process Manager", "Processes", null, "\uE9D5", "Priorities, cores and background load", () => new ProcessPage()), ("Benchmarks", "Bench", null, "\uE9D9", "Measure before and after a change", () => new BenchmarkPage()),
        ("Windows Tweaks", "Tweaks", "Windows", "\uE771", "System settings, each with its own undo", () => new WindowsPage()), ("Debloater", "Debloat", null, "\uE74D", "Remove apps you do not use", () => new DebloatPage()),
        ("Optimization Profiles", "Profiles", "Manage", "\uE8FD", "Sets of changes you can apply together", () => new ProfilesPage()), ("Backup & Recovery", "Backup", null, "\uE777", "Everything APEX changed, and the way back", () => new BackupPage()), ("Advanced Settings", "Settings", null, "\uE713", "Themes, safety and privacy", () => new SettingsPage())
    ];

    static readonly (string Name, string Icon)[] Groups = [("Home", "\uE80F"), ("Hardware", "\uE950"), ("Performance", "\uE945"), ("Windows", "\uE71D"), ("Manage", "\uE713")];
    static string GroupOf(string page) => Pages.TakeWhile(p => p.Name != page).Append(Pages.First(p => p.Name == page)).LastOrDefault(p => p.Group is not null).Group ?? "Home";

    static MainWindow? _me;
    readonly Dictionary<string, Page> _made = []; readonly Dictionary<string, RadioButton> _nav = []; readonly Dictionary<string, string> _lastIn = [];
    // These live as long as the window; everything around them is rebuilt when the menu moves.
    readonly Grid _root = new(), _host = new(), _content = new(); readonly StackPanel _lead = new(); readonly ScrollViewer _scroll; readonly StackPanel _caption;
    readonly Border _toast; readonly TextBlock _toastText = Ui.Text(""); readonly Border _toastBar = new() { Width = 4, CornerRadius = new(2), Margin = new(0, 0, 12, 0) };
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    TextBlock _title = null!, _about = null!, _admin = null!, _shield = null!; Vitals _vitals = new(); Border? _left; bool _compact, _line; NavKind _kind; Action<bool>? _mark; Action? _groupShown;
    Page? _page; string _name = "Dashboard"; Tray? _tray; bool _recover;

    public MainWindow()
    {
        _me = this; Title = "APEX Optimizer"; Icon = Ui.Asset("apex.ico"); Width = 1280; Height = 820; MinWidth = 940; MinHeight = 600; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Res(BackgroundProperty, "Bg").Res(ForegroundProperty, "Fg").Res(FontFamilyProperty, "Body"); FontSize = 13; UseLayoutRounding = true;
        _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Ui.Stack(_lead, _host), Focusable = false };
        _toast = new Border { BorderThickness = new(1), Padding = new(12, 10, 18, 10), Margin = new(0, 0, 24, 20), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed, Child = Ui.Columns([0, 1], _toastBar, _toastText) }.Res(Border.BackgroundProperty, "Raised").Res(Border.BorderBrushProperty, "Line").Res(Border.CornerRadiusProperty, "CtlRadius");
        AutomationLive(_toastText);
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.Visibility = Visibility.Collapsed; };
        _toast.MouseLeftButtonUp += (_, _) => _toast.Visibility = Visibility.Collapsed;
        _root.FlowDirection = Ui.Direction; _root.Res(Panel.BackgroundProperty, "Backdrop"); _caption = Chrome.Attach(this, _root); Content = _root; _compact = App.State.Store.Get("ui.menu.compact", false);
        App.State.Telemetry.Updated += s => Dispatcher.InvokeAsync(() => _vitals.Set(s), DispatcherPriority.Background);
        App.State.Broker.ConnectionChanged += () => Dispatcher.InvokeAsync(Admin);
        App.State.GamesAdded += n => Dispatcher.InvokeAsync(() => { if (IsVisible) Toast("New games set up: " + n); else _tray?.Tell("New games set up", n); });
        SizeChanged += (_, _) => Fit(); SourceInitialized += (_, _) => { DarkTitle(this); Rounded(this); Hotkey(); MakeTray(); };
        Arrange(); Skin.Follow(this); Show(_name, null);
    }

    // The resource walk that reports a new theme must finish before the tree changes.
    public void Restyle() { if (_page is not null) Dispatcher.InvokeAsync(Arrange, DispatcherPriority.Loaded); }

    /// <param name="choice">"ar", "en" or "auto" for the language of Windows.</param>
    public void Speak(string choice)
    {
        App.State.Store.Set("ui.language", choice); Lang.Use(choice);
        _root.FlowDirection = Ui.Direction; Restyle(); // builds the menu again; pages that are not open follow when they are shown
        foreach (var e in Tree(this).OfType<UIElement>()) e.InvalidateVisual(); // drawn parts, such as the theme previews, do not notice a new language
    }

    static void Free(FrameworkElement e) { if (e.Parent is Panel p) p.Children.Remove(e); else if (e.Parent is Decorator d) d.Child = null; }

    /// <summary>A strip that holds text meant for the menu and for the page. Whichever set of colours does not fit its background is swapped.</summary>
    static Border Band(UIElement child, bool menuColours)
    {
        var b = new Border { Child = child };
        foreach (var (key, use) in menuColours ? new[] { ("Fg", "SideFg"), ("Dim", "SideDim"), ("Raised", "NavOn"), ("Panel", "NavOn"), ("Hover", "NavOn"), ("Line", "NavOn"), ("Accent", "SideAccent") } : [("SideFg", "Fg"), ("SideDim", "Dim"), ("NavOn", "Raised"), ("SideAccent", "Accent")]) b.Resources[key] = Ui.Brush(use);
        return menuColours ? b.Res(Border.BackgroundProperty, "Side") : b;
    }

    /// <summary>Builds the menu and top bar for the current theme around the page that is open.</summary>
    void Arrange()
    {
        _kind = Skin.Nav; foreach (var e in new FrameworkElement[] { _scroll, _toast, _caption, _content }) Free(e);
        _root.Children.Clear(); _content.Children.Clear(); _lead.Children.Clear(); _nav.Clear(); _left = null; _mark = null; _groupShown = null;
        var last = _vitals.Last; _vitals = new(); _vitals.Set(last); _line = _kind is NavKind.Rail or NavKind.Tabs or NavKind.Tiles or NavKind.Dock; if (_line) _vitals.Shape = VitalsShape.Line;
        _title = Ui.Display(_name, 21); _about = Ui.Dim(Pages.First(p => p.Name == _name).About, 12); _admin = Ui.Dim("", 12); _shield = Ui.Icon("\uE83D", 13);
        foreach (var t in new[] { _title, _about }) { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }
        Resources["NavText"] = Visibility.Visible;

        var heading = Ui.Stack(_title, _about); heading.VerticalAlignment = VerticalAlignment.Center; heading.IsHitTestVisible = false;
        var brand = Ui.Row(Ui.Picture("mark.png", 32).Gap(left: 11, right: 9), Ui.Stack(Ui.Display("APEX", 21, "SideFg"), Ui.Text("Optimizer", 11.5, "SideDim").Gap(top: -3)).Res(VisibilityProperty, "NavText")); brand.Height = Chrome.Height; brand.IsHitTestVisible = false; ((StackPanel)brand.Children[1]).VerticalAlignment = VerticalAlignment.Center;
        var pill = new Border { Padding = new(10, 5, 12, 5), Margin = new(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new(1), Child = Ui.Row(_shield.Gap(right: 7), _admin) }.Res(Border.BackgroundProperty, "Panel").Res(Border.BorderBrushProperty, "Line").Res(Border.CornerRadiusProperty, "CtlRadius");
        FrameworkElement toggle = Chrome.IconButton("\uE700", "Show or hide menu names", () => Compact(!_compact, true)).Gap(left: 14, right: 10);
        Grid Head(params UIElement[] c) => new() { Height = Chrome.Height, Children = { Ui.Columns([.. c.Select(x => ReferenceEquals(x, heading) || x is Grid { Tag: "fill" } ? 1.0 : 0)], c), new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom }.Res(Border.BackgroundProperty, "HeaderLine") } };

        var dock = new DockPanel(); void Edge(UIElement e, Dock d) { DockPanel.SetDock(e, d); dock.Children.Add(e); }
        var pad = 28.0;
        switch (_kind)
        {
            case NavKind.Tabs:
                var groups = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; var gmark = new NavMarker(true); var gs = new Dictionary<string, RadioButton>();
                foreach (var (g, icon) in Groups)
                {
                    var r = new RadioButton { Content = g, Tag = icon, GroupName = "navgroup", Style = (Style)FindResource("NavTab"), IsChecked = g == GroupOf(_name) }; System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(r, true); gs[g] = r; groups.Children.Add(r);
                    r.Checked += (_, _) => { if (GroupOf(_name) != g) Go(_lastIn.GetValueOrDefault(g) ?? Pages.First(p => GroupOf(p.Name) == g).Name); };
                }
                var tabs = Items("NavTab", false, Orientation.Horizontal, out var tmark); var mid = new Grid { Tag = "fill", Children = { gmark, groups }, Margin = new(12, 0, 0, 0) }; _admin.Visibility = Visibility.Collapsed; _shield.Margin = new(0); pill.Padding = new(8, 6, 8, 6);
                _groupShown = () => { var now = GroupOf(_name); gs[now].IsChecked = true; foreach (var (n, r) in _nav) r.Visibility = GroupOf(n) == now ? Visibility.Visible : Visibility.Collapsed; }; _groupShown();
                var pages = _mark; _mark = s => { pages?.Invoke(s); Place(gmark, gs[GroupOf(_name)], mid, s); }; mid.SizeChanged += (_, _) => _mark?.Invoke(false);
                Edge(Band(Ui.Stack(Head(brand, mid, pill, _caption), Ui.Columns([1, 0], tabs, _vitals).Gap(4, 10, 4, 12)), true), Dock.Top); _lead.Children.Add(heading.Gap(bottom: 14)); break;
            case NavKind.Tiles:
                Edge(Band(Ui.Stack(Head(brand, heading.Gap(left: 14), _vitals, pill, _caption), Items("NavTile", true, null, out _).Gap(8, 10, 8, 10)), true), Dock.Top); break;
            case NavKind.Dock:
                Edge(Band(Head(brand, heading.Gap(left: 14), _vitals, pill, _caption), Skin.Current.Light), Dock.Top); pad = 104; break;
            case NavKind.Right:
                Edge(Band(Head(brand, heading.Gap(left: 14), toggle, pill, _caption), true), Dock.Top); Edge(SideMenu(null), Dock.Right); break;
            case NavKind.Rail:
                var rail = new DockPanel(); DockPanel.SetDock(brand, Dock.Top); ((UIElement)brand.Children[1]).Visibility = Visibility.Collapsed; brand.HorizontalAlignment = HorizontalAlignment.Center; rail.Children.Add(brand);
                rail.Children.Add(new ScrollViewer { Content = Items("NavRail", true, Orientation.Vertical, out _), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
                Edge(new Border { Width = 92, Child = rail }.Res(Border.BackgroundProperty, "Side"), Dock.Left); Edge(Head(heading.Gap(left: 24), _vitals, pill, _caption), Dock.Top); _vitals.Resources["SideFg"] = Ui.Brush("Fg"); _vitals.Resources["SideDim"] = Ui.Brush("Dim"); _vitals.Resources["NavOn"] = Ui.Brush("Raised"); _vitals.Resources["SideAccent"] = Ui.Brush("Accent"); break;
            default:
                Edge(SideMenu(brand), Dock.Left); Edge(Head(toggle, heading, pill, _caption), Dock.Top); break;
        }
        ((FrameworkElement)_scroll.Content).Margin = new(28, 18, 24, pad); _content.Children.Add(_scroll);
        if (_kind == NavKind.Dock)
            _content.Children.Add(new Border { Child = Items("NavDock", true, Orientation.Horizontal, out _), Padding = new(8, 7, 8, 7), Margin = new(0, 0, 0, 16), BorderThickness = new(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new(Math.Min(20, Skin.Current.CardRadius)) }.Res(Border.BackgroundProperty, "Side").Res(Border.BorderBrushProperty, "Line"));
        _toast.Margin = new(0, 0, 24, _kind == NavKind.Dock ? 90 : 20); _content.Children.Add(_toast); dock.Children.Add(_content);
        _root.Children.Add(new Border { IsHitTestVisible = false }.Res(Border.BackgroundProperty, "Ambient")); _root.Children.Add(dock);
        Admin(); Fit(); Dispatcher.InvokeAsync(() => _mark?.Invoke(false), DispatcherPriority.Loaded);
    }

    /// <summary>All entries in one layout, with the sliding highlight behind them.</summary>
    /// <param name="direction">Null spreads the entries evenly over the width.</param>
    Grid Items(string style, bool brief, Orientation? direction, out NavMarker marker)
    {
        Panel list = direction is { } o ? new StackPanel { Orientation = o } : new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, MaxWidth = 1500 }; var across = direction != Orientation.Vertical; var m = marker = new NavMarker(across); var all = new Grid { Children = { m, list } };
        foreach (var (name, brevity, group, icon, _, _) in Pages)
        {
            if (group is not null && direction is not null && style != "NavTab")
                list.Children.Add(style == "Nav" ? Ui.Columns([0, 1], Ui.Text(group, 11.5, "SideDim").Gap(right: 10).Res(VisibilityProperty, "NavText"), new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center }.Res(Border.BackgroundProperty, "NavOn")).Gap(8, 14, 4, 22)
                    : (across ? new Border { Width = 1, Margin = new(6, 8, 6, 8) } : new Border { Height = 1, Margin = new(20, 4, 20, 4) }).Res(Border.BackgroundProperty, "NavOn"));
            var r = new RadioButton { Content = brief ? brevity : name, Tag = icon, Style = (Style)FindResource(style), GroupName = "nav", IsChecked = name == _name }; Ui.Named(r, name); if (brief) r.ToolTip = name;
            r.Checked += (_, _) => { if (_nav.GetValueOrDefault(name) == r && _name != name) Show(name, null); }; _nav[name] = r; list.Children.Add(r);
        }
        _mark = s => { if (_nav.TryGetValue(_name, out var r)) { Place(m, r, all, s); if (s) r.BringIntoView(); } }; list.SizeChanged += (_, _) => _mark?.Invoke(false);
        return all;
    }

    static void Place(NavMarker m, RadioButton r, Visual area, bool slide) { if (r.ActualHeight > 0 && r.IsVisible) m.MoveTo(new(r.TranslatePoint(new(0, 0), (UIElement)area), new Size(r.ActualWidth, r.ActualHeight)), slide); }

    Border SideMenu(FrameworkElement? brand)
    {
        var d = new DockPanel(); if (brand is not null) { DockPanel.SetDock(brand, Dock.Top); d.Children.Add(brand); }
        var foot = new Border { BorderThickness = new(0, 1, 0, 0), Padding = new(0, 9, 0, 11), Margin = new(14, 6, 14, 0), Child = _vitals }.Res(Border.BorderBrushProperty, "NavOn"); DockPanel.SetDock(foot, Dock.Bottom); d.Children.Add(foot);
        d.Children.Add(new ScrollViewer { Content = Items("Nav", false, Orientation.Vertical, out _).Gap(top: brand is null ? 10 : 0), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
        _left = new Border { Child = d, ClipToBounds = true }.Res(Border.BackgroundProperty, "Side"); Compact(_compact, false); return _left;
    }

    /// <summary>The load readout is the first thing to go when the top bar gets narrow.</summary>
    void Fit() { if (_line) _vitals.Visibility = ActualWidth is > 0 and < 1060 ? Visibility.Collapsed : Visibility.Visible; }
    static void AutomationLive(TextBlock t) => System.Windows.Automation.AutomationProperties.SetLiveSetting(t, System.Windows.Automation.AutomationLiveSetting.Polite);
    void Admin()
    {
        var (text, tip, color) = App.State.SafeMode ? ("Safe mode", "Automation is off", "Warn") : App.State.Broker.Connected ? ("Administrator", "Administrator access is active until APEX closes", "Good") : ("Standard rights", "Running without administrator rights. Windows asks you when a change needs them.", "Dim");
        _admin.Text = text; _shield.Res(TextBlock.ForegroundProperty, color); ((FrameworkElement)_admin.Parent).ToolTip = tip;
    }

    /// <summary>Compact shows icons only, with the names as tooltips. Only side menus have it.</summary>
    void Compact(bool on, bool byUser)
    {
        if (_left is null) return;
        _compact = on; Resources["NavText"] = on ? Visibility.Collapsed : Visibility.Visible; _vitals.Shape = on ? VitalsShape.Small : VitalsShape.Wide; var width = on ? 62.0 : 232.0;
        foreach (var (n, r) in _nav) r.ToolTip = on ? n : null;
        if (byUser) App.State.Store.Set("ui.menu.compact", on);
        if (byUser && Ui.Motion) _left.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(width, TimeSpan.FromMilliseconds(180)) { EasingFunction = new System.Windows.Media.Animation.CubicEase() });
        else { _left.BeginAnimation(WidthProperty, null); _left.Width = width; }
    }

    // ---- Running without the window

    /// <summary>Set when the program really has to end, so closing does not turn into hiding.</summary>
    public bool Quitting { get; set; }
    static bool StayOpen => !App.State.SafeMode && App.State.Store.Get("ui.background", false);

    void MakeTray()
    {
        _tray = new(new WindowInteropHelper(this).Handle, Reveal, () =>
        [
            ("Open APEX", false, Reveal), null,
            ("Apply game settings when a game starts", App.State.Games.Enabled, () => App.State.Games.SetEnabled(!App.State.Games.Enabled)),
            ("Set up new games automatically", App.State.Store.Get("games.auto", false), () => App.State.Store.Set("games.auto", !App.State.Store.Get("games.auto", false))), null,
            ("Quit APEX", false, Quit)
        ]) { Visible = StayOpen };
    }
    public static void KeepRunning(bool on) { App.State.Store.Set("ui.background", on); if (_me?._tray is { } t) t.Visible = StayOpen; }

    void Quit() { Quitting = true; Close(); Application.Current.Shutdown(); }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || Quitting || !StayOpen || _tray is null) return;
        e.Cancel = true; _page?.Hidden(); Hide();
        if (!App.State.Store.Get("ui.background.told", false)) { App.State.Store.Set("ui.background.told", true); _tray.Tell("APEX is still running", "Click the icon beside the clock to open it, or right-click it to quit."); }
    }
    protected override void OnClosed(EventArgs e) { _tray?.Dispose(); base.OnClosed(e); }

    /// <summary>Starts with only the icon beside the clock. Questions about an earlier crash wait until the window opens.</summary>
    public void StartHidden(bool crashed) { _recover = crashed || App.State.Engine.Interrupted().Count > 0 || App.State.Store.Journal(openOnly: true).Any(j => j.Temporary); new WindowInteropHelper(this).EnsureHandle(); _page?.Hidden(); _tray!.Visible = true; }

    public async void Reveal()
    {
        if (!IsVisible) { Show(); _page?.Shown(null); _mark?.Invoke(false); }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); if (_recover) { _recover = false; await Recover(true); }
    }
    void Show(string name, string? arg)
    {
        if (_page is not null) { _page.Hidden(); _page.Visibility = Visibility.Collapsed; }
        // Pages stay in the window while hidden, so a new theme reaches them too.
        if (!_made.TryGetValue(name, out var p)) { _made[name] = p = Pages.First(x => x.Name == name).Make(); _host.Children.Add(p); }
        _name = name; _lastIn[GroupOf(name)] = name; if (_nav[name].IsChecked != true) _nav[name].IsChecked = true; _groupShown?.Invoke(); Dispatcher.InvokeAsync(() => _mark?.Invoke(true), DispatcherPriority.Loaded); _title.Text = name; _about.Text = Pages.First(x => x.Name == name).About; _page = p; p.Visibility = Visibility.Visible; _scroll.ScrollToTop(); p.Shown(arg); Ui.FadeIn(p, 14);
    }

    public static void Go(string page, string? arg = null)
    {
        if (_me is null) return;
        _me.Show(page, arg);
    }

    public static void Toast(string text, string color = "Good") => _me?.Dispatcher.Invoke(() =>
    {
        _me._toastText.Text = text; _me._toastBar.Res(Border.BackgroundProperty, color); _me._toast.Visibility = Visibility.Visible; Ui.FadeIn(_me._toast); _me._toastTimer.Stop(); _me._toastTimer.Start();
    });

    /// <summary>Offers to finish cleaning up after a crash. Never raises a UAC prompt without asking first.</summary>
    public async Task Recover(bool crashed)
    {
        var e = App.State.Engine; var temp = App.State.Store.Journal(openOnly: true).Count(j => j.Temporary); var broken = e.Interrupted().Count(j => !j.Temporary);
        if (temp + broken == 0) { if (crashed) Toast("APEX did not close normally last time. GPU settings were left at their defaults.", "Warn"); return; }
        if (!Dialog.Ask("Unfinished changes found", $"APEX closed before it could finish. {(temp > 0 ? $"{temp} temporary gaming changes are still active. " : "")}{(broken > 0 ? $"{broken} changes were interrupted. " : "")}Restore the original values?", "Restore")) return;
        var r = await e.RollbackTemporaryAsync();
        foreach (var j in e.Interrupted().Select(j => j.TweakId).Distinct().ToList()) r.Add(await e.RollbackAsync(j));
        Toast(r.All(x => x.Success) ? $"Restored {r.Count} settings." : string.Join(" ", r.Where(x => !x.Success).Select(x => x.Name + ": " + x.Message)), r.All(x => x.Success) ? "Good" : "Bad");
    }

    public async Task EmergencyReset(bool ask)
    {
        if (ask && !Dialog.Ask("Emergency reset", "This returns the GPU to stock settings and restores every Windows setting APEX changed. Apps you removed are not reinstalled.", "Reset everything", true)) return;
        var problems = new List<string>(); var n = 0;
        if (App.State.Gpu is not null) try { await App.State.Broker.Call("gpu.reset"); } catch (Exception x) { problems.Add("GPU: " + x.Message); }
        try { App.State.Balancer.ReleaseAll(); foreach (var r in await App.State.Engine.RollbackAllAsync()) if (r.Success) n++; else problems.Add($"{r.Name}: {r.Message}"); } catch (Exception x) { problems.Add(x.Message); }
        if (problems.Count > 0) Dialog.Tell("Some settings were not restored", string.Join("\n", problems)); else Toast($"Reset complete. {n} settings restored.");
    }

    /// <summary>Opens every page, saves a picture of each in full length, and fails if any page logged an error.</summary>
    /// <param name="look">Theme to switch to after every page exists, which also proves that switching works while the app runs.</param>
    public async Task<int> Smoke(string dir, Core.Appearance.Look? look = null, bool arabic = false)
    {
        await Task.Delay(4000);
        if (look is not null) { foreach (var (name, _, _, _, _, _) in Pages) { Go(name); await Task.Delay(200); } Skin.Choose(look); if (arabic) Speak("ar"); }
        foreach (var (name, _, _, _, _, _) in Pages)
        {
            Go(name); await Task.Delay(2500); UpdateLayout();
            foreach (var (v, suffix) in new (FrameworkElement, string)[] { ((FrameworkElement)Content, ""), (_page!, " full") })
            {
                Snapshot(v, System.IO.Path.Combine(dir, name.Replace("&", "and") + suffix + ".png"));
            }
        }
        Go("Dashboard"); if (_left is not null) { Compact(true, true); await Task.Delay(1500); UpdateLayout(); Snapshot((FrameworkElement)Content, System.IO.Path.Combine(dir, "Compact menu.png")); }
        async Task Shot(string file) { await Task.Delay(1200); UpdateLayout(); Snapshot((FrameworkElement)Content, System.IO.Path.Combine(dir, file)); }
        // Every menu in this theme at the smallest window size.
        Width = MinWidth; Height = MinHeight;
        foreach (var k in Enum.GetValues<NavKind>()) { App.State.Store.Set("ui.nav", k.ToString()); Restyle(); await Shot($"Menu {k}.png"); if (_nav.Count != Pages.Length) throw new InvalidOperationException($"{k}: {_nav.Count} entries"); }
        App.State.Store.Set("ui.nav", ""); Restyle(); Width = 1280; Height = 820;
        // An opened setting and a question, which are not on any page as it first appears.
        Go("Windows Tweaks"); await Task.Delay(1500); if (Tree(_page!).OfType<Button>().FirstOrDefault(b => b.Content as string == "Details") is { } more) { more.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Shot("Details.png"); }
        var ask = new Dialog("Undo all changes?", Ui.Text("This restores the original value of 3 settings."), "Undo all", danger: true); ask.Show(); await Task.Delay(400); Snapshot((FrameworkElement)ask.Content, System.IO.Path.Combine(dir, "Question.png")); ask.Close();
        // Scanning for games and setting them up, in this run's own data folder.
        Go("Gaming Optimization"); Button Find(string t) => Tree(_page!).OfType<Button>().First(b => b.Content as string == t); static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(500); Press(Find("Scan for games")); await Task.Delay(4000); await Shot("Game scan.png");
        if (App.State.Hardware.Gpus.Count == 1 && !App.State.SafeMode && Tree(_page!).OfType<Button>().Any(b => b.Content as string == "Optimize selected"))
        {
            foreach (var c in Tree(_page!).OfType<CheckBox>().Where(c => c.Content is Panel p && p.Children[0] is TextBlock { Text: var x } && x.StartsWith("Also set"))) c.IsChecked = false; // real Windows settings stay as they are
            Press(Find("Optimize selected")); await Task.Delay(500); App.State.Games.SetEnabled(false); if (App.State.Games.Games.Count == 0) throw new InvalidOperationException("No game was added"); await Shot("Games added.png");
        }
        // Closing to the icon beside the clock and coming back.
        if (Lang.Missing is { } gaps) System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "untranslated.txt"), gaps.Select(x => x.Replace("\n", "\\n")).Order());
        KeepRunning(true); Close(); if (!App.State.SafeMode && (IsVisible || _tray is not { Visible: true })) throw new InvalidOperationException("Closing did not hide the window");
        var me = System.Diagnostics.Process.GetCurrentProcess(); await Task.Delay(2000); me.Refresh(); var before = me.TotalProcessorTime; await Task.Delay(10000); me.Refresh();
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "Background.txt"), $"CPU {(me.TotalProcessorTime - before).TotalMilliseconds / 100:0.00}% of one core, {me.PrivateMemorySize64 / 1048576} MB private, {me.WorkingSet64 / 1048576} MB working set");
        Reveal(); if (!IsVisible) throw new InvalidOperationException("The window did not come back"); KeepRunning(false); if (_tray!.Visible) throw new InvalidOperationException("The icon stayed"); await Shot("Reopened.png");
        if (arabic) { Go("Advanced Settings"); await Task.Delay(500); var menu = _vitals; Speak("en"); await Shot("Back to English.png"); if (_vitals == menu) throw new InvalidOperationException("The menu was not built again");  if (Tree(this).OfType<Txt>().FirstOrDefault(t => t.IsVisible && t.Text.Any(c => c is >= '\u0600' and <= '\u06FF')) is { } stuck) throw new InvalidOperationException("Still Arabic: " + stuck.Text); }
        return System.IO.File.Exists(AppPaths.Log) && System.IO.File.ReadAllText(AppPaths.Log).Contains("ERROR") ? 1 : 0;
    }

    static IEnumerable<DependencyObject> Tree(DependencyObject o) { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); yield return c; foreach (var x in Tree(c)) yield return x; } }

    public static void Snapshot(FrameworkElement v, string file)
    {
        var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)v.ActualWidth, (int)Math.Min(v.ActualHeight, 6000), 96, 96, PixelFormats.Pbgra32); var r = new Rect(0, 0, v.ActualWidth, v.ActualHeight);
        var d = new DrawingVisual(); using (var c = d.RenderOpen()) { c.DrawRectangle(Ui.Brush("Bg"), null, r); c.DrawRectangle(new VisualBrush(v) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, r); }
        b.Render(d); var p = new System.Windows.Media.Imaging.PngBitmapEncoder(); p.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
        using var f = System.IO.File.Create(file); p.Save(f);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint h, int id, uint mods, uint vk);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);
    public static void DarkTitle(Window w) { if (new WindowInteropHelper(w).Handle == 0) return; var on = Skin.Current.Light ? 0 : 1; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref on, 4); }
    /// <summary>Windows 11 only; Windows 10 ignores it.</summary>
    static void Rounded(Window w) { var round = 2; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 33, ref round, 4); }

    /// <summary>Ctrl+Alt+Shift+F12 resets the GPU first and without a dialog, because the screen may be unreadable.</summary>
    void Hotkey()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (!RegisterHotKey(h, 1, 0x4007, 0x7B)) App.State.Note("The emergency shortcut Ctrl+Alt+Shift+F12 is used by another program");
        HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) => { if (msg == 0x312) { handled = true; Dispatcher.InvokeAsync(() => EmergencyReset(false)); } return 0; });
    }
}
