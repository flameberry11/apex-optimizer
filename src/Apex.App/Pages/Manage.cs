using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Apex.App.Controls;
using Apex.Core.Engine;
using Apex.Core.Hardware;
using Apex.Core.WindowsTools;
using Microsoft.Win32;

namespace Apex.App.Pages;

public sealed class DebloatPage : Page
{
    readonly StackPanel _apps = new(), _removed = new(), _startup = new(); readonly TweakList _ai = new(d => d.Category == Categories.Ai, true); readonly ComboBox _level = Ui.Combo(new[] { "Safe", "Advanced", "Aggressive" }, "Safe");

    public DebloatPage()
    {
        _level.SelectionChanged += async (_, _) => await Apps();
        Add(Ui.Card("Preinstalled apps", Ui.Dim("Removes Copilot, promotional and leftover apps for your account. Apps few people miss are ticked already. Choose Advanced or Aggressive to see apps you may use, and read the note beside each. Windows components, the Store, codecs, gaming services and security apps are never listed."), Ui.Row(Ui.Text("Show").Gap(right: 10), _level).Gap(12, 0, 8), _apps),
            Ui.Card("Copilot and AI features", Ui.Dim("Removing the Copilot app does not turn off the AI parts built into Windows, Paint and Edge. These switches do, and each can be undone.").Gap(bottom: 4), Ui.Row(Ui.Button("Turn all off", AiOff, "Primary")).Gap(top: 8)), _ai,
            Ui.Card("Removed with APEX", _removed), Ui.Card("Startup apps", Ui.Dim("Turning an app off here stops it from opening when you sign in. It still works normally."), _startup.Gap(top: 8)),
            Ui.Card("More", Ui.Dim("Optional services, scheduled tasks, privacy options and Windows features are on the Windows Tweaks page, where each can be undone."), Ui.Row(Ui.Button("Open Windows Tweaks", () => MainWindow.Go("Windows Tweaks"))).Gap(top: 10)));
    }

    async Task AiOff(Button _)
    {
        var on = (await Task.Run(() => S.Engine.StatusAll(d => d.Category == Categories.Ai))).Where(s => s.IsAvailable && s.Definition.Switch is { } w && s.CurrentKey != w.Off).ToList();
        if (on.Count == 0) { MainWindow.Toast("All of them are off already."); return; }
        if (!Dialog.Ask("Turn off AI features?", string.Join("\n", on.Select(s => $"{s.Definition.Name}: {s.Definition.ExpectedImpact}")) + "\n\nWindows asks for administrator rights once. You can undo each switch, but Recall snapshots that Windows deletes do not come back.", "Turn off")) return;
        var r = await S.Engine.ApplyAsync(on.Select(s => (s.Definition.Id, s.Definition.Switch!.Value.Off)).ToList()); var bad = r.Where(x => !x.Success).ToList();
        if (bad.Count == 0) MainWindow.Toast($"Turned off {r.Count}. Restart Windows to finish."); else Dialog.Tell("Some were not changed", string.Join("\n", bad.Select(x => $"{x.Name}: {x.Message}")));
    }

    async Task Apps()
    {
        var max = (DebloatLevel)_level.SelectedIndex; var all = await Task.Run(Debloater.Installed); var picks = new List<(CheckBox Box, InstalledBloat App)>(); _apps.Children.Clear(); Button? go = null; void Count() { if (go is not null) go.Content = $"Remove selected ({picks.Count(p => p.Box.IsChecked == true)})"; }
        foreach (var g in all.Where(a => a.App.Level <= max).GroupBy(a => a.App.Category))
        {
            _apps.Children.Add(Ui.Dim(g.Key).Gap(8, 0, 2));
            foreach (var a in g) { var c = new CheckBox { Content = Ui.Stack(Ui.Wrap(Ui.Text(a.App.Name, bold: true).Gap(right: 8), Ui.Chip(a.App.Level.ToString(), a.App.Level switch { DebloatLevel.Safe => "Good", DebloatLevel.Advanced => "Warn", _ => "Bad" })), Ui.Dim(a.App.Consequence == "None." ? "Nothing else depends on it." : a.App.Consequence)), Margin = new(0, 6, 0, 6), IsChecked = Debloater.Unnecessary(a) }; c.Checked += (_, _) => Count(); c.Unchecked += (_, _) => Count(); picks.Add((c, a)); _apps.Children.Add(c); }
        }
        if (picks.Count == 0) _apps.Children.Add(Ui.Dim(all.Count == 0 ? "None of the listed apps are installed." : "No unnecessary apps are left. Choose Advanced to see more."));
        else _apps.Children.Add(Ui.Row(go = Ui.Button("Remove selected", async _ =>
        {
            var sel = picks.Where(p => p.Box.IsChecked == true).Select(p => p.App).ToList(); if (sel.Count == 0) { MainWindow.Toast("Select at least one app.", "Warn"); return; }
            if (!Dialog.Ask($"Remove {sel.Count} {(sel.Count == 1 ? "app" : "apps")}?", string.Join("\n", sel.Select(x => $"{x.App.Name}: {(x.App.Consequence == "None." ? "nothing else depends on it" : x.App.Consequence)}")) + "\n\nApp data on this PC is deleted. You can reinstall the apps from the Microsoft Store.", "Remove", true)) return;
            var bad = new List<string>(); foreach (var x in sel) try { await Debloater.Remove(x, S.Store); } catch (Exception e) { bad.Add($"{x.App.Name}: {e.Message}"); }
            MainWindow.Toast(bad.Count == 0 ? $"Removed {sel.Count}." : string.Join(" ", bad), bad.Count == 0 ? "Good" : "Bad"); await Apps();
        }, "Danger")).Gap(top: 8)); Count();
        _removed.Children.Clear(); var gone = await Task.Run(() => Debloater.Removed(S.Store)); if (gone.Count == 0) _removed.Children.Add(Ui.Dim("Nothing removed."));
        foreach (var (b, f) in gone) _removed.Children.Add(Ui.Columns([1, 0], Ui.Text(b.Name), Ui.Button("Reinstall from Store", () => Debloater.OpenStore(f))).Gap(4, 0, 4));
    }

    void Boot()
    {
        _startup.Children.Clear();
        foreach (var i in Startup.All())
        {
            var t = Ui.Toggle(i.Name, i.Enabled, v => { Startup.Set(i, v); MainWindow.Toast(v ? $"{i.Name} will start with Windows." : $"{i.Name} will not start with Windows."); }); t.IsEnabled = !i.AllUsers; var d = Ui.Dim(i.Source + ". " + i.Command, 11.5); d.TextWrapping = TextWrapping.NoWrap; d.TextTrimming = TextTrimming.CharacterEllipsis; d.Margin = new(46, 0, 0, 4); d.ToolTip = i.Command; _startup.Children.Add(t); _startup.Children.Add(d);
        }
        _startup.Children.Add(Ui.Row(Ui.Button("Open Task Manager for all-user entries", () => Ui.Open("taskmgr.exe"), "Link")));
    }

    public override async void Shown(string? a) { Boot(); try { await Apps(); } catch (Exception e) { MainWindow.Toast(e.Message, "Bad"); } }
}

