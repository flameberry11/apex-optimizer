using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Apex.Core.Appearance;

namespace Apex.App.Controls;

/// <summary>Implemented by controls that build a different layout per theme.</summary>
public interface ISkinned { void Restyle(); }

/// <summary>Turns a Look into resources. Everything refers to those by key, so a new theme shows at once without rebuilding pages.</summary>
public static class Skin
{
    public static Look Current { get; private set; } = Look.All[0];

    /// <summary>Set through a resource reference, so elements hear about a new theme without subscribing to an event that would keep them alive.</summary>
    public static readonly DependencyProperty LookProperty = DependencyProperty.RegisterAttached("Look", typeof(Look), typeof(Skin), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => (d as ISkinned)?.Restyle()));
    /// <summary>The menu layout in use: the one the user picked, or the theme's own.</summary>
    public static NavKind Nav => Enum.TryParse<NavKind>(App.State.Store.Get("ui.nav", ""), out var n) ? n : Current.Nav;
    public static T Follow<T>(T e) where T : FrameworkElement => e.Res(LookProperty, "Look");

    public static SolidColorBrush Solid(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

    static string AccentKey(Look l) => l.Id == Look.All[0].Id ? "ui.accent" : "ui.accent." + l.Id;
    public static string Accent(Look l) => App.State.Store.Get(AccentKey(l), l.Accent);
    public static void SaveAccent(string hex) { App.State.Store.Set(AccentKey(Current), hex); Apply(Current); }
    public static void Choose(Look l) { App.State.Store.Set("ui.theme", l.Id); Apply(l); }

    /// <summary>Brushes of any theme by resource name, for previews of themes that are not active.</summary>
    public static Func<string, Brush> Brushes(Look l)
    {
        var accent = l.Readable(Accent(l)); var d = l.Colours.ToDictionary(c => c.Name, c => (Brush)Solid(c.Hex));
        d["Accent"] = Solid(accent); d["OnAccent"] = Solid(Look.TextOn(accent)); d["SideAccent"] = Solid(l.ReadableInMenu(Accent(l))); d["TitleFg"] = l.AccentTitles ? d["Accent"] : d["Fg"];
        d["CardFill"] = l.PanelTop is null ? d["Panel"] : Frozen(new LinearGradientBrush((Color)ColorConverter.ConvertFromString(l.PanelTop), (Color)ColorConverter.ConvertFromString(l.Panel), 90));
        d["Backdrop"] = Backdrop(l, d["Bg"], l.Backdrop == BackdropKind.Weave ? d["Side"] : d["Panel"], d[l.Backdrop == BackdropKind.Dots ? "Raised" : "Panel"]);
        d["Segments"] = l.Segments ? Tile(System.Windows.Media.Brushes.Black, new RectangleGeometry(new(0, 0, 4, 20)), 6, 20) : System.Windows.Media.Brushes.Black;
        var glow = ((SolidColorBrush)d["Accent"]).Color; Color A(double a) => Color.FromArgb((byte)(255 * a), glow.R, glow.G, glow.B);
        d["NavTint"] = Frozen(new LinearGradientBrush(A(.24), A(0), 0)); d["HeaderLine"] = Frozen(new LinearGradientBrush(new GradientStopCollection { new(A(.75), 0), new(A(.12), .45), new(A(.12), 1) }, 0));
        d["Ambient"] = Frozen(new RadialGradientBrush(A(l.Light ? .10 : .13), A(0)) { Center = new(.82, -.05), GradientOrigin = new(.82, -.05), RadiusX = .75, RadiusY = .8 });
        return k => d[k];
    }

    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    static Brush Tile(Brush fill, Geometry g, double w, double h, Brush? back = null)
    {
        var all = new DrawingGroup(); all.Children.Add(new GeometryDrawing(back ?? System.Windows.Media.Brushes.Transparent, null, new RectangleGeometry(new(0, 0, w, h)))); all.Children.Add(new GeometryDrawing(fill, null, g));
        return Frozen(new DrawingBrush(all) { TileMode = TileMode.Tile, Viewport = new(0, 0, w, h), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, w, h), ViewboxUnits = BrushMappingMode.Absolute });
    }
    /// <summary>Soft patches of the accent and a second colour, stretched over the window.</summary>
    static Brush Clouds(Look l, Brush bg)
    {
        var all = new DrawingGroup(); var r = new RectangleGeometry(new(0, 0, 1, 1)); all.Children.Add(new GeometryDrawing(bg, null, r));
        foreach (var (hex, a, x, y, w, h) in new[] { (l.Cloud, l.Light ? .20 : .30, .1, .9, .6, .6), (l.Accent, l.Light ? .14 : .26, .55, .1, .5, .5), (l.Cloud, l.Light ? .12 : .18, 1.0, .55, .4, .6) })
        { var c = (Color)ColorConverter.ConvertFromString(hex); all.Children.Add(new GeometryDrawing(new RadialGradientBrush(Color.FromArgb((byte)(255 * a), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)) { Center = new(x, y), GradientOrigin = new(x, y), RadiusX = w, RadiusY = h }, null, r)); }
        all.ClipGeometry = r; return Frozen(new DrawingBrush(all) { Stretch = Stretch.Fill, Viewbox = new(0, 0, 1, 1), ViewboxUnits = BrushMappingMode.Absolute });
    }
    static Brush Backdrop(Look l, Brush bg, Brush panel, Brush raised) => l.Backdrop switch
    {
        BackdropKind.Weave => Tile(panel, Geometry.Parse("M0,0 H4 V4 H0 Z M4,4 H8 V8 H4 Z"), 8, 8, bg),
        BackdropKind.Grid => Tile(raised, Geometry.Parse("M0,0 H40 V1 H0 Z M0,1 H1 V40 H0 Z"), 40, 40, bg),
        BackdropKind.Dots => Tile(raised, new EllipseGeometry(new Point(11, 11), .9, .9), 22, 22, bg),
        BackdropKind.Brushed => Tile(panel, Geometry.Parse("M0,0 H90 V1 H0 Z M30,3 H140 V4 H30 Z M0,5 H50 V6 H0 Z M100,6 H140 V7 H100 Z"), 140, 8, bg),
        BackdropKind.Clouds => Clouds(l, bg),
        BackdropKind.Scanlines => Tile(panel, new RectangleGeometry(new(0, 0, 4, 1)), 4, 3, bg),
        _ => bg
    };

    public static void Apply(Look l)
    {
        Current = l; var r = Application.Current.Resources; var b = Brushes(l);
        foreach (var k in l.Colours.Select(c => c.Name).Concat(["Accent", "SideAccent", "OnAccent", "TitleFg", "CardFill", "Backdrop", "NavTint", "HeaderLine", "Ambient", "Segments"])) r[k] = b(k);
        r["Body"] = new FontFamily(l.Body + ", Segoe UI"); r["Display"] = new FontFamily(l.Display + ", Segoe UI"); // the last one has Arabic letters
        r["CardRadius"] = new CornerRadius(l.CardRadius); r["CtlRadius"] = new CornerRadius(l.ControlRadius); r["CardBorder"] = new Thickness(l.CardBorder);
        r["KnobRadius"] = new CornerRadius(l.Square ? 1 : 8); r["SwitchRadius"] = new CornerRadius(l.Square ? 2 : 10); r["BarHeight"] = l.BarHeight;
        r["NavMark"] = l.NavMark;
        r["Look"] = l; // last: controls redraw on this one
        foreach (Window w in Application.Current.Windows) MainWindow.DarkTitle(w);
    }
}

/// <summary>A card outline with the current theme's decoration.</summary>
public class CardFrame : Border
{
    public CardFrame()
    {
        this.Res(BackgroundProperty, "CardFill").Res(CornerRadiusProperty, "CardRadius").Res(BorderThicknessProperty, "CardBorder").Res(BorderBrushProperty, "Line"); Skin.Follow(this);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Skin.Current.Frame == FrameKind.Stripe) Chamfer(dc, new(RenderSize), Ui.Brush, 1); else base.OnRender(dc);
        Decorate(dc, new(RenderSize), Skin.Current.Frame, Ui.Brush, 1);
    }

    /// <summary>A panel with two cut corners.</summary>
    public static void Chamfer(DrawingContext dc, Rect r, Func<string, Brush> b, double scale)
    {
        r.Inflate(-.5, -.5); if (r.IsEmpty) return;
        var n = Math.Min(16 * scale, Math.Min(r.Width, r.Height) / 2); var g = new StreamGeometry();
        using (var c = g.Open()) { c.BeginFigure(r.TopLeft, true, true); c.PolyLineTo([new(r.Right - n, r.Top), new(r.Right, r.Top + n), r.BottomRight, new(r.Left + n, r.Bottom), new(r.Left, r.Bottom - n)], true, false); }
        g.Freeze(); dc.DrawGeometry(b("CardFill"), new(b("Line"), 1), g);
    }

    public static void Decorate(DrawingContext dc, Rect r, FrameKind kind, Func<string, Brush> b, double scale)
    {
        if (r.Width < 40 * scale || r.Height < 24 * scale) return;
        switch (kind)
        {
            case FrameKind.Stripe: dc.DrawRectangle(b("Accent"), null, new(r.X, r.Y, 36 * scale, 2 * scale)); dc.DrawRectangle(b("Accent"), null, new(r.X, r.Y, 2 * scale, 12 * scale)); break;
            case FrameKind.Edge:
                // Light catching the top edge.
                if (b("Accent") is SolidColorBrush { Color: var ac }) { var from = Color.FromArgb(0, ac.R, ac.G, ac.B); dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection { new(from, 0), new(Color.FromArgb(190, ac.R, ac.G, ac.B), .5), new(from, 1) }, 0), null, new(r.X + r.Width * .08, r.Y, r.Width * .5, Math.Max(1, 1.5 * scale))); }
                break;
            case FrameKind.Brackets:
                var pen = new Pen(b("Accent"), 2 * scale); var n = 12 * scale;
                foreach (var (x, y, dx, dy) in new[] { (r.Left, r.Top, n, n), (r.Right, r.Top, -n, n), (r.Left, r.Bottom, n, -n), (r.Right, r.Bottom, -n, -n) }) { dc.DrawLine(pen, new(x, y), new(x + dx, y)); dc.DrawLine(pen, new(x, y), new(x, y + dy)); }
                break;
            case FrameKind.Screws:
                foreach (var (x, y) in new[] { (r.Left + 8 * scale, r.Top + 8 * scale), (r.Right - 8 * scale, r.Top + 8 * scale), (r.Left + 8 * scale, r.Bottom - 8 * scale), (r.Right - 8 * scale, r.Bottom - 8 * scale) })
                { dc.DrawEllipse(b("Hover"), new(b("Bg"), scale), new(x, y), 3.5 * scale, 3.5 * scale); dc.DrawLine(new(b("Bg"), scale), new(x - 2 * scale, y - 2 * scale), new(x + 2 * scale, y + 2 * scale)); }
                break;
        }
    }
}

/// <summary>One value drawn as the current theme's instrument. The number itself is always shown as text next to it.</summary>
public sealed class Gauge : FrameworkElement
{
    static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Gauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    double _max = 100, _target; double? _peak; readonly double? _red; readonly string _color;

    /// <param name="red">Value where the danger zone starts, when the reading has one.</param>
    public Gauge(string color, double? red) { FlowDirection = FlowDirection.LeftToRight; _color = color; _red = red; Skin.Follow(this); }

    public void Set(double value, double max, double? peak)
    {
        _max = max; _peak = peak is { } p && double.IsFinite(p) ? Math.Clamp(p / max, 0, 1) : null; var to = double.IsFinite(value) ? Math.Clamp(value / max, 0, 1) : 0;
        if (Math.Abs(to - _target) > .0005 && Ui.Motion && IsVisible) BeginAnimation(ShownProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        else if (to != _target || !Ui.Motion) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, to); }
        _target = to; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc) => Draw(dc, new(RenderSize), Skin.Current, Ui.Brush, _color, (double)GetValue(ShownProperty), _max, _red / _max, _peak, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static Point On(Point c, double r, double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
    static void Arc(DrawingContext dc, Pen pen, Point c, double r, double from, double to)
    {
        if (to - from < .1 || r <= 0) return;
        if (to - from >= 359.9) { dc.DrawEllipse(null, pen, c, r, r); return; }
        var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(On(c, r, from), false, false); x.ArcTo(On(c, r, to), new(r, r), 0, to - from > 180, SweepDirection.Clockwise, true, false); }
        g.Freeze(); dc.DrawGeometry(null, pen, g);
    }
    static Pen Round(Brush b, double w) => new(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    public static void Draw(DrawingContext dc, Rect r, Look l, Func<string, Brush> b, string color, double v, double max, double? red, double? peak, double dpi)
    {
        if (r.Width < 8 || r.Height < 8) return;
        var hot = red is { } limit && v >= limit; var main = b(hot ? "Bad" : color);
        switch (l.Gauge)
        {
            case GaugeKind.Needle:
            {
                const double A = 150, Sweep = 240; var R = Math.Min(r.Width / 2, r.Height / 1.55) - 2; var c = new Point(r.X + r.Width / 2, r.Y + R + 2); var small = R < 40;
                var w = Math.Max(3, R * .05); var ring = R - w; Arc(dc, new(b("Raised"), w), c, ring, A, A + Sweep);
                if (red is { } z && z < 1) Arc(dc, new(b("Bad"), Math.Max(1.5, w * .4)), c, ring + w * .95, A + Sweep * z, A + Sweep);
                foreach (var (grow, o) in new[] { (3.4, .09), (2.1, .16), (1.0, 1.0) }) { dc.PushOpacity(o); Arc(dc, new(main, w * grow), c, ring, A, A + Sweep * v); dc.Pop(); }
                for (var i = 0; i <= 50; i++)
                {
                    if (small && i % 10 != 0) continue;
                    var major = i % 10 == 0; var a = A + Sweep * i / 50; dc.PushOpacity(major ? 1 : .45); dc.DrawLine(new(b(major ? "Fg" : "Dim"), major ? 1.5 : 1), On(c, R * .89, a), On(c, R * (major ? .80 : .85), a)); dc.Pop();
                    if (!major || small) continue;
                    var n = max * i / 50; var t = new FormattedText(n.ToString(max < 5 ? "0.#" : "0"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new(l.Display), Math.Max(9.5, R * .095), b("Dim"), dpi); var p = On(c, R * .67, a); dc.DrawText(t, new(p.X - t.Width / 2, p.Y - t.Height / 2));
                }
                var na = A + Sweep * v; var tip = On(c, R * .95, na); var root = On(c, R * .76, na); var half = Math.Max(1.5, R * .024); Vector side = On(new(0, 0), half, na + 90) - new Point(0, 0);
                // The needle floats outside the middle, which is left free for the value.
                var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(tip + side * .5, true, true); x.LineTo(root + side, false, false); x.LineTo(root - side, false, false); x.LineTo(tip - side * .5, false, false); }
                g.Freeze(); dc.DrawGeometry(b("Fg"), null, g);
                break;
            }
            case GaugeKind.Ring:
            {
                const double A = 135, Sweep = 270; var R = Math.Min(r.Width, r.Height) / 2; var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2); var w = R * .1; var ring = R * .84;
                Arc(dc, new(b("Raised"), w), c, ring, A, A + Sweep);
                if (red is { } z && z < 1) Arc(dc, new(b("Bad"), Math.Max(1, w * .25)), c, ring + w * .85, A + Sweep * z, A + Sweep);
                foreach (var (grow, o) in new[] { (3.2, .10), (2.1, .16), (1.0, 1.0) }) { dc.PushOpacity(o); Arc(dc, new(main, w * grow), c, ring, A, A + Sweep * v); dc.Pop(); }
                if (R > 24) for (var i = 0; i <= 60; i++) dc.DrawLine(new(b(i / 60.0 <= v ? hot ? "Bad" : color : "Line"), 1), On(c, R * .70, A + Sweep * i / 60), On(c, R * (i % 10 == 0 ? .62 : .66), A + Sweep * i / 60));
                break;
            }
            case GaugeKind.Bar:
            {
                var h = r.Height * .55; var rad = h / 2; dc.DrawRoundedRectangle(b("Raised"), null, new(r.X, r.Y, r.Width, h), rad, rad);
                if (red is { } z && z < 1) { dc.PushOpacity(.35); dc.DrawRoundedRectangle(b("Bad"), null, new(r.X + r.Width * z, r.Y, r.Width * (1 - z), h), rad, rad); dc.Pop(); }
                if (v > 0) { var w = Math.Max(h, r.Width * v); dc.PushOpacity(.22); dc.DrawRoundedRectangle(main, null, new(r.X - 2, r.Y - 2, w + 4, h + 4), rad + 2, rad + 2); dc.Pop(); dc.DrawRoundedRectangle(main, null, new(r.X, r.Y, w, h), rad, rad); }
                if (peak is { } p && p > v) dc.DrawRectangle(b("Fg"), null, new(Math.Min(r.Right - 2, r.X + r.Width * p), r.Y - 1, 2, h + 2));
                for (var i = 0; i <= 10; i++) dc.DrawRectangle(b(i % 5 == 0 ? "Dim" : "Line"), null, new(r.X + (r.Width - 1) * i / 10, r.Y + h + 4, 1, r.Height - h - (i % 5 == 0 ? 4 : 6)));
                break;
            }
            case GaugeKind.Ruler:
            {
                var y = r.Y + r.Height * .45; var pen = new Pen(b("Dim"), 1); var n = Math.Clamp((int)(r.Width / 5), 20, 50) / 10 * 10; dc.DrawLine(pen, new(r.X, y), new(r.Right, y));
                for (var i = 0; i <= n; i++) { var x = r.X + 1 + (r.Width - 2) * i / n; dc.DrawLine(new(b(i % (n / 10) == 0 ? "Fg" : "Dim"), 1), new(x, y), new(x, y + r.Height * (i % (n / 2) == 0 ? .5 : i % (n / 10) == 0 ? .36 : .18))); }
                var at = r.X + r.Width * v; dc.DrawRectangle(main, null, new(r.X, y - 3, Math.Max(0, at - r.X), 3));
                if (red is { } z && z < 1) dc.DrawRectangle(b("Bad"), null, new(r.X + r.Width * z, y - 1.5, r.Width * (1 - z), 1.5));
                var g = new StreamGeometry(); var t = r.Height * .36; using (var c = g.Open()) { c.BeginFigure(new(at, y - 1), true, true); c.LineTo(new(at - t * .6, y - t), false, false); c.LineTo(new(at + t * .6, y - t), false, false); } g.Freeze(); dc.DrawGeometry(main, null, g);
                break;
            }
            case GaugeKind.Arc:
            {
                const int N = 24; var R = Math.Min(r.Width / 2, r.Height / 1.12) - 2; var c = new Point(r.X + r.Width / 2, r.Y + R + 2); var w = R * .2; var ring = R - w / 2;
                for (var i = 0; i < N; i++)
                {
                    var at = (i + 1.0) / N; var on = i < Math.Round(v * N); var bad = red is { } z && at > z; var from = 180 + 180.0 * i / N + .9; var to = 180 + 180.0 * (i + 1) / N - .9;
                    if (on) { dc.PushOpacity(.18); Arc(dc, new(b(bad ? "Bad" : color), w * 1.5), c, ring, from, to); dc.Pop(); }
                    dc.PushOpacity(on || !bad ? 1 : .35); Arc(dc, new(b(bad ? "Bad" : on ? color : "Raised"), w), c, ring, from, to); dc.Pop();
                }
                Arc(dc, new(b("Line"), 1), c, R - w * 1.45, 180, 360);
                break;
            }
            case GaugeKind.Wave:
            {
                var R = Math.Min(r.Width, r.Height) / 2 - 2; var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2); dc.DrawEllipse(b("Bg"), null, c, R, R);
                dc.PushClip(new EllipseGeometry(c, R - 3, R - 3)); var level = c.Y + R - 2 * R * v; var tall = v is > .01 and < .99 ? R * .07 : 0;
                foreach (var (phase, o) in new[] { (2.4, .22), (0.0, .40) })
                {
                    var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new(c.X - R, c.Y + R), true, true); for (var i = 0; i <= 24; i++) x.LineTo(new(c.X - R + 2 * R * i / 24, level + tall * Math.Sin(i / 24.0 * Math.PI * 3 + phase)), false, true); x.LineTo(new(c.X + R, c.Y + R), false, false); }
                    g.Freeze(); dc.PushOpacity(o); dc.DrawGeometry(main, null, g); dc.Pop();
                }
                dc.Pop(); dc.PushOpacity(.25); dc.DrawEllipse(null, new(main, 5), c, R - 1, R - 1); dc.Pop(); dc.DrawEllipse(null, new(main, 2), c, R, R);
                break;
            }
            case GaugeKind.Donut:
            {
                var R = Math.Min(r.Width, r.Height) / 2; var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2); var w = R * .2;
                dc.DrawEllipse(null, new(b("Raised"), w), c, R - w / 2, R - w / 2); Arc(dc, Round(main, w), c, R - w / 2, -90, -90 + 360 * v);
                break;
            }
            case GaugeKind.Blocks:
            {
                var n = Math.Max(8, (int)(r.Width / 11)); var w = r.Width / n;
                for (var i = 0; i < n; i++) dc.DrawRectangle(i < Math.Round(v * n) ? red is { } z && (i + 1.0) / n > z ? b("Bad") : b(color) : b("Raised"), null, new(r.X + i * w, r.Y, w - 2, r.Height));
                break;
            }
            case GaugeKind.Meter:
            {
                var n = Math.Clamp((int)(r.Height / 7), 5, 24); var h = r.Height / n; dc.DrawRectangle(b("Bg"), null, r);
                for (var i = 0; i < n; i++)
                {
                    var at = (i + 1.0) / n; var on = i < Math.Round(v * n); var held = peak is { } p && i == Math.Clamp((int)Math.Round(p * n) - 1, 0, n - 1);
                    dc.PushOpacity(on || held ? 1 : .14); dc.DrawRectangle(b(red is { } z && at > z ? "Bad" : held && !on ? "Warn" : color), null, new(r.X + 3, r.Bottom - (i + 1) * h + 1, r.Width - 6, h - 2)); dc.Pop();
                }
                break;
            }
        }
    }
}

