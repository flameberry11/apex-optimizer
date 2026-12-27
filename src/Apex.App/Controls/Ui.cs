using System.Collections;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Apex.Core.Engine;
using Apex.Core.Language;

namespace Apex.App.Controls;

/// <summary>Text that shows itself in the chosen language. It keeps the English original, so it can switch while the app runs.</summary>
public sealed class Txt : TextBlock
{
    static Txt()
    {
        var old = TextProperty.GetMetadata(typeof(TextBlock)).CoerceValueCallback;
        TextProperty.OverrideMetadata(typeof(Txt), new FrameworkPropertyMetadata("", null, (d, v) => { var t = Lang.T(v as string); return old is null ? t : old(d, t); }));
        // Switching between English and Arabic turns the reading direction around, which every text on the page hears about.
        FlowDirectionProperty.OverrideMetadata(typeof(Txt), new FrameworkPropertyMetadata(FlowDirection.LeftToRight, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsParentArrange | FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => d.CoerceValue(TextProperty)));
    }
}

/// <summary>Translates words in table cells.</summary>
sealed class Translated : IValueConverter
{
    public object? Convert(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) => value is string s ? Lang.T(s) : value;
    public object ConvertBack(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Small building blocks shared by every page, so spacing, type and colour stay consistent.</summary>
public static class Ui
{
    static readonly Dictionary<string, System.Windows.Media.Imaging.BitmapFrame> Art = [];
    /// <summary>An image from Assets, decoded once.</summary>
    public static System.Windows.Media.Imaging.BitmapFrame Asset(string file) => Art.TryGetValue(file, out var b) ? b : Art[file] = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/" + file), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
    public static Image Picture(string file, double height)
    {
        var i = new Image { Source = Asset(file), Height = height, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        Ui.Named(i, "APEX logo"); return i;
    }
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }

    /// <summary>The name screen readers use for a control without a text of its own.</summary>
    public static T Named<T>(this T e, string name) where T : FrameworkElement { System.Windows.Automation.AutomationProperties.SetName(e, Lang.Plain(name)); return e; }
    /// <summary>Right to left for Arabic. Set on the top element of a window; everything inside follows.</summary>
    public static FlowDirection Direction => Lang.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    static readonly DataTemplate LabelTemplate = Template("Label");
    static DataTemplate Template(string path) { var f = new FrameworkElementFactory(typeof(Txt)); f.SetBinding(TextBlock.TextProperty, new Binding(path)); var t = new DataTemplate { VisualTree = f }; t.Seal(); return t; }
    /// <summary>A list that shows the Label of its items.</summary>
    public static ComboBox Labels(this ComboBox c) { c.ItemTemplate = LabelTemplate; TextSearch.SetTextPath(c, "Label"); return c; }

    public static TextBlock Text(string s, double size = 13, string color = "Fg", bool bold = false) =>
        new Txt { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center }.Res(TextBlock.ForegroundProperty, color);
    public static TextBlock Dim(string s, double size = 12.5) => Text(s, size, "Dim");
    public static TextBlock Display(string s, double size, string color = "Fg") { var t = Text(s, size, color).Res(TextBlock.FontFamilyProperty, "Display"); t.TextWrapping = TextWrapping.NoWrap; return t; }

    /// <summary>A symbol from the icon font Windows ships with. Decorative: always next to text or on a named control.</summary>
    public static TextBlock Icon(string glyph, double size, string color = "Dim") => new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center }.Res(TextBlock.FontFamilyProperty, "Icons").Res(TextBlock.ForegroundProperty, color);

    public static Button Button(string text, Func<Button, Task> click, string? style = null)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 8, 0) };
        if (style is not null) b.Style = (Style)Application.Current.FindResource(style);
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            try { await click(b); }
            catch (OperationCanceledException e) { MainWindow.Toast(e.Message is { Length: > 0 } m && !m.StartsWith("The operation") && !m.StartsWith("A task") ? m : "Cancelled.", "Dim"); }
            catch (Exception e) { Log.Error("ui " + text, e); MainWindow.Toast(e.Message, "Bad"); }
            finally { b.IsEnabled = true; }
        };
        return b;
    }
    public static Button Button(string text, Action click, string? style = null) => Button(text, _ => { click(); return Task.CompletedTask; }, style);

    public static StackPanel Stack(params UIElement[] c) => Fill(new StackPanel(), c);
    public static StackPanel Row(params UIElement[] c) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, c);
    public static WrapPanel Wrap(params UIElement[] c) => Fill(new WrapPanel(), c);
    static T Fill<T>(T p, UIElement[] c) where T : Panel { foreach (var x in c) p.Children.Add(x); return p; }
    public static T Gap<T>(this T e, double top = 0, double right = 0, double bottom = 0, double left = 0) where T : FrameworkElement { e.Margin = new(left, top, right, bottom); return e; }

    /// <summary>Columns by star weight; 0 means automatic width.</summary>
    public static Grid Columns(double[] weights, params UIElement[] c)
    {
        var g = new Grid();
        for (var i = 0; i < c.Length; i++)
        {
            g.ColumnDefinitions.Add(new() { Width = weights[i] == 0 ? GridLength.Auto : new(weights[i], GridUnitType.Star) });
            Grid.SetColumn(c[i], i); g.Children.Add(c[i]);
        }
        return g;
    }

    public static Border Card(string? title, params UIElement[] c)
    {
        var s = new StackPanel();
        if (title is not null) s.Children.Add(Text(title, 15, "TitleFg", true).Gap(bottom: 10));
        foreach (var x in c) s.Children.Add(x);
        return new CardFrame { Padding = new(18, 16, 18, 16), Margin = new(0, 0, 0, 14), Child = s };
    }

    public static Border Chip(string text, string color) => new Border { Padding = new(7, 2, 7, 2), Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Child = Text(text, 11.5, color) }.Res(Border.BackgroundProperty, "Raised").Res(Border.CornerRadiusProperty, "CtlRadius");
    public static Border RiskChip(RiskLevel r) => Chip(r + " risk", r switch { RiskLevel.Low => "Good", RiskLevel.Medium => "Warn", _ => "Bad" });

    public static ComboBox Combo(IEnumerable items, object? selected = null, Action<object?>? changed = null)
    {
        var c = new ComboBox { ItemsSource = items, SelectedItem = selected };
        if (changed is not null) c.SelectionChanged += (_, _) => changed(c.SelectedItem);
        return c;
    }

    public static CheckBox Toggle(string text, bool on, Action<bool> changed)
    {
        var c = new CheckBox { Content = Text(text), IsChecked = on, Margin = new(0, 5, 0, 5) };
        c.Click += (_, _) => { try { changed(c.IsChecked == true); } catch (Exception e) { MainWindow.Toast(e.Message, "Bad"); c.IsChecked = !c.IsChecked; } };
        return c;
    }

    public static (Grid Panel, Slider Slider) Slider(string label, double min, double max, double value, double tick, Func<double, string> format)
    {
        var v = Display(format(value), 15); v.TextAlignment = TextAlignment.Right; v.MinWidth = 90;
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = tick, IsSnapToTickEnabled = true, SmallChange = tick, LargeChange = tick * 5 };
        Ui.Named(s, label);
        s.ValueChanged += (_, e) => v.Text = format(e.NewValue);
        var g = Columns([1.1, 2, 0], Text(label), s, v); g.Margin = new(0, 5, 0, 5);
        return (g, s);
    }

    /// <summary>A sortable table. Each column maps a property of an anonymous or record type.</summary>
    public static DataGrid Table(double height, params (string Header, string Path, double Star, string? Format)[] cols)
    {
        var g = new DataGrid { Height = height };
        VirtualizingPanel.SetVirtualizationMode(g, VirtualizationMode.Recycling);
        foreach (var (h, p, w, f) in cols)
        {
            var b = new Binding(p) { StringFormat = f, TargetNullValue = "-" }; if (f is null && p is not ("Name" or "Path") || h == "Setting") b.Converter = new Translated();
            var style = new Style(typeof(TextBlock)); style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(p)));
            if (f is not null) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            var col = new DataGridTextColumn { Header = h, Binding = b, Width = new(w, DataGridLengthUnitType.Star), ElementStyle = style, SortMemberPath = p };
            if (f is not null) { var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader), (Style)Application.Current.FindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader))); hs.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right)); col.HeaderStyle = hs; }
            g.Columns.Add(col);
        }
        // Let the page scroll when the table has nothing to scroll itself.
        g.PreviewMouseWheel += (_, e) =>
        {
            if (Find<ScrollViewer>(g) is { ScrollableHeight: > 0 }) return;
            e.Handled = true;
            (VisualTreeHelper.GetParent(g) as UIElement)?.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        return g;
    }

    static T? Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) return t; if (Find<T>(c) is { } r) return r; }
        return null;
    }

    public static Grid Facts(params (string Name, string Value)[] facts)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new(170) }); g.ColumnDefinitions.Add(new());
        foreach (var (n, v) in facts)
        {
            g.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var a = Dim(n).Gap(top: 3, bottom: 3); a.VerticalAlignment = VerticalAlignment.Top; var b = Text(v, 12.5).Gap(top: 3, bottom: 3);
            Grid.SetRow(a, g.RowDefinitions.Count - 1); Grid.SetRow(b, g.RowDefinitions.Count - 1); Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
        }
        return g;
    }

    public static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception e) { MainWindow.Toast(e.Message, "Bad"); } }

    public static bool Motion => SystemParameters.ClientAreaAnimation && !App.State.Store.Get("ui.reducemotion", false);
    public static void FadeIn(UIElement e, double rise = 0)
    {
        if (!Motion) { e.Opacity = 1; return; }
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        if (rise > 0) { var t = new TranslateTransform(); e.RenderTransform = t; t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); }
    }

    public static string Bytes(double b) => b >= 1L << 40 ? $"{b / (1L << 40):0.0} TB" : b >= 1 << 30 ? $"{b / (1 << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (1 << 20):0} MB" : $"{b / 1024:0} KB";
    public static string Rate(double b) => b >= 1e6 ? $"{b / 1e6:0.0} MB/s" : $"{b / 1e3:0} KB/s";
}

