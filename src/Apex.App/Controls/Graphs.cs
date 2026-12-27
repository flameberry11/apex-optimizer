using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Apex.Core.Appearance;
using Apex.Core.Hardware;

namespace Apex.App.Controls;

/// <summary>Line graph with a labelled scale and a hover readout. Gaps (NaN) stay gaps; nothing is interpolated.</summary>
public sealed class Graph : FrameworkElement
{
    (string Name, string Color, double[] Values)[] _s = [];
    double _max; double? _fixed; string _unit = ""; Point? _mouse;
    /// <summary>Text for the horizontal position under the cursor, given index and count.</summary>
    public Func<int, int, string>? XLabel { get; set; }
    public bool Compact { get; set; }

    public Graph(double height, double? fixedMax = null, string unit = "")
    {
        FlowDirection = FlowDirection.LeftToRight; Height = height; _fixed = fixedMax; _unit = unit; ClipToBounds = true; Skin.Follow(this);
        MouseMove += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    public void Set(params (string Name, string Color, double[] Values)[] series)
    {
        _s = series;
        var m = series.SelectMany(s => s.Values).Where(double.IsFinite).DefaultIfEmpty().Max();
        _max = _fixed ?? Nice(m);
        InvalidateVisual();
    }

    public static double Nice(double v)
    {
        if (v <= 0) return 1;
        var p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        return new[] { 1, 2, 2.5, 5, 10 }.First(k => k * p >= v) * p;
    }

    FormattedText Label(string t, Brush b, double size = 11) => new(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Skin.Current.Body), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        string Scale(int i) { var v = _max * (2 - i) / 2; return (v >= 10 || v == 0 ? v.ToString("0") : v.ToString("0.###")) + _unit; }
        double left = Compact ? 0 : Math.Max(46, Enumerable.Range(0, 3).Max(i => Label(Scale(i), Brushes.Gray).Width) + 10), w = ActualWidth - left, h = ActualHeight - (Compact ? 2 : 8), top = Compact ? 5 : 6;
        if (w <= 0) return;
        h -= top;
        if (!Compact)
            for (var i = 0; i <= 2; i++)
            {
                var y = top + h * i / 2;
                dc.DrawLine(new(Ui.Brush("Line"), 1), new(left, y), new(ActualWidth, y));
                var t = Label(Scale(i), Ui.Brush("Dim"));
                dc.DrawText(t, new(left - 6 - t.Width, Math.Clamp(y - t.Height / 2, 0, ActualHeight - t.Height)));
            }
        var kind = Skin.Current.Graph;
        if (!Compact && kind is GraphKind.Grid or GraphKind.Glow) for (var x = left; x <= ActualWidth; x += Math.Max(30, w / 12)) dc.DrawLine(new(Ui.Brush("Line"), .5), new(x, top), new(x, top + h));
        foreach (var (_, color, v) in _s)
        {
            if (v.Length < 2) continue;
            var brush = Ui.Brush(color);
            if (_s.Length == 1 && kind is GraphKind.Columns or GraphKind.Leds or GraphKind.Mirror or GraphKind.Range) { Blocks(dc, brush, v, new(left, top, w, h), kind); continue; }
            var g = new StreamGeometry(); var fill = new StreamGeometry();
            Point P(int i) => new(left + w * i / (v.Length - 1), top + h * (1 - Math.Clamp(v[i] / _max, 0, 1)));
            using (var c = g.Open()) using (var f = fill.Open())
            {
                var open = false; Point last = default;
                for (var i = 0; i < v.Length; i++)
                {
                    if (!double.IsFinite(v[i])) { if (open) f.LineTo(new(last.X, top + h), false, false); open = false; continue; }
                    last = P(i);
                    if (!open) { c.BeginFigure(last, false, false); f.BeginFigure(new(last.X, top + h), true, true); f.LineTo(last, false, false); open = true; }
                    else { if (kind == GraphKind.Step) { var turn = new Point(last.X, P(i - 1).Y); c.LineTo(turn, true, true); f.LineTo(turn, false, false); } c.LineTo(last, true, true); f.LineTo(last, false, false); }
                }
                if (open) f.LineTo(new(last.X, top + h), false, false);
            }
            if (kind == GraphKind.Glow) foreach (var (width, o) in new[] { (8.0, .10), (4.5, .22) }) { dc.PushOpacity(o); dc.DrawGeometry(null, new(brush, width) { LineJoin = PenLineJoin.Round }, g); dc.Pop(); }
            if (_s.Length == 1 || kind == GraphKind.Area)
            {
                // Fades from the top of the scale, not of the line, so equal heights look equal.
                var k = ((SolidColorBrush)brush).Color; var fade = new LinearGradientBrush(Color.FromArgb(95, k.R, k.G, k.B), Color.FromArgb(8, k.R, k.G, k.B), new Point(0, top), new Point(0, top + h)) { MappingMode = BrushMappingMode.Absolute };
                dc.DrawGeometry(fade, null, fill);
            }
            if (kind == GraphKind.Dots) { dc.PushOpacity(.35); dc.DrawGeometry(null, new(brush, 1), g); dc.Pop(); var every = Math.Max(1, (int)Math.Ceiling(v.Length / (w / 9))); for (var i = v.Length - 1; i >= 0; i -= every) if (double.IsFinite(v[i])) dc.DrawEllipse(brush, null, P(i), 2.5, 2.5); }
            else dc.DrawGeometry(null, new(brush, kind == GraphKind.Area ? 2.5 : 1.75) { LineJoin = PenLineJoin.Round }, g);
            if (double.IsFinite(v[^1])) { var end = P(v.Length - 1); end.X -= 3; dc.PushOpacity(.25); dc.DrawEllipse(brush, null, end, 6, 6); dc.Pop(); dc.DrawEllipse(brush, null, end, 2.75, 2.75); }
        }
        if (_mouse is { } m && _s.Length > 0 && _s[0].Values.Length > 1 && m.X >= left)
        {
            var n = _s[0].Values.Length; var i = (int)Math.Round((m.X - left) / w * (n - 1)); i = Math.Clamp(i, 0, n - 1); var x = left + w * i / (n - 1);
            dc.DrawLine(new(Ui.Brush("Dim"), 1), new(x, top), new(x, top + h));
            var t = Label(string.Join("   ", _s.Where(s => i < s.Values.Length).Select(s => $"{Apex.Core.Language.Lang.T(s.Name)} {(double.IsFinite(s.Values[i]) ? s.Values[i].ToString("0.#") + _unit : Apex.Core.Language.Lang.T("lost"))}")) + (XLabel is null ? "" : "   " + XLabel(i, n)), Ui.Brush("Fg"), 11.5);
            var bx = Math.Clamp(x + 8, 0, Math.Max(0, ActualWidth - t.Width - 14));
            dc.DrawRoundedRectangle(Ui.Brush("Raised"), new(Ui.Brush("Line"), 1), new(bx, top, t.Width + 12, t.Height + 6), 4, 4);
            dc.DrawText(t, new(bx + 6, top + 3));
        }
    }

    /// <summary>Block columns. Each one shows the highest reading in its slice of time, so peaks are never hidden.</summary>
    void Blocks(DrawingContext dc, Brush brush, double[] v, Rect r, GraphKind kind)
    {
        var n = Math.Max(1, Math.Min(kind == GraphKind.Range ? Math.Max(1, v.Length / 3) : v.Length, (int)(r.Width / 8))); var w = r.Width / n; var rows = Math.Max(1, (int)(r.Height / 6)); var rh = r.Height / rows;
        for (var i = 0; i < n; i++)
        {
            var part = v[(i * v.Length / n)..Math.Max((i + 1) * v.Length / n, i * v.Length / n + 1)].Where(double.IsFinite).ToArray(); if (part.Length == 0) continue;
            var f = Math.Clamp(part.Max() / _max, 0, 1); var x = r.X + i * w;
            if (kind == GraphKind.Mirror) { var mh = Math.Max(2, f * r.Height); dc.PushOpacity(.35 + .65 * f); dc.DrawRoundedRectangle(brush, null, new(x, r.Y + (r.Height - mh) / 2, Math.Max(1, w - 3), mh), 2.5, 2.5); dc.Pop(); continue; }
            if (kind == GraphKind.Range)
            {
                // From the lowest to the highest reading in the slice, with the average marked.
                var lo = Math.Clamp(part.Min() / _max, 0, 1); var y0 = r.Bottom - f * r.Height; dc.PushOpacity(.35); dc.DrawRoundedRectangle(brush, null, new(x, y0, Math.Max(1, w - 2), Math.Max(3, (f - lo) * r.Height)), 1.5, 1.5); dc.Pop();
                dc.DrawRectangle(brush, null, new(x, Math.Min(r.Bottom - 2, r.Bottom - Math.Clamp(part.Average() / _max, 0, 1) * r.Height), Math.Max(1, w - 2), 2)); continue;
            }
            if (kind != GraphKind.Leds) { dc.DrawRectangle(brush, null, new(x, r.Bottom - Math.Max(1, f * r.Height), Math.Max(1, w - 2), Math.Max(1, f * r.Height))); continue; }
            var lit = (int)Math.Ceiling(f * rows); for (var k = 0; k < lit; k++) dc.DrawRectangle(brush, null, new(x, r.Bottom - (k + 1) * rh + 1, Math.Max(1, w - 2), Math.Max(1, rh - 2)));
        }
    }

    public static StackPanel Legend(params (string Name, string Color)[] items)
    {
        var p = Ui.Row();
        foreach (var (n, c) in items) p.Children.Add(Ui.Row(new Border { Width = 12, Height = 3, CornerRadius = new(1.5), VerticalAlignment = VerticalAlignment.Center }.Res(Border.BackgroundProperty, c), Ui.Dim(n, 12).Gap(left: 6, right: 16)));
        return p;
    }
}

/// <summary>One live reading. The theme decides the instrument; the value and its details are always text too.</summary>
public sealed class Tile : CardFrame, ISkinned
{
    readonly string _label, _color; readonly double? _fixed, _red; readonly bool _big;
    TextBlock _v = null!, _s = null!; Graph? _g; Gauge? _i; GaugeKind? _built;
    (string Value, string Sub, double[]? History, string? State, double? Max) _last = ("-", "", null, null, null);

    /// <param name="max">Full scale, or null to fit the readings.</param>
    /// <param name="red">Where the danger zone starts, for readings that have one.</param>
    /// <param name="big">Drawn large in themes with main instruments.</param>
    public Tile(string label, double? max = 100, string color = "Accent", double? red = null, bool big = false)
    {
        _label = label; _color = color; _fixed = max; _red = red; _big = big; Padding = new(16, 12, 16, 10); Margin = new(0, 0, 12, 12); Restyle();
    }

    public void Restyle()
    {
        var l = Skin.Current; if (_label is null || _built == l.Gauge) return; // the base constructor calls this before the label is set
        _built = l.Gauge; _g = null; _i = null; var round = l.Gauge is GaugeKind.Needle or GaugeKind.Ring or GaugeKind.Donut or GaugeKind.Wave or GaugeKind.Arc; var big = _big && l.Hero;
        _v = Ui.Display("-", big ? 34 : round ? 21 : 27); _s = Ui.Dim("", 12); _s.TextWrapping = TextWrapping.NoWrap; _s.TextTrimming = TextTrimming.CharacterEllipsis; var name = Ui.Dim(_label);
        if (l.Gauge == GaugeKind.Spark) Child = Ui.Stack(name, _v.Gap(top: 2), _s, (_g = new(big ? 92 : 36, _fixed) { Compact = true }).Gap(top: 6));
        else if (l.Gauge is GaugeKind.Blocks or GaugeKind.Bar or GaugeKind.Ruler) Child = Ui.Stack(name, _v.Gap(top: 2), (_i = new(_color, _red) { Height = l.Gauge == GaugeKind.Blocks ? 14 : l.Gauge == GaugeKind.Bar ? 24 : 34 }).Gap(6, 0, 8), _s);
        else if (l.Gauge == GaugeKind.Meter) { _i = new(_color, _red) { Width = 26, Height = 96 }; Child = Ui.Columns([1, 0], Ui.Stack(name, _v.Gap(top: 10), _s.Gap(top: 4)), _i.Gap(left: 10, top: 2, bottom: 2)); }
        else
        {
            foreach (var t in new[] { name, _v, _s }) { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; }
            var face = new Grid { Height = big ? 236 : l.Gauge == GaugeKind.Needle ? 126 : l.Gauge == GaugeKind.Arc ? 92 : 112 }; if (big && l.Gauge == GaugeKind.Arc) face.Height = 190; _i = new(_color, _red); face.Children.Add(_i); face.Children.Add(_v);
            if (l.Gauge == GaugeKind.Needle) { _v.FontSize = big ? 50 : 22; _v.Margin = new(0, face.Height * .29, 0, 0); } else if (l.Gauge == GaugeKind.Arc) { _v.FontSize = big ? 50 : 25; _v.VerticalAlignment = VerticalAlignment.Bottom; } else _v.FontSize = big ? 44 : 20;
            Child = Ui.Stack(name, face.Gap(8, 0, 6), _s);
        }
        Show();
    }

    public void Set(string value, string sub, double[]? history = null, string? state = null, double? max = null) { _last = (value, sub, history ?? _last.History, state, max); Show(); }

    void Show()
    {
        var (value, sub, h, state, max) = _last;
        _v.Text = value; _s.Text = sub; _s.ToolTip = sub.Length > 24 ? sub : null; _v.Res(TextBlock.ForegroundProperty, state ?? "Fg");
        if (h is null) return;
        _g?.Set(("", _color, h));
        if (_i is null) return;
        var ok = h.Where(double.IsFinite).ToArray(); _i.Set(h.Length > 0 ? h[^1] : double.NaN, max ?? _fixed ?? Graph.Nice(ok.DefaultIfEmpty().Max()), ok.Length > 0 ? ok.TakeLast(30).Max() : null);
    }
}
/// <summary>Drag points to shape the fan curve. Invalid shapes are shown in red and cannot be applied.</summary>
public sealed class FanCurveEditor : FrameworkElement
{
    List<FanPoint> _p; int _drag = -1; readonly GpuRange _r;
    public int? CurrentTemp { get; set; }
    public event Action? Changed;
    public FanCurveEditor(FanPoint[] points, GpuRange range)
    {
        FlowDirection = FlowDirection.LeftToRight; _p = [.. points]; _r = range; Skin.Follow(this); Height = 220; Cursor = Cursors.Hand; Focusable = false;
        MouseLeftButtonDown += (_, e) => { var m = e.GetPosition(this); _drag = _p.FindIndex(p => (At(p) - m).Length < 16); if (_drag >= 0) CaptureMouse(); };
        MouseLeftButtonUp += (_, _) => { _drag = -1; ReleaseMouseCapture(); };
        MouseMove += (_, e) =>
        {
            if (_drag < 0) return;
            var m = e.GetPosition(this);
            var t = (int)Math.Round((m.X - 40) / (ActualWidth - 50) * 70 + 30); var s = (int)Math.Round((1 - (m.Y - 8) / (ActualHeight - 34)) * 100);
            var lo = _drag > 0 ? _p[_drag - 1].Temp + 1 : 30; var hi = _drag < _p.Count - 1 ? _p[_drag + 1].Temp - 1 : 95;
            _p[_drag] = new(Math.Clamp(t, lo, hi), Math.Clamp(s, _r.Min, _r.Max)); InvalidateVisual(); Changed?.Invoke();
        };
    }
    public FanPoint[] Points { get => [.. _p]; set { _p = [.. value]; InvalidateVisual(); } }
    public string? Problem => FanCurve.Validate(_p, _r);
    Point At(FanPoint p) => new(40 + (p.Temp - 30) / 70.0 * (ActualWidth - 50), 8 + (1 - p.Speed / 100.0) * (ActualHeight - 34));

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; FormattedText T(string s) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new(Skin.Current.Body), 11, Ui.Brush("Dim"), dpi);
        for (var s = 0; s <= 100; s += 25) { var y = At(new(30, s)).Y; dc.DrawLine(new(Ui.Brush("Line"), 1), new(40, y), new(ActualWidth - 10, y)); var t = T(s + "%"); dc.DrawText(t, new(34 - t.Width, y - t.Height / 2)); }
        for (var c = 30; c <= 100; c += 10) { var t = T(c + "°"); dc.DrawText(t, new(At(new(c, 0)).X - t.Width / 2, ActualHeight - 18)); }
        var pen = new Pen(Problem is null ? Ui.Brush("Accent") : Ui.Brush("Bad"), 2.25);
        var pts = _p.Select(At).ToList();
        dc.DrawLine(pen, new(40, pts[0].Y), pts[0]); for (var i = 1; i < pts.Count; i++) dc.DrawLine(pen, pts[i - 1], pts[i]); dc.DrawLine(pen, pts[^1], new(ActualWidth - 10, pts[^1].Y));
        foreach (var p in pts) dc.DrawEllipse(Ui.Brush("Panel"), pen, p, 6, 6);
        if (CurrentTemp is >= 30 and <= 100 and var now) dc.DrawLine(new(Ui.Brush("Warn"), 1) { DashStyle = DashStyles.Dash }, new(At(new(now, 0)).X, 8), new(At(new(now, 0)).X, ActualHeight - 26));
    }
}
