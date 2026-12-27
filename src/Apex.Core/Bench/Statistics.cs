using System.Globalization;
using Apex.Core.Privileged;

namespace Apex.Core.Bench;

public enum Verdict { Improved, NoDifference, Degraded, Inconclusive }

public sealed record Comparison(Verdict Verdict, double BeforeMean, double AfterMean, double ChangePercent, double LowPercent, double HighPercent, string Explanation);

public static class Stats
{
    public static double Sd(IReadOnlyList<double> x)
    {
        if (x.Count < 2) return 0;
        var m = x.Average();
        return Math.Sqrt(x.Sum(v => (v - m) * (v - m)) / (x.Count - 1));
    }
    public static double Cv(IReadOnlyList<double> x) => x.Average() is var m && m != 0 ? 100 * Sd(x) / Math.Abs(m) : 0;

    /// <summary>Two-sided 95% critical value of Student's t.</summary>
    public static double T95(double df)
    {
        double[] t = [12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228, 2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086];
        return df <= 1 ? t[0] : df < 20 ? t[(int)Math.Floor(df) - 1] : df < 40 ? 2.05 : df < 100 ? 2.0 : 1.96;
    }

    /// <summary>
    /// Welch 95% confidence interval on the change. A verdict of better or worse needs the interval to exclude
    /// zero and the change to exceed minEffectPercent; "no difference" needs the whole interval to be small.
    /// </summary>
    public static Comparison Compare(IReadOnlyList<double> before, IReadOnlyList<double> after, bool higherIsBetter, double minEffectPercent = 1)
    {
        if (before.Count < 3 || after.Count < 3) return new(Verdict.Inconclusive, before.DefaultIfEmpty().Average(), after.DefaultIfEmpty().Average(), 0, 0, 0, "At least 3 trials on each side are needed.");
        double a = before.Average(), b = after.Average();
        if (a == 0) return b == 0 ? new(Verdict.NoDifference, 0, 0, 0, 0, 0, "Both sides measured zero.") : new(Verdict.Inconclusive, a, b, 0, 0, 0, "The baseline was zero, so a percentage change is undefined.");
        double va = Sd(before) * Sd(before) / before.Count, vb = Sd(after) * Sd(after) / after.Count, se = Math.Sqrt(va + vb);
        var df = se == 0 ? 100 : (va + vb) * (va + vb) / (va * va / (before.Count - 1) + vb * vb / (after.Count - 1));
        var half = T95(df) * se;
        double Pct(double v) => 100 * v / Math.Abs(a);
        double change = Pct(b - a), lo = Pct(b - a - half), hi = Pct(b - a + half);
        var range = $"{change:+0.0;-0.0;0.0}% (95% range {lo:+0.0;-0.0;0.0}% to {hi:+0.0;-0.0;0.0}%)";
        if (lo > 0 || hi < 0)
        {
            if (Math.Abs(change) < minEffectPercent) return new(Verdict.NoDifference, a, b, change, lo, hi, $"Consistent but too small to matter: {range}.");
            var better = change > 0 == higherIsBetter;
            return new(better ? Verdict.Improved : Verdict.Degraded, a, b, change, lo, hi, range + ".");
        }
        return hi - lo <= 4 * minEffectPercent ? new(Verdict.NoDifference, a, b, change, lo, hi, $"Within run-to-run variation: {range}.")
            : new(Verdict.Inconclusive, a, b, change, lo, hi, $"Runs vary too much to tell: {range}. Close other programs and run more trials.");
    }
}

public sealed record FrameStats(int Frames, double AvgFps, double Low1Fps, double Low01Fps, double AvgMs, double P99Ms, double StutterPercent, double? GpuBusyPercent)
{
    /// <summary>"1% low" is the average frame rate of the slowest 1% of frames, computed from total time.</summary>
    public static FrameStats From(FrameData d)
    {
        var f = d.FrameMs;
        if (f.Length < 10) throw new InvalidOperationException("Too few frames were captured. Make sure the game is running and drawing.");
        var worst = f.OrderDescending().ToArray();
        double Low(double share) { var n = Math.Max(1, (int)(f.Length * share)); return 1000 / worst.Take(n).Average(); }
        var avg = f.Average();
        // A stutter is a frame that took over twice the average of its 10 neighbours before it.
        var stutters = 0; double window = f.Take(10).Sum();
        for (var i = 10; i < f.Length; i++) { if (f[i] > window / 10 * 2) stutters++; window += f[i] - f[i - 10]; }
        var gpu = d.GpuBusyMs.Length == f.Length ? Math.Min(100, 100 * d.GpuBusyMs.Sum() / f.Sum()) : (double?)null;
        return new(f.Length, 1000 / avg, Low(.01), Low(.001), avg, worst[Math.Max(0, (int)(f.Length * .01) - 1)], 100.0 * stutters / f.Length, gpu);
    }

    public string Bottleneck => GpuBusyPercent switch
    {
        null => "Not enough data.",
        >= 95 => "GPU-limited: lower resolution or GPU-heavy settings to gain frame rate. CPU tweaks will not help here.",
        <= 80 => "CPU-limited (or frame-capped): the GPU waits for work. Lower CPU-heavy settings such as view distance and crowds.",
        _ => "Balanced: CPU and GPU are both close to their limit."
    };
}

public static class PresentMonCsv
{
    public static FrameData Parse(string csv)
    {
        var lines = csv.Replace("\0", "").Replace("\uFEFF", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var h = Array.FindIndex(lines, l => l.StartsWith("Application,", StringComparison.OrdinalIgnoreCase));
        if (h < 0) return new([], []);
        var cols = lines[h].Split(',');
        int Col(params string[] names) => Array.FindIndex(cols, c => names.Contains(c, StringComparer.OrdinalIgnoreCase));
        int ft = Col("FrameTime", "MsBetweenPresents"), gb = Col("GPUBusy", "MsGPUActive", "MsGPUBusy"), sc = Col("SwapChainAddress");
        if (ft < 0) return new([], []);
        // A process can own several swap chains (launcher overlay, video); keep the busiest one.
        var rows = lines[(h + 1)..].Select(l => l.Split(',')).Where(r => r.Length == cols.Length).ToList();
        if (sc >= 0 && rows.Count > 0) rows = rows.GroupBy(r => r[sc]).MaxBy(g => g.Count())!.ToList();
        var frames = new List<double>(); var gpu = new List<double>();
        foreach (var r in rows)
        {
            if (!double.TryParse(r[ft], CultureInfo.InvariantCulture, out var ms) || ms <= 0) continue;
            frames.Add(ms);
            if (gb >= 0 && double.TryParse(r[gb], CultureInfo.InvariantCulture, out var g)) gpu.Add(g);
        }
        return new([.. frames], [.. gpu]);
    }
}
