using System.Windows;
using System.Windows.Controls;
using Apex.Core.Engine;
using Apex.Core.Language;
using Apex.Core.Tweaks;

namespace Apex.App.Controls;

/// <summary>One tweak: current value, an on/off switch or a selector, undo, and every fact from its definition on demand.</summary>
public sealed class TweakCard : Border
{
    readonly TweakDefinition _d;
    readonly CheckBox? _switch; readonly TextBlock _switchText = Ui.Text("", 12.5); readonly StackPanel? _startMode; bool _showing;
    readonly ComboBox _combo; readonly TextBlock _now = Ui.Dim(""); readonly Button _apply, _undo; readonly StackPanel _details = new() { Visibility = Visibility.Collapsed };

    public TweakCard(TweakStatus s)
    {
        _d = s.Definition; Padding = new(0, 11, 0, 11); BorderThickness = new(0, 0, 0, 1); this.Res(BorderBrushProperty, "Line");
        _combo = new ComboBox { ItemsSource = _d.Operation.Options, Width = 200, Margin = new(0, 0, 8, 0) }.Labels();
        Ui.Named(_combo, _d.Name);
        _apply = Ui.Button("Apply", _ => Apply()); _undo = Ui.Button("Undo", async _ => { Report(await App.State.Engine.RollbackAsync(_d.Id)); await Refresh(); });
        _undo.ToolTip = "Restore the value from before APEX changed it";
        _combo.SelectionChanged += (_, _) => _apply.Visibility = _combo.SelectedItem is TweakOption o && o.Key != _key ? Visibility.Visible : Visibility.Hidden;
        var more = Ui.Button("Details", () => { if (_details.Children.Count == 0) Details(); _details.Visibility = _details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; }, "Link");
        var head = Ui.Wrap(Ui.Text(_d.Name, 13.5, bold: true).Gap(right: 10), Ui.RiskChip(_d.Risk));
        if (_d.Restart is not RestartNeed.None) head.Children.Add(Ui.Chip(Restart(_d.Restart), "Dim"));
        var left = Ui.Stack(head, _now.Gap(top: 3), more);
        StackPanel right;
        if (_d.Switch is not null)
        {
            // Fixed width keeps the switches in one column whatever their label says.
            _switch = new CheckBox { Content = _switchText, Width = 150, VerticalAlignment = VerticalAlignment.Center };
            Ui.Named(_switch, _d.Name);
            // Not Click: screen readers toggle without one.
            _switch.Checked += async (_, _) => { if (!_showing) await Flip(); }; _switch.Unchecked += async (_, _) => { if (!_showing) await Flip(); };
            right = Ui.Row(_undo, _switch);
            if (_d.Operation.Options.Count > 2) _startMode = Ui.Row(Ui.Dim("Start mode").Gap(right: 10), _combo, _apply);
        }
        else right = Ui.Row(_undo, _apply, _combo); right.VerticalAlignment = VerticalAlignment.Top;
        Child = Ui.Stack(Ui.Columns([1, 0], left, right), _details);
        Show(s);
    }

    string? _key;
    static string Restart(RestartNeed r) => r switch { RestartNeed.Reboot => "Needs restart", RestartNeed.SignOut => "Needs sign-out", RestartNeed.AdapterRestart => "Briefly drops connection", RestartNeed.AppRestart => "Restart the app", _ => "No restart" };

    void Show(TweakStatus s)
    {
        _key = s.CurrentKey;
        _combo.SelectedItem = _d.Operation.Options.FirstOrDefault(o => o.Key == s.CurrentKey);
        if (_switch is not null && _d.Switch is { } w)
        {
            _showing = true; _switch.IsEnabled = s.IsAvailable; _switch.IsChecked = s.CurrentKey is null ? null : s.CurrentKey != w.Off; _showing = false;
            _switchText.Text = s.IsAvailable ? s.CurrentKey is null ? "Custom" : _d.Label(s.CurrentKey) : "Not available";
        }
        _combo.IsEnabled = s.IsAvailable; _undo.Visibility = s.HasRollback ? Visibility.Visible : Visibility.Collapsed; _apply.Visibility = Visibility.Hidden;
        _now.Text = s.Unavailable ?? (_d.MeasureFirst || _d.Optional ? $"{s.CurrentText}. {_d.RecommendationNote}" : s.IsRecommended ? $"{s.CurrentText}, as recommended" : $"{s.CurrentText}. Recommended: {_d.Label(_d.RecommendedKey)}");
        _now.Res(TextBlock.ForegroundProperty, s.IsAvailable && !s.IsRecommended && !_d.MeasureFirst && !_d.Optional ? "Warn" : "Dim");
        if (_details.Children.Count > 0) { _details.Children.Clear(); Details(s); }
    }

    async Task Refresh() => Show(await Task.Run(() => App.State.Engine.Status(_d)));

    async Task Flip()
    {
        var key = _switch!.IsChecked == true ? _d.Switch!.Value.On : _d.Switch!.Value.Off;
        _switch.IsEnabled = false;
        await Apply(_d.Operation.Options.First(o => o.Key == key));
    }

    async Task Apply(TweakOption? choice = null)
    {
        if ((choice ?? _combo.SelectedItem as TweakOption) is not { } o) return;
        if (_d.Risk != RiskLevel.Low && !Dialog.Ask(_switch is not null && choice is not null ? $"{_d.Name}: {(o.Key == _d.Switch?.Off ? "turn off" : "turn on")}?" : $"Change {_d.Name}?", $"{_d.Description}\n\nExpected effect: {_d.ExpectedImpact}\n\nThe current value is saved, so you can undo this at any time.", "Change it")) { await Refresh(); return; }
        foreach (var r in await App.State.Engine.ApplyAsync([(_d.Id, o.Key)]))
        {
            // A display can accept a mode it cannot show, so a new rate has to be confirmed by someone who can see it.
            if (r.Success && _d.Operation is RefreshRateOperation && !Dialog.Countdown("Keep this refresh rate?", "If the picture is black or unstable, do nothing. The previous rate returns by itself.", 15)) Report(await App.State.Engine.RollbackAsync(_d.Id));
            else Report(r);
        }
        await Refresh();
    }

    static void Report(ApplyResult r) => MainWindow.Toast($"{r.Name}: {r.Message}" + (r is { Success: true, Restart: RestartNeed.Reboot } ? " Takes effect after a restart." : ""), r.Success ? "Good" : "Bad");

    void Details(TweakStatus? s = null)
    {
        _details.Children.Add(Ui.Text(_d.Description, 12.5).Gap(top: 8, bottom: 8));
        if (_startMode is not null) _details.Children.Add(_startMode);
        _details.Children.Add(Ui.Facts(("Expected effect", _d.ExpectedImpact), ("Current value", s?.CurrentText ?? _now.Text), ("Windows default", _d.Label(_d.DefaultKey)),
            ("Recommended", _d.MeasureFirst || _d.Optional ? _d.RecommendationNote : _d.Label(_d.RecommendedKey) + (_d.RecommendationNote.Length > 0 ? ". " + _d.RecommendationNote : "")), ("Risk", _d.Risk.ToString()), ("Hardware", _d.HardwareText), ("Windows", _d.OsText),
            ("Restart", Restart(_d.Restart)), ("Administrator", _d.RequiresAdmin ? "Needed to change" : "Not needed"),
            ("Evidence", _d.Evidence switch { EvidenceQuality.Documented => "Documented by the vendor", EvidenceQuality.Situational => "Documented; benefit depends on the system, so benchmark it", _ => "Same value the Windows Settings app writes" }),
            ("Changes", string.Join("\n", _d.Operation.Targets))));
        var links = Ui.Row(Ui.Button("Documentation", () => Ui.Open(_d.DocUrl), "Link"));
        if (_d.Benchmark is not (BenchmarkKind.None or BenchmarkKind.Frames)) links.Children.Add(Ui.Button("Test this change", () => MainWindow.Go("Benchmarks", _d.Id), "Link"));
        _details.Children.Add(links);
    }
}

/// <summary>Loads and shows the tweaks matching a filter, grouped by category, with a text filter when the list is long.</summary>
public sealed class TweakList : StackPanel
{
    readonly Func<TweakDefinition, bool> _filter; readonly StackPanel _body = new(); readonly bool _group; readonly (string Title, HashSet<string> Ids)? _first; bool _loading;
    public TweakList(Func<TweakDefinition, bool> filter, bool group = false, bool search = false, (string Title, HashSet<string> Ids)? first = null)
    {
        _filter = filter; _group = group; _first = first;
        if (search)
        {
            var box = new TextBox { Margin = new(0, 0, 0, 12), MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Width = 360, ToolTip = "Filter by name or description" };
            Ui.Named(box, "Filter settings");
            var hint = Ui.Dim("Filter settings"); hint.IsHitTestVisible = false; hint.Margin = new(12, 0, 0, 12);
            box.TextChanged += (_, _) => { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Filter(box.Text); };
            Children.Add(new Grid { Children = { box, hint } });
        }
        Children.Add(_body);
        Loaded += async (_, _) => { App.State.Engine.Changed += Later; await Load(); };
        Unloaded += (_, _) => App.State.Engine.Changed -= Later;
    }

    void Later() => Dispatcher.InvokeAsync(async () => await Load());

    void Filter(string q)
    {
        foreach (var card in _body.Children.OfType<Border>())
        {
            var any = false;
            foreach (var c in ((StackPanel)card.Child).Children.OfType<TweakCard>()) { var d = (TweakDefinition)c.Tag; var hit = Lang.Plain(d.Name).Contains(q, StringComparison.OrdinalIgnoreCase) || Lang.Plain(d.Description).Contains(q, StringComparison.OrdinalIgnoreCase) || d.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || d.Description.Contains(q, StringComparison.OrdinalIgnoreCase); c.Visibility = hit ? Visibility.Visible : Visibility.Collapsed; any |= hit; }
            card.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    async Task Load()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            if (_body.Children.Count == 0) _body.Children.Add(Ui.Dim("Reading current settings..."));
            var all = await Task.Run(() => App.State.Engine.StatusAll(_filter));
            _body.Children.Clear();
            foreach (var g in all.OrderBy(s => _first?.Ids.Contains(s.Definition.Id) != true).GroupBy(s => _first is { } f && f.Ids.Contains(s.Definition.Id) ? f.Title : _group ? s.Definition.Category : "Settings"))
            {
                var card = Ui.Card(g.Key);
                foreach (var s in g.OrderBy(s => !s.IsAvailable)) ((StackPanel)card.Child).Children.Add(new TweakCard(s) { Tag = s.Definition });
                _body.Children.Add(card);
            }
        }
        finally { _loading = false; }
    }
}