public sealed class ProfilesPage : Page
{
    readonly StackPanel _list = new();
    public ProfilesPage()
    {
        var name = new TextBox { Width = 220, MaxLength = 60 }; Ui.Named(name, "Profile name");
        Add(Ui.Card("Create your own", Ui.Dim("Saves every setting that currently differs from the Windows default."), Ui.Row(name.Gap(right: 8), Ui.Button("Save current settings", async _ =>
        {
            var n = name.Text.Trim(); if (n.Length == 0) { MainWindow.Toast("Give the profile a name.", "Warn"); return; } if (S.AllProfiles().Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) { MainWindow.Toast("That name is taken.", "Warn"); return; }
            var t = (await Task.Run(() => S.Engine.StatusAll())).Where(s => s is { IsAvailable: true, CurrentKey: not null } && s.CurrentKey != s.Definition.DefaultKey).ToDictionary(s => s.Definition.Id, s => s.CurrentKey!); Save(new() { Name = n, Description = $"{t.Count} settings saved on {DateTime.Now:d}", Tweaks = t }); name.Text = "";
        }, "Primary"), Ui.Button("Import from file", () =>
        {
            var d = new OpenFileDialog { Filter = Apex.Core.Language.Lang.Plain("APEX profile") + " (*.json)|*.json" }; if (d.ShowDialog() != true) return; if (new FileInfo(d.FileName).Length > 200_000) throw new InvalidDataException("The file is too large to be an APEX profile.");
            var (p, skipped) = Profiles.Import(File.ReadAllText(d.FileName), S.Engine.Catalog); var n = p.Name; for (var i = 2; S.AllProfiles().Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); i++) n = $"{p.Name} ({i})";
            Save(p with { Name = n }); MainWindow.Toast($"Imported {n} with {p.Tweaks.Count} settings." + (skipped.Count > 0 ? $" Skipped {skipped.Count} that do not exist on this PC." : ""));
        })).Gap(top: 10)), _list, Ui.Dim("To switch profiles automatically, choose one for a game on the Gaming Optimization page."));
    }

    void Save(OptimizationProfile p) { S.Store.Set("profiles", S.Store.Get("profiles", new List<OptimizationProfile>()).Append(p).ToList()); Fill(); }

    void Fill()
    {
        _list.Children.Clear();
        foreach (var p in S.AllProfiles())
        {
            var row = Ui.Row(Ui.Button("Review and apply", _ => Apply(p), "Primary"), Ui.Button("Export", () => { var d = new SaveFileDialog { Filter = Apex.Core.Language.Lang.Plain("APEX profile") + " (*.json)|*.json", FileName = string.Concat(p.Name.Split(Path.GetInvalidFileNameChars())) + ".json" }; if (d.ShowDialog() == true) { File.WriteAllText(d.FileName, Profiles.Export(p)); MainWindow.Toast("Profile exported."); } }));
            if (!p.BuiltIn) row.Children.Add(Ui.Button("Delete", () => { if (!Dialog.Ask($"Delete {p.Name}?", "Settings it applied stay as they are.", "Delete", true)) return; S.Store.Set("profiles", S.Store.Get("profiles", new List<OptimizationProfile>()).Where(x => x.Name != p.Name).ToList()); Fill(); }));
            _list.Children.Add(Ui.Card(null, Ui.Columns([1, 0], Ui.Stack(Ui.Text(p.Name, 15, bold: true), Ui.Dim(p.Description), p.Warning is null ? new StackPanel() : Ui.Text(p.Warning, 12.5, "Warn").Gap(top: 4)).Gap(right: 20), row)));
        }
    }

    async Task Apply(OptimizationProfile p)
    {
        var plan = await Task.Run(() => Profiles.Resolve(p, S.Engine, S.Hardware).Select(c => (c.Id, c.Option, St: S.Engine.Status(S.Engine.Find(c.Id)!))).ToList()); var change = plan.Where(x => x.St.CurrentKey != x.Option || x.Id.StartsWith("pow.") && plan.Any(y => y.Id == "pow.plan" && y.St.CurrentKey != y.Option)).ToList(); var skipped = p.Tweaks.Count - plan.Select(x => x.Id.StartsWith("net.nic.") ? x.Id.Split('.')[^1] : x.Id).Distinct().Count();
        if (change.Count == 0) { MainWindow.Toast($"This PC already matches {p.Name}."); return; }
        var boxes = change.Select(x => (Box: new CheckBox { IsChecked = true, Margin = new(0, 6, 0, 6), Content = Ui.Stack(Ui.Wrap(Ui.Text(x.St.Definition.Name, bold: true).Gap(right: 8), Ui.RiskChip(x.St.Definition.Risk)), Ui.Dim($"{x.St.CurrentText} to {x.St.Definition.Label(x.Option)}")) }, x.Id, x.Option)).ToList();
        var body = new StackPanel(); if (p.Warning is not null) body.Children.Add(Ui.Text(p.Warning, color: "Warn").Gap(bottom: 10)); foreach (var b in boxes) body.Children.Add(b.Box); if (skipped > 0) body.Children.Add(Ui.Dim($"{skipped} settings in this profile do not apply to this PC."));
        if (new Dialog($"Apply {p.Name}", body, "Apply selected", danger: p.Warning is not null).ShowDialog() != true) return;
        var r = await S.Engine.ApplyAsync(boxes.Where(b => b.Box.IsChecked == true).Select(b => (b.Id, b.Option))); var bad = r.Where(x => !x.Success).ToList(); var boot = r.Any(x => x is { Success: true, Restart: RestartNeed.Reboot }) ? " Restart Windows to finish." : "";
        if (bad.Count == 0) MainWindow.Toast($"{p.Name} applied: {r.Count} settings.{boot}"); else Dialog.Tell("Partly applied", $"{r.Count - bad.Count} settings changed.{boot}\n\nNot changed:\n" + string.Join("\n", bad.Select(x => $"{x.Name}: {x.Message}")));
    }
    public override void Shown(string? a) => Fill();
}

public sealed class BackupPage : Page
{
    readonly StackPanel _open = new(); readonly DataGrid _log = Ui.Table(280, ("When", "When", 1.2, null), ("Setting", "Name", 2, null), ("Set to", "To", 1.4, null), ("State", "State", 1.4, null));

    public BackupPage() => Add(Ui.Card("Active changes", _open),
        Ui.Card("Backup", Ui.Dim("Saves all current settings, the power plan, IP configuration, GPU settings and registry exports to a folder. The .reg and .pow files work without APEX."), Ui.Row(Ui.Button("Create backup", async _ =>
        {
            var (dir, bad) = await Backup.Create(S.Engine, S.Hardware, S.Gpu is { } c ? S.Telemetry.Nvml!.Current(c) : null); if (bad.Count > 0) Dialog.Tell("Backup created with gaps", string.Join("\n", bad)); else MainWindow.Toast("Backup created."); Ui.Open(dir);
        }, "Primary"), Ui.Button("Create Windows restore point", async _ => { await S.Broker.Call("restorepoint", new { name = "APEX manual restore point" }, 180); S.Store.Set("restorepoint.last", DateTime.UtcNow); MainWindow.Toast("Restore point requested. Windows creates at most one per 24 hours."); }), Ui.Button("Open System Restore", () => Ui.Open("rstrui.exe"))).Gap(top: 10)),
        Ui.Card("Emergency reset", Ui.Dim("Returns the GPU to stock and undoes every APEX change. Works from anywhere with Ctrl+Alt+Shift+F12 while APEX is open. If APEX does not start properly, hold Shift while opening it for safe mode, or run Apex.exe --emergency-reset."), Ui.Row(Ui.Button("Reset everything", async _ => { await ((MainWindow)Application.Current.MainWindow).EmergencyReset(true); Fill(); }, "Danger")).Gap(top: 10)),
        Ui.Card("Change history", _log));

    void Fill()
    {
        _open.Children.Clear(); var j = S.Store.Journal(); var open = j.Where(x => x.State is JournalState.Applied or JournalState.Pending).GroupBy(x => x.TweakId).ToList();
        if (open.Count == 0) _open.Children.Add(Ui.Dim("APEX has no active changes on this PC."));
        foreach (var g in open)
        {
            var n = g.First(); var d = S.Engine.Find(g.Key);
            _open.Children.Add(Ui.Columns([1, 0], Ui.Stack(Ui.Text(n.Name, bold: true), Ui.Dim($"Set to {d?.Label(n.OptionKey) ?? n.OptionKey} on {n.CreatedUtc.ToLocalTime():g}" + (n.Temporary ? ", temporary for a game" : "") + (n.State == JournalState.Pending ? ", interrupted" : ""))), Ui.Button("Undo", async _ => { var r = await S.Engine.RollbackAsync(g.Key); MainWindow.Toast($"{r.Name}: {r.Message}", r.Success ? "Good" : "Bad"); })).Gap(5, 0, 5));
        }
        if (open.Count > 0) _open.Children.Add(Ui.Row(Ui.Button("Undo all changes", async _ => { if (!Dialog.Ask("Undo all changes?", $"This restores the original value of {open.Count} settings.", "Undo all")) return; var r = await S.Engine.RollbackAllAsync(); var bad = r.Where(x => !x.Success).ToList(); if (bad.Count == 0) MainWindow.Toast($"Restored {r.Count} settings."); else Dialog.Tell("Some settings were not restored", string.Join("\n", bad.Select(x => $"{x.Name}: {x.Message}"))); }, "Danger")).Gap(top: 10));
        _log.ItemsSource = j.Select(x => new { When = x.CreatedUtc.ToLocalTime().ToString("g"), x.Name, To = S.Engine.Find(x.TweakId)?.Label(x.OptionKey) ?? x.OptionKey, State = x.State switch { JournalState.Applied => "Active", JournalState.RolledBack => "Undone", JournalState.Failed => "Failed: " + x.Error, _ => "Interrupted" } }).ToList();
    }
    void Later() => Dispatcher.InvokeAsync(Fill);
    public override void Shown(string? a) { S.Engine.Changed += Later; Fill(); }
    public override void Hidden() => S.Engine.Changed -= Later;
}

public sealed class SettingsPage : Page
{
    static readonly (string Name, string Hex)[] Accents = [("Red", "#FF4D55"), ("Blue", "#4C9DFF"), ("Cyan", "#35C9DB"), ("Green", "#58C97B"), ("Orange", "#FF8A3D"), ("Violet", "#A58BFF")];
    readonly Action _sync; public override void Shown(string? a) => _sync();
    public SettingsPage()
    {
        var sw = Ui.Row(); var hex = new TextBox { Width = 100, Text = Skin.Accent(Skin.Current), Margin = new(8, 0, 8, 0) }; void Use(string h) { Skin.SaveAccent(h); hex.Text = h; }
        foreach (var (n, h) in Accents) { var b = Ui.Button("", () => Use(h)); b.Width = 34; b.Height = 34; b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.ToolTip = n; Ui.Named(b, n + " accent"); sw.Children.Add(b); }
        Ui.Named(hex, "Accent colour code"); sw.Children.Add(hex);
        sw.Children.Add(Ui.Button("Use code", () => { if (!System.Text.RegularExpressions.Regex.IsMatch(hex.Text, "^#[0-9a-fA-F]{6}$")) { MainWindow.Toast("Enter a colour like #4C9DFF.", "Warn"); return; } Use(hex.Text); }));
        sw.Children.Add(Ui.Button("Theme colour", () => Use(Skin.Current.Accent), "Link"));
        var themes = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(0, 0, -12, 4) }; themes.SizeChanged += (_, e) => themes.Columns = e.NewSize.Width < 620 ? 2 : 3;
        foreach (var l in Apex.Core.Appearance.Look.All)
        {
            var r = new RadioButton { GroupName = "theme", Style = (Style)Application.Current.FindResource("Theme"), IsChecked = l == Skin.Current, Content = Ui.Stack(new LookPreview(l), Ui.Text(l.Name, bold: true).Gap(top: 8), Ui.Dim(l.Description, 12)) };
            Ui.Named(r, l.Name + " theme"); r.Checked += (_, _) => { Skin.Choose(l); hex.Text = Skin.Accent(l); }; themes.Children.Add(r);
        }
        (string Name, string Key)[] places = [("Set by the theme", ""), ("Left", "Side"), ("Right", "Right"), ("Slim, icons with names", "Rail"), ("Tabs on top", "Tabs"), ("Tiles on top", "Tiles"), ("Dock at the bottom", "Dock")]; var place = Ui.Combo(places.Select(x => x.Name).ToList(), places.FirstOrDefault(x => x.Key == S.Store.Get("ui.nav", "")).Name ?? places[0].Name); place.Width = 220; Ui.Named(place, "Menu position");
        place.SelectionChanged += (_, _) => { S.Store.Set("ui.nav", places[Math.Max(0, place.SelectedIndex)].Key); ((MainWindow)Application.Current.MainWindow).Restyle(); };
        CheckBox stay = null!, auto = null!; stay = Ui.Toggle("Keep running in the background when I close the window", S.Store.Get("ui.background", false), v => { MainWindow.KeepRunning(v); if (!v && Autostart.On) { Autostart.Set(false); auto.IsChecked = false; } });
        auto = Ui.Toggle("Start with Windows, without opening the window", Autostart.On, v => { Autostart.Set(v); if (v) { MainWindow.KeepRunning(true); stay.IsChecked = true; } });
        _sync = () => { stay.IsChecked = S.Store.Get("ui.background", false); auto.IsChecked = Autostart.On; };
        (string Name, string Key)[] tongues = [("Same as Windows", "auto"), ("English", "en"), ("العربية", "ar")]; var tongue = Ui.Combo(tongues.Select(x => x.Name).ToList(), tongues.First(x => x.Key == S.Store.Get("ui.language", "auto")).Name); tongue.Width = 220; Ui.Named(tongue, "Language");
        tongue.SelectionChanged += (_, _) => ((MainWindow)Application.Current.MainWindow).Speak(tongues[Math.Max(0, tongue.SelectedIndex)].Key);
        Add(Ui.Card("Language", Ui.Row(tongue), Ui.Dim("Changes the whole app at once. Names of files, programs and hardware stay as they are.").Gap(top: 8)),
            Ui.Card("Background", stay, auto, Ui.Dim("An icon beside the clock opens APEX again; right-click it to quit. APEX needs to be running to apply game settings, process rules and automatic game setup.").Gap(top: 4)),
            Ui.Card("Appearance", Ui.Text("Theme").Gap(bottom: 8), themes, Ui.Text("Menu position").Gap(bottom: 4), Ui.Dim("Every theme works with every menu.").Gap(bottom: 8), Ui.Row(place).Gap(bottom: 16), Ui.Text("Accent colour").Gap(bottom: 4), Ui.Dim("Saved separately for each theme. Colours that would be hard to read are adjusted.").Gap(bottom: 8), sw, Ui.Toggle("Reduce motion", S.Store.Get("ui.reducemotion", false), v => S.Store.Set("ui.reducemotion", v)).Gap(12)),
            Ui.Card("Safety", Ui.Toggle("Create a Windows restore point before system changes (at most once a day)", S.Store.Get("restorepoint.auto", true), v => S.Store.Set("restorepoint.auto", v)), Ui.Dim("APEX saves original values whether or not this is on.")),
            Ui.Card("Permissions and privacy", Ui.Text("APEX runs without administrator rights. When a change needs them, a separate helper starts after Windows asks you, accepts only a fixed list of actions, and closes with APEX. There is no background service; APEX keeps running after you close it only if you turn that on above.\n\nAPEX sends no data about you or this PC. It contacts the internet only for tests: ping to 1.1.1.1 on the dashboard and network pages, and the servers named in each test when you start it.", 12.5)),
            Ui.Card("Optional components", Ui.Facts(("CPU sensors", ExtraSensors.PawnIoInstalled ? "PawnIO is installed" : "PawnIO is not installed, so CPU temperature is not available"), ("GPU control", S.Gpu is not null ? "NVML from your NVIDIA driver" : S.Hardware.MainGpu is { Vendor: "AMD" or "Intel" } mg ? $"Sensors only; tune it with {mg.Vendor}'s own software" : "No supported driver found"), ("Frame capture", "PresentMon 2.6.1, included"))),
            Ui.Card("Files", Ui.Facts(("Data folder", AppPaths.DataDir), ("Version", typeof(App).Assembly.GetName().Version!.ToString(3))), Ui.Row(Ui.Button("Open data folder", () => Ui.Open(AppPaths.DataDir)), Ui.Button("Open log", () => { if (File.Exists(AppPaths.Log)) Ui.Open(AppPaths.Log); else MainWindow.Toast("The log is empty.", "Dim"); })).Gap(top: 10)),
            Ui.Card("Licences", Ui.Dim(".NET, Microsoft.Data.Sqlite and System.Management (MIT), LibreHardwareMonitor and its helper libraries (MPL-2.0), HidSharp and SQLitePCLRaw (Apache-2.0), PresentMon (MIT), SQLite (public domain). Details are in THIRD-PARTY.md.")));
    }
}