/// <summary>A small picture of a theme for the picker, drawn with that theme's own parts.</summary>
public sealed class LookPreview : FrameworkElement
{
    readonly Look _l;
    public LookPreview(Look l) { FlowDirection = FlowDirection.LeftToRight; _l = l; Height = 118; ClipToBounds = true; Skin.Follow(this); }
    /// <summary>Draws the menu where this theme puts it and returns the space left for cards.</summary>
    Rect Menu(DrawingContext dc, Func<string, Brush> b, double w, double h)
    {
        void Item(Rect r, bool on, bool under)
        {
            if (on) { dc.DrawRoundedRectangle(b("NavOn"), null, r, _l.ControlRadius / 2, _l.ControlRadius / 2); dc.DrawRectangle(b("NavTint"), null, r); dc.DrawRectangle(b("SideAccent"), null, under ? new(r.X, r.Bottom - 2, r.Width, 2) : new(r.X, r.Y, 2, r.Height)); }
            var line = r.Width * .6; dc.DrawRectangle(b(on ? "SideFg" : "SideDim"), null, new(r.X + (r.Width - line) / 2, r.Y + r.Height / 2 - 1.5, line, 3));
        }
        switch (_l.Nav)
        {
            case NavKind.Tabs: case NavKind.Tiles:
                var tall = _l.Nav == NavKind.Tiles ? 26 : 20; var n = _l.Nav == NavKind.Tiles ? 8 : 5; dc.DrawRectangle(b("Side"), null, new(0, 0, w, tall)); for (var i = 0; i < n; i++) Item(new(8 + i * (w - 16) / n, 3, (w - 16) / n - 4, tall - 3), i == 1, true); return new(9, tall + 8, w - 18, h - tall - 16);
            case NavKind.Dock:
                var dw = w * .56; dc.DrawRoundedRectangle(b("Side"), new(b("Line"), 1), new((w - dw) / 2, h - 24, dw, 18), 8, 8); for (var i = 0; i < 7; i++) Item(new((w - dw) / 2 + 6 + i * (dw - 12) / 7, h - 21, (dw - 12) / 7 - 3, 12), i == 1, true); return new(9, 9, w - 18, h - 40);
            default:
                var sw = _l.Nav == NavKind.Rail ? w * .1 : w * .2; var right = _l.Nav == NavKind.Right != Apex.Core.Language.Lang.Arabic; var x = right ? w - sw : 0; dc.DrawRectangle(b("Side"), null, new(x, 0, sw, h)); for (var i = 0; i < 6; i++) Item(new(x + 4, 8 + i * 16, sw - 8, 13), i == 1, false); return new(right ? 9 : sw + 9, 10, w - sw - 18, h - 20);
        }
    }
    protected override void OnRender(DrawingContext dc)
    {
        var b = Skin.Brushes(_l); double w = ActualWidth, h = ActualHeight; if (w < 60) return;
        dc.DrawRectangle(b("Backdrop"), null, new(0, 0, w, h)); dc.DrawRectangle(b("Ambient"), null, new(0, 0, w, h));
        var area = Menu(dc, b, w, h); double cw = (area.Width - 9) / 2;        for (var i = 0; i < 2; i++)
        {
            var r = new Rect(area.X + i * (cw + 9), area.Y, cw, area.Height); var rad = _l.CardRadius * .5; if (_l.Frame == FrameKind.Stripe) CardFrame.Chamfer(dc, r, b, .6); else dc.DrawRoundedRectangle(b("CardFill"), _l.CardBorder > 0 ? new(b("Line"), 1) : null, r, rad, rad); CardFrame.Decorate(dc, r, _l.Frame, b, .6);
            var v = i == 0 ? .62 : .35; var c = i == 0 ? "Accent" : "Warn"; r.Inflate(-9, -Math.Min(13, r.Height * .12));
            if (_l.Gauge is GaugeKind.Spark)
            {
                dc.DrawRectangle(b("Fg"), null, new(r.X, r.Y + 4, r.Width * .5, 8)); dc.DrawRectangle(b("Dim"), null, new(r.X, r.Y + 20, r.Width * .7, 3)); var y = new[] { .6, .5, .7, .35, .45, .2, .3 };
                for (var k = 1; k < y.Length; k++) dc.DrawLine(new(b(c), 1.75), new(r.X + r.Width * (k - 1) / 6, r.Y + 36 + 30 * y[k - 1]), new(r.X + r.Width * k / 6, r.Y + 36 + 30 * y[k]));
            }
            else if (_l.Gauge is GaugeKind.Blocks or GaugeKind.Bar or GaugeKind.Ruler) { dc.DrawRectangle(b("Fg"), null, new(r.X, r.Y + 6, r.Width * .5, 9)); Gauge.Draw(dc, new(r.X, r.Y + 26, r.Width, _l.Gauge == GaugeKind.Blocks ? 14 : 20), _l, b, c, v, 100, null, null, 1); if (r.Height > 60) dc.DrawRectangle(b("Dim"), null, new(r.X, r.Y + 54, r.Width * .7, 3)); }
            else if (_l.Gauge is GaugeKind.Meter) { dc.DrawRectangle(b("Fg"), null, new(r.X, r.Y + 8, r.Width * .45, 9)); dc.DrawRectangle(b("Dim"), null, new(r.X, r.Y + 26, r.Width * .5, 3)); Gauge.Draw(dc, new(r.Right - 20, r.Y, 18, r.Height), _l, b, c, v, 100, null, .8, 1); }
            else Gauge.Draw(dc, r, _l, b, c, v, 100, i == 1 ? .82 : null, null, 1);
        }
    }
}