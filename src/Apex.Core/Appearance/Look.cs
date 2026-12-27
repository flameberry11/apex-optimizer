namespace Apex.Core.Appearance;

/// <summary>Where the menu is and what it looks like.</summary>
public enum NavKind { Side, Right, Rail, Tabs, Tiles, Dock }
public enum GaugeKind { Spark, Needle, Ring, Blocks, Meter, Donut, Bar, Wave, Arc, Ruler }
public enum GraphKind { Line, Grid, Glow, Columns, Leds, Area, Range, Mirror, Dots, Step }
public enum FrameKind { Plain, Stripe, Brackets, Screws, Edge }
public enum BackdropKind { Plain, Weave, Grid, Scanlines, Dots, Brushed, Clouds }

/// <summary>A theme: colours plus the shapes, instruments and fonts the interface is drawn with.</summary>
public sealed record Look(string Id, string Name, string Description)
{
    public NavKind Nav { get; init; }
    public GaugeKind Gauge { get; init; }
    public GraphKind Graph { get; init; }
    public FrameKind Frame { get; init; }
    public BackdropKind Backdrop { get; init; }
    /// <summary>Shows CPU and GPU as two large instruments above the others.</summary>
    public bool Hero { get; init; }
    public bool Light { get; init; }

    public string Bg { get; init; } = "#0D0F12";
    public string Side { get; init; } = "#111418";
    public string Panel { get; init; } = "#171A20";
    /// <summary>Second colour of a vertical card gradient; the same as Panel for a flat card.</summary>
    public string? PanelTop { get; init; }
    public string Raised { get; init; } = "#20252D";
    public string Hover { get; init; } = "#2A303A";
    public string Line { get; init; } = "#282E37";
    public string Fg { get; init; } = "#ECEEF1";
    public string Dim { get; init; } = "#9AA3B0";
    public string Good { get; init; } = "#4CC38A";
    public string Warn { get; init; } = "#F2B33D";
    public string Bad { get; init; } = "#F2666B";
    public string Accent { get; init; } = "#FF4D55";
    public string DangerBg { get; init; } = "#4A2226";
    public string DangerFg { get; init; } = "#FFC4C6";
    public string SideFg { get; init; } = "#ECEEF1";
    public string SideDim { get; init; } = "#9AA3B0";
    public string NavOn { get; init; } = "#20252D";

    public string Body { get; init; } = "Segoe UI Variable Text, Segoe UI";
    public string Display { get; init; } = "Bahnschrift, Segoe UI";
    public double CardRadius { get; init; } = 8;
    public double ControlRadius { get; init; } = 5;
    public double CardBorder { get; init; }
    public double BarHeight { get; init; } = 4;
    public bool Segments { get; init; }
    /// <summary>Square switches and slider knobs.</summary>
    public bool Square { get; init; }
    public bool NavOutline { get; init; }
    /// <summary>Second colour of a cloudy backdrop.</summary>
    public string Cloud { get; init; } = "#2459D3";
    public string NavMark { get; init; } = "";
    /// <summary>Card titles use the accent colour.</summary>
    public bool AccentTitles { get; init; }

    public IEnumerable<(string Name, string Hex)> Colours =>
    [
        ("Bg", Bg), ("Side", Side), ("Panel", Panel), ("Raised", Raised), ("Hover", Hover), ("Line", Line), ("Fg", Fg), ("Dim", Dim), ("Good", Good), ("Warn", Warn), ("Bad", Bad),
        ("DangerBg", DangerBg), ("DangerFg", DangerFg), ("SideFg", SideFg), ("SideDim", SideDim), ("NavOn", NavOn)
    ];