/// <summary>Modal question in the app's own style. Returns true only on the confirming button.</summary>
public sealed class Dialog : Window
{
    public Dialog(string title, UIElement body, string ok, string? cancel = "Cancel", bool danger = false)
    {
        Title = Lang.Plain(title); Owner = Application.Current.MainWindow is { IsVisible: true } m && m != this ? m : null; WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height; Width = 520; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = Owner is null; FontFamily = (FontFamily)Application.Current.FindResource("Body");
        Background = Ui.Brush("Panel"); Foreground = Ui.Brush("Fg"); Icon = Ui.Asset("apex.ico");
        SourceInitialized += (_, _) => MainWindow.DarkTitle(this);
        var yes = Ui.Button(ok, () => DialogResult = true, danger ? "Danger" : "Primary"); yes.IsDefault = !danger;
        var row = Ui.Row(yes); row.HorizontalAlignment = HorizontalAlignment.Right;
        if (cancel is not null) { var no = Ui.Button(cancel, () => DialogResult = false); no.IsCancel = true; row.Children.Add(no); }
        Content = Ui.Stack(Ui.Text(title, 18, bold: true).Gap(bottom: 12), new ScrollViewer { Content = body, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, row.Gap(top: 20)).Gap(24, 24, 24, 24); ((FrameworkElement)Content).FlowDirection = Ui.Direction;
    }

    public static bool Ask(string title, string text, string ok, bool danger = false) => new Dialog(title, Ui.Text(text), ok, danger: danger).ShowDialog() == true;
    public static void Tell(string title, string text) => new Dialog(title, Ui.Text(text), "Close", null).ShowDialog();

    /// <summary>Counts down and declines by itself, for changes that could blank the screen.</summary>
    public static bool Countdown(string title, string text, int seconds)
    {
        var t = Ui.Display(seconds.ToString(), 44, "Warn"); var d = new Dialog(title, Ui.Stack(Ui.Text(text), t.Gap(top: 14)), "Keep settings", "Revert now");
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { t.Text = (--seconds).ToString(); if (seconds <= 0) d.DialogResult = false; };
        timer.Start();
        try { return d.ShowDialog() == true; } finally { timer.Stop(); }
    }
}
