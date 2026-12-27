using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Apex.Core.Appearance;
using Apex.Core.Hardware;

namespace Apex.App.Controls;

/// <summary>The highlight behind the selected menu entry. It slides to the next one and takes the theme's shape.</summary>
/// <param name="under">Marks the entry with a line below it, for menus that run across the window.</param>
public sealed class NavMarker : FrameworkElement
{
    static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(Rect), typeof(NavMarker), new FrameworkPropertyMetadata(new Rect(), FrameworkPropertyMetadataOptions.AffectsRender));
    readonly bool _under; bool _placed;
    public NavMarker(bool under) { _under = under; IsHitTestVisible = false; Skin.Follow(this); }

    public void MoveTo(Rect to, bool slide)
    {
        if (slide && _placed && Ui.Motion) BeginAnimation(AtProperty, new RectAnimation(to, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else { BeginAnimation(AtProperty, null); SetValue(AtProperty, to); }
        _placed = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var r = (Rect)GetValue(AtProperty); if (r.Width < 8 || r.Height < 8) return;
        var l = Skin.Current; var c = l.ControlRadius;
        dc.DrawRoundedRectangle(Ui.Brush("NavOn"), null, r, c, c); dc.DrawRoundedRectangle(Ui.Brush("NavTint"), null, r, c, c);
        if (l.NavOutline) { CardFrame.Decorate(dc, r, FrameKind.Brackets, k => Ui.Brush(k == "Accent" ? "SideAccent" : k), .6); return; }
        var inset = l.Square ? 0 : 7; var bar = _under ? new Rect(r.X + inset * 2, r.Bottom - 3, Math.Max(4, r.Width - inset * 4), 3) : new Rect(r.X, r.Y + inset, 3, r.Height - inset * 2);
        foreach (var (grow, o) in new[] { (5.0, .10), (2.5, .20), (0.0, 1.0) }) { dc.PushOpacity(o); var g = bar; g.Inflate(grow, grow); dc.DrawRoundedRectangle(Ui.Brush("SideAccent"), null, g, l.Square ? 0 : 2 + grow, l.Square ? 0 : 2 + grow); dc.Pop(); }
    }
}
public enum VitalsShape { Wide, Small, Line }

/// <summary>Live CPU, GPU and memory load in the menu or the top bar, visible from every page.</summary>
public sealed class Vitals : StackPanel
{
    readonly (ProgressBar Bar, TextBlock Wide, TextBlock Small)[] _rows; readonly StackPanel _wide = new(), _small = new();
    static double Label => Apex.Core.Language.Lang.Arabic ? 66 : 36;
    public Sample Last { get; private set; } = new();

    public Vitals()
    {
        _rows = [.. new[] { ("CPU", "CPU load"), ("GPU", "GPU load"), ("RAM", "Memory in use") }.Select(n =>
        {
            var bar = new ProgressBar { Maximum = 100, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) }.Res(Control.BackgroundProperty, "NavOn").Res(Control.ForegroundProperty, "SideAccent"); Ui.Named(bar, n.Item2);
            var wide = Ui.Display("-", 13, "SideFg"); wide.Width = 36; wide.TextAlignment = TextAlignment.Right; var name = Ui.Text(n.Item1, 12, "SideDim"); name.TextWrapping = TextWrapping.NoWrap;
            _wide.Children.Add(Ui.Columns([0, 1, 0], name, bar, wide).Gap(3, 0, 3));
            var small = Ui.Display("-", 13, "SideFg"); var tag = Ui.Text(n.Item1, 10.5, "SideDim"); small.HorizontalAlignment = tag.HorizontalAlignment = HorizontalAlignment.Center; tag.TextWrapping = TextWrapping.NoWrap; tag.Margin = new(-8, 0, -8, 0);
            _small.Children.Add(Ui.Stack(tag, small).Gap(3, 0, 3)); return (bar, wide, small);
        })];
        Children.Add(_wide); Children.Add(_small);
    }

    public VitalsShape Shape
    {
        set
        {
            _wide.Visibility = value == VitalsShape.Small ? Visibility.Collapsed : Visibility.Visible; _small.Visibility = value == VitalsShape.Small ? Visibility.Visible : Visibility.Collapsed;
            _wide.Orientation = value == VitalsShape.Line ? Orientation.Horizontal : Orientation.Vertical; VerticalAlignment = VerticalAlignment.Center;
            foreach (var row in _wide.Children.OfType<Grid>()) { ((FrameworkElement)row.Children[0]).Width = Label; row.Width = value == VitalsShape.Line ? 86 + Label : double.NaN; row.Margin = value == VitalsShape.Line ? new(0, 0, 14, 0) : new(0, 3, 0, 3); }
        }
    }

    public void Set(Sample s)
    {
        if (s.RamTotal == 0) return;
        Last = s;
        double?[] v = [s.Cpu, s.Gpu?.Load, 100 * s.RamUsed / s.RamTotal];
        for (var i = 0; i < v.Length; i++) { _rows[i].Bar.Value = v[i] ?? 0; _rows[i].Wide.Text = _rows[i].Small.Text = v[i] is { } x ? $"{x:0}%" : "-"; }
    }
}

/// <summary>Window parts that replace the standard title bar.</summary>
public static class Chrome
{
    public const double Height = 62;

    public static Button IconButton(string glyph, string name, Action click, string style = "Icon")
    {
        var b = new Button { Content = glyph, Style = (Style)Application.Current.FindResource(style), ToolTip = name }; Ui.Named(b, name);
        b.Click += (_, _) => click(); WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b;
    }

    /// <summary>Draws the window without the standard title bar. Moving, resizing, snapping and the system menu still come from Windows.</summary>
    public static StackPanel Attach(Window w, FrameworkElement root)
    {
        WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = Height, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), CornerRadius = new(0), UseAeroCaptionButtons = false });
        var max = IconButton("\uE922", "Maximize", () => { if (w.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(w); else SystemCommands.MaximizeWindow(w); }, "Caption");
        void Sync()
        {
            // A maximized window reaches past the screen edge by the width of its resize border.
            var on = w.WindowState == WindowState.Maximized; root.Margin = on ? new(8) : new(0); max.Content = on ? "\uE923" : "\uE922"; max.ToolTip = on ? "Restore" : "Maximize"; Ui.Named(max, on ? "Restore" : "Maximize");
        }
        w.StateChanged += (_, _) => Sync();
        var row = Ui.Row(IconButton("\uE921", "Minimize", () => SystemCommands.MinimizeWindow(w), "Caption"), max, IconButton("\uE8BB", "Close", w.Close, "CaptionClose")); row.VerticalAlignment = VerticalAlignment.Top;
        return row;
    }
}