    public static readonly Look[] All =
    [
        new("apex", "Apex", "Clean dark panels with history lines and a menu on the left.") { Frame = FrameKind.Edge, Backdrop = BackdropKind.Dots, Hero = true, PanelTop = "#1D2129", CardBorder = 1, CardRadius = 12, ControlRadius = 7 },
        new("cockpit", "Cockpit", "Race car dials with needles and a red zone.")
        {
            Gauge = GaugeKind.Needle, Graph = GraphKind.Grid, Frame = FrameKind.Stripe, Backdrop = BackdropKind.Weave, Hero = true, Square = true, CardRadius = 3, ControlRadius = 2, BarHeight = 6,
            Bg = "#0B0B0C", Side = "#101012", Panel = "#151518", PanelTop = "#1F1F24", Raised = "#2A2A30", Hover = "#393941", Line = "#34343B", Fg = "#F4F1EA", Dim = "#ABA79E", Good = "#5FCB7A", Warn = "#FFC23C", Bad = "#FF6B5E", Accent = "#FF7A1A",
            SideFg = "#F4F1EA", SideDim = "#ABA79E", NavOn = "#26262B", Body = "Bahnschrift SemiLight, Segoe UI", Display = "Bahnschrift SemiCondensed, Bahnschrift, Segoe UI"
        },
        new("reactor", "Reactor", "Glowing rings, bracketed panels and a slim icon menu.")
        {
            Nav = NavKind.Rail,
            Gauge = GaugeKind.Ring, Graph = GraphKind.Glow, Frame = FrameKind.Brackets, Backdrop = BackdropKind.Grid, Hero = true, NavOutline = true, PanelTop = "#0D1C30", AccentTitles = true, CardRadius = 0, ControlRadius = 0, CardBorder = 1, BarHeight = 3,
            Bg = "#050B14", Side = "#07101C", Panel = "#0A1626", Raised = "#10243A", Hover = "#1B3A57", Line = "#1D4560", Fg = "#DDF6FF", Dim = "#8AB0C4", Good = "#4DE8A8", Warn = "#FFC857", Bad = "#FF7E9C", Accent = "#2FE6FF",
            SideFg = "#DDF6FF", SideDim = "#8AB0C4", NavOn = "#0C2234"
        },
        new("terminal", "Terminal", "Fixed-width text, block bars and tabs along the top.")
        {
            Nav = NavKind.Tabs,
            Gauge = GaugeKind.Blocks, Graph = GraphKind.Columns, Backdrop = BackdropKind.Scanlines, Square = true, AccentTitles = true, NavMark = ">\u00A0", CardRadius = 0, ControlRadius = 0, CardBorder = 1, BarHeight = 10, Segments = true,
            Bg = "#050805", Side = "#070B07", Panel = "#080D08", Raised = "#102010", Hover = "#1D3A1C", Line = "#245C2A", Fg = "#B6F7B0", Dim = "#7DBB7A", Good = "#5CE1F2", Warn = "#FFD75E", Bad = "#FF7B6B", Accent = "#4DFF6A",
            SideFg = "#B6F7B0", SideDim = "#7DBB7A", NavOn = "#102010", Body = "Cascadia Mono, Consolas", Display = "Cascadia Mono, Consolas"
        },
        new("rack", "Studio Rack", "Brushed metal, screws, LED meters and a menu on the right.")
        {
            Nav = NavKind.Right, Backdrop = BackdropKind.Brushed,
            Gauge = GaugeKind.Meter, Graph = GraphKind.Leds, Frame = FrameKind.Screws, CardRadius = 4, ControlRadius = 3, CardBorder = 1, BarHeight = 8, Segments = true,
            Bg = "#1A1816", Side = "#221F1C", Panel = "#2A2724", PanelTop = "#36322E", Raised = "#3E3934", Hover = "#4C463F", Line = "#4F4841", Fg = "#F5EBDD", Dim = "#C8BBA9", Good = "#8FD16A", Warn = "#FFF3B0", Bad = "#FF9A82", Accent = "#FFB000",
            SideFg = "#F5EBDD", SideDim = "#C8BBA9", NavOn = "#3E3934"
        },
        new("daylight", "Daylight", "A bright theme with round cards and donut charts.")
        {
            Backdrop = BackdropKind.Clouds, Cloud = "#9B6BE8", Frame = FrameKind.Edge,
            Gauge = GaugeKind.Donut, Graph = GraphKind.Area, Light = true, CardRadius = 16, ControlRadius = 10, CardBorder = 1, BarHeight = 6,
            Bg = "#EEF1F5", Side = "#1C2430", Panel = "#FFFFFF", Raised = "#E6EAF0", Hover = "#D0D7E1", Line = "#D5DBE4", Fg = "#1A2230", Dim = "#525D6F", Good = "#116B41", Warn = "#7F5000", Bad = "#B42833", Accent = "#2459D3",
            DangerBg = "#F9D9DB", DangerFg = "#8C1C26", SideFg = "#F2F4F7", SideDim = "#AAB4C3", NavOn = "#31405A", Display = "Segoe UI Variable Display, Segoe UI"
        },
        new("titanium", "Titanium", "Browser-style tabs on top, thick level bars and range charts.")
        {
            Nav = NavKind.Tabs, Gauge = GaugeKind.Bar, Graph = GraphKind.Range, Frame = FrameKind.Edge, Backdrop = BackdropKind.Brushed, CardRadius = 10, ControlRadius = 8, CardBorder = 1, BarHeight = 6,
            Bg = "#141619", Side = "#1C1F23", Panel = "#1F2226", PanelTop = "#292D32", Raised = "#31363C", Hover = "#424951", Line = "#393F46", Fg = "#F1F3F5", Dim = "#B0B8C1", Good = "#4CC9F0", Warn = "#FFA64D", Bad = "#FF8585", Accent = "#C6F135",
            SideFg = "#F1F3F5", SideDim = "#B0B8C1", NavOn = "#31363C", Display = "Segoe UI Variable Display Semib, Segoe UI Semibold"
        },
        new("aurora", "Aurora", "Northern lights, liquid gauges and a floating dock at the bottom.")
        {
            Nav = NavKind.Dock, Gauge = GaugeKind.Wave, Graph = GraphKind.Mirror, Backdrop = BackdropKind.Clouds, Cloud = "#12B5A0", Hero = true, CardRadius = 22, ControlRadius = 13, CardBorder = 1, BarHeight = 6,
            Bg = "#0C0A1C", Side = "#17122F", Panel = "#181336", PanelTop = "#221B4A", Raised = "#2B2358", Hover = "#43388A", Line = "#352C68", Fg = "#F3F0FF", Dim = "#B9B0DD", Good = "#4FE3C1", Warn = "#FFC46B", Bad = "#FF8FA3", Accent = "#B18CFF",
            SideFg = "#F3F0FF", SideDim = "#B9B0DD", NavOn = "#2B2358", Display = "Segoe UI Variable Display Semib, Segoe UI Semibold"
        },
        new("console", "Console", "Big tiles across the top and half-circle gauges, like a games console.")
        {
            Nav = NavKind.Tiles, Gauge = GaugeKind.Arc, Graph = GraphKind.Dots, Frame = FrameKind.Edge, Backdrop = BackdropKind.Dots, Hero = true, CardRadius = 14, ControlRadius = 9, CardBorder = 1, BarHeight = 8,
            Bg = "#060D1B", Side = "#0A152C", Panel = "#0D1B37", PanelTop = "#142749", Raised = "#1A3160", Hover = "#2B4C93", Line = "#1F386B", Fg = "#EEF4FF", Dim = "#A6B9DE", Good = "#58E09A", Warn = "#FFD24D", Bad = "#FF8F8F", Accent = "#4DA3FF",
            SideFg = "#EEF4FF", SideDim = "#A6B9DE", NavOn = "#1A3160"
        },
        new("blueprint", "Blueprint", "White lines on drafting paper, rulers and an icon menu.")
        {
            Nav = NavKind.Rail, Gauge = GaugeKind.Ruler, Graph = GraphKind.Step, Frame = FrameKind.Brackets, Backdrop = BackdropKind.Grid, Square = true, NavOutline = true, CardRadius = 0, ControlRadius = 0, CardBorder = 1, BarHeight = 4,
            Bg = "#0F3261", Side = "#0B274E", Panel = "#123A6E", Raised = "#1A4884", Hover = "#3568AC", Line = "#4577B3", Fg = "#F4F9FF", Dim = "#C6DAF1", Good = "#8CF0B0", Warn = "#FFE08A", Bad = "#FFB9B2", Accent = "#7FE3FF",
            SideFg = "#F4F9FF", SideDim = "#C6DAF1", NavOn = "#1A4884", DangerBg = "#5A2438", DangerFg = "#FFD5D2", Body = "Bahnschrift, Segoe UI", Display = "Cascadia Mono, Consolas"
        },
    ];

    public static Look Find(string? id) => All.FirstOrDefault(l => l.Id == id) ?? All[0];

    // ---- Readability

    static (double R, double G, double B) Rgb(string hex) => (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));
    static double Luminance(string hex)
    {
        static double C(double v) => (v /= 255) <= .03928 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        var (r, g, b) = Rgb(hex); return .2126 * C(r) + .7152 * C(g) + .0722 * C(b);
    }
    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    public static double Contrast(string a, string b) { var (x, y) = (Luminance(a), Luminance(b)); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }

    /// <summary>The accent is also used for text, so a colour that would be hard to read is moved towards white or black until it is not.</summary>
    public string Readable(string hex) => Readable(hex, Light ? 0 : 255, Panel, PanelTop ?? Panel);
    /// <summary>The accent for the menu, which is dark in every theme.</summary>
    public string ReadableInMenu(string hex) => Readable(hex, 255, Side, NavOn);
    static string Readable(string hex, int to, string on, string on2)
    {
        var (r, g, b) = Rgb(hex); var c = hex;
        for (var t = 0.0; t <= 1 && Math.Min(Contrast(c, on), Contrast(c, on2)) < 4.5; t += .05) c = $"#{(int)(r + (to - r) * t):X2}{(int)(g + (to - g) * t):X2}{(int)(b + (to - b) * t):X2}";
        return c;
    }
    public static string TextOn(string hex) => Contrast(hex, "#08111C") >= 4.5 ? "#08111C" : Contrast(hex, "#FFFFFF") >= 4.5 ? "#FFFFFF" : "#000000";
}