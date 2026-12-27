using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Apex.Core.Hardware;

namespace Apex.Core.Network;

public sealed record LatencyStats(int Sent, int Lost, double Min, double Avg, double Median, double P95, double Max, double Jitter)
{
    public double LossPercent => Sent == 0 ? 0 : 100.0 * Lost / Sent;

    /// <summary>Jitter is the mean difference between consecutive replies (the RFC 3550 idea without smoothing).</summary>
    public static LatencyStats From(IReadOnlyList<double?> samples)
    {
        var ok = samples.Where(s => s is not null).Select(s => s!.Value).ToArray();
        if (ok.Length == 0) return new(samples.Count, samples.Count, 0, 0, 0, 0, 0, 0);
        var sorted = ok.Order().ToArray();
        var jitter = ok.Length < 2 ? 0 : Enumerable.Range(1, ok.Length - 1).Average(i => Math.Abs(ok[i] - ok[i - 1]));
        return new(samples.Count, samples.Count - ok.Length, sorted[0], ok.Average(), Q(.5), Q(.95), sorted[^1], jitter);
        double Q(double q) => sorted[(int)Math.Round(q * (sorted.Length - 1))];
    }
}

public sealed record Hop(int Ttl, string? Address, string? Name, double? Ms, double Loss);
public sealed record DnsResult(string Provider, string Server, double? MedianMs, double? P95Ms, int Failures, int Queries);
public sealed record BufferbloatResult(LatencyStats Idle, LatencyStats Down, LatencyStats Up, double DownMbps, double UpMbps)
{
    public double AddedDown => Math.Max(0, Down.Median - Idle.Median);
    public double AddedUp => Math.Max(0, Up.Median - Idle.Median);
    public double Worst => Math.Max(AddedDown, AddedUp);
    public string Grade => Worst switch { < 5 => "A+", < 30 => "A", < 60 => "B", < 200 => "C", < 400 => "D", _ => "F" };
    public string Advice => Worst < 30 ? "Latency stays steady under load. No action needed."
        : "Latency rises when the connection is busy (bufferbloat). Windows settings cannot fix this. Enable SQM on your router with CAKE or FQ-CoDel, and set its limits to about 90% of the speeds measured here.";
}

/// <summary>Separates delay on your own network from delay beyond it.</summary>
public sealed record PathReport(string? Gateway, LatencyStats? Local, string? IspHop, LatencyStats? Isp, string Target, LatencyStats Server, double? DnsMs)
{
    public string Diagnosis
    {
        get
        {
            if (Server.Sent > 0 && Server.Lost == Server.Sent) return $"{Target} does not answer ping. Try another server.";
            if (Local is { } l && (l.LossPercent > 1 || l.P95 > 15 || l.Jitter > 5)) return "The unstable part is between this PC and your router. Use Ethernet, or move closer to the router and prefer 5 GHz.";
            if (Isp is { LossPercent: < 100 } i && (i.LossPercent > 2 || i.Median - (Local?.Median ?? 0) > 30)) return "Delay or loss starts at your internet provider's first hop. Tweaks on this PC cannot fix that; contact the provider with these numbers.";
            if (Server.LossPercent > 1) return "Your local network is clean; packets are being lost further along the route.";
            if (Server.Median > 80) return "Your local network is clean. Most of the delay is distance or routing to the server: choose a closer region.";
            return "No problem found on this path.";
        }
    }
}

public static class NetDiagnostics
{
    static readonly byte[] Payload = new byte[32];

    public static async Task<double?> PingOnce(IPAddress address, int timeout = 1000)
    {
        using var p = new Ping();
        try
        {
            // The API rounds to whole milliseconds, so use the clock when a reply arrives and 0 would be reported.
            var t = Stopwatch.GetTimestamp();
            var r = await p.SendPingAsync(address, timeout, Payload);
            var ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            return r.Status == IPStatus.Success ? Math.Min(ms, r.RoundtripTime + 1) : null;
        }
        catch (PingException) { return null; }
    }

    public static async Task<LatencyStats> Measure(IPAddress a, int count, int intervalMs, CancellationToken ct = default, Action<double?>? each = null)
    {
        var list = new List<double?>();
        for (var i = 0; i < count && !ct.IsCancellationRequested; i++)
        {
            var t = Stopwatch.GetTimestamp();
            var v = await PingOnce(a);
            list.Add(v); each?.Invoke(v);
            var left = intervalMs - (int)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if (left > 0 && i < count - 1) try { await Task.Delay(left, ct); } catch (OperationCanceledException) { break; }
        }
        return LatencyStats.From(list);
    }

    public static async Task<IPAddress> Resolve(string host)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        if (Uri.CheckHostName(host) != UriHostNameType.Dns) throw new ArgumentException("Enter a host name or IP address.");
        var all = await Dns.GetHostAddressesAsync(host);
        return all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault() ?? throw new ArgumentException("That name has no address.");
    }

    public static IPAddress? Gateway() => HardwareDetector.ActiveInterface()?.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    public static async Task<List<Hop>> Trace(string host, int probes = 3, CancellationToken ct = default)
    {
        var target = await Resolve(host);
        // All hops are probed in parallel, so a route with silent routers still finishes in a few seconds.
        var hops = await Task.WhenAll(Enumerable.Range(1, 30).Select(async ttl =>
        {
            var times = new List<double>(); IPAddress? addr = null; var reached = false;
            for (var i = 0; i < probes && !ct.IsCancellationRequested; i++)
            {
                using var p = new Ping();
                try
                {
                    var t = Stopwatch.GetTimestamp();
                    var r = await p.SendPingAsync(target, 1500, Payload, new PingOptions(ttl, true));
                    if (r.Status is IPStatus.TtlExpired or IPStatus.Success) { times.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); addr = r.Address; reached |= r.Status == IPStatus.Success; }
                }
                catch (PingException) { }
            }
            return (Hop: new Hop(ttl, addr?.ToString(), null, times.Count > 0 ? times.Min() : null, 100.0 * (probes - times.Count) / probes), Reached: reached);
        }));
        var end = Array.FindIndex(hops, h => h.Reached);
        var route = (end >= 0 ? hops[..(end + 1)] : hops[..(Array.FindLastIndex(hops, h => h.Hop.Address is not null) + 1)]).Select(h => h.Hop);
        return [.. await Task.WhenAll(route.Select(async h =>
        {
            if (h.Address is null) return h;
            try { return h with { Name = (await Dns.GetHostEntryAsync(h.Address, ct).WaitAsync(TimeSpan.FromSeconds(2), ct)).HostName }; }
            catch (Exception e) when (e is SocketException or TimeoutException or OperationCanceledException) { return h; }
        }))];
    }

    public static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168);
    }

    public static async Task<PathReport> AnalysePath(string host, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var isName = !IPAddress.TryParse(host, out _);
        var target = await Resolve(host);
        double? dns = isName ? sw.Elapsed.TotalMilliseconds : null;
        var gw = Gateway();
        var route = await Trace(target.ToString(), 1, ct);
        var isp = route.Select(h => h.Address).OfType<string>().Select(IPAddress.Parse).FirstOrDefault(a => !IsPrivate(a) && !a.Equals(target));
        var local = gw is null ? null : Measure(gw, 40, 100, ct);
        var ispT = isp is null ? null : Measure(isp, 40, 100, ct);
        var server = Measure(target, 40, 100, ct);
        return new(gw?.ToString(), local is null ? null : await local, isp?.ToString(), ispT is null ? null : await ispT, host, await server, dns);
    }

    /// <summary>Largest unfragmented IPv4 packet to a host. Returns the MTU (payload + 28 header bytes), or null if ICMP is filtered.</summary>
    public static async Task<int?> PathMtu(string host)
    {
        var a = await Resolve(host);
        async Task<bool> Fits(int payload)
        {
            for (var i = 0; i < 2; i++)
            {
                using var p = new Ping();
                try { var r = await p.SendPingAsync(a, 1000, new byte[payload], new PingOptions(64, true)); if (r.Status == IPStatus.Success) return true; if (r.Status == IPStatus.PacketTooBig) return false; }
                catch (PingException) { return false; }
            }
            return false;
        }
        if (!await Fits(548)) return null;
        int lo = 548, hi = 1472;
        if (await Fits(hi)) return 1500;
        while (hi - lo > 1) { var mid = (lo + hi) / 2; if (await Fits(mid)) lo = mid; else hi = mid; }
        return lo + 28;
    }

    // ---- DNS -------------------------------------------------------------------------------------

    static readonly string[] Names = ["www.microsoft.com", "store.steampowered.com", "www.wikipedia.org", "discord.com", "www.epicgames.com", "github.com", "www.youtube.com", "www.nvidia.com"];

    public static byte[] BuildQuery(ushort id, string name)
    {
        var q = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.Split('.')) { q.Add((byte)label.Length); q.AddRange(Encoding.ASCII.GetBytes(label)); }
        q.AddRange([0, 0, 1, 0, 1]);
        return [.. q];
    }

    public static bool IsAnswer(ReadOnlySpan<byte> r, ushort id) => r.Length >= 12 && BinaryPrimitives.ReadUInt16BigEndian(r) == id && (r[2] & 0x80) != 0 && (r[3] & 0xF) == 0;

    static async Task<double?> Lookup(IPAddress server, string name)
    {
        using var s = new UdpClient(server.AddressFamily);
        var id = (ushort)Random.Shared.Next(65536);
        try
        {
            s.Connect(server, 53);
            var t = Stopwatch.GetTimestamp();
            await s.SendAsync(BuildQuery(id, name));
            using var cts = new CancellationTokenSource(1500);
            while (true)
            {
                var r = await s.ReceiveAsync(cts.Token);
                if (IsAnswer(r.Buffer, id)) return Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return null; }
    }

    public static async Task<List<DnsResult>> BenchmarkDns(CancellationToken ct = default)
    {
        var list = Tweaks.Catalog.DnsProviders.Select(p => (p.Value.Name, Ip: IPAddress.Parse(p.Value.Servers[0]))).ToList();
        foreach (var d in HardwareDetector.ActiveInterface()?.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Take(1) ?? [])
            if (list.All(l => !l.Ip.Equals(d))) list.Insert(0, ("Current", d));
        // Rounds alternate between servers so a momentary network hiccup does not penalise only one of them.
        var times = list.Select(_ => new List<double?>()).ToArray();
        for (var round = 0; round < 3; round++)
            foreach (var n in Names)
            {
                ct.ThrowIfCancellationRequested();
                var r = await Task.WhenAll(list.Select(l => Lookup(l.Ip, n)));
                for (var i = 0; i < r.Length; i++) times[i].Add(r[i]);
            }
        return list.Select((l, i) =>
        {
            var s = LatencyStats.From(times[i]);
            return new DnsResult(l.Name, l.Ip.ToString(), s.Lost == s.Sent ? null : s.Median, s.Lost == s.Sent ? null : s.P95, s.Lost, s.Sent);
        }).OrderBy(r => r.MedianMs ?? double.MaxValue).ToList();
    }

    // ---- Bufferbloat -----------------------------------------------------------------------------

    /// <summary>
    /// Loads the line with generated data from Cloudflare's public speed-test endpoint while pinging. Runs only
    /// when the user starts it; uploads are zero bytes, never user data.
    /// </summary>
    public static async Task<BufferbloatResult> Bufferbloat(IProgress<string>? progress = null, CancellationToken ct = default, int seconds = 10)
    {
        var target = IPAddress.Parse("1.1.1.1");
        using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 8 }) { Timeout = Timeout.InfiniteTimeSpan };
        progress?.Report("Measuring idle latency");
        var idle = await Measure(target, 40, 100, ct);
        progress?.Report("Measuring latency while downloading");
        var (down, dMbps) = await Loaded(async (t, add) =>
        {
            var buf = new byte[81920];
            using var r = await http.GetAsync("https://speed.cloudflare.com/__down?bytes=50000000", HttpCompletionOption.ResponseHeadersRead, t);
            r.EnsureSuccessStatusCode();
            using var s = await r.Content.ReadAsStreamAsync(t);
            for (int n; (n = await s.ReadAsync(buf, t)) > 0;) add(n);
        });
        progress?.Report("Measuring latency while uploading");
        var (up, uMbps) = await Loaded(async (t, add) =>
        {
            using var r = await http.PostAsync("https://speed.cloudflare.com/__up", new ZeroContent(10_000_000, add), t);
            r.EnsureSuccessStatusCode();
        });
        return new(idle, down, up, dMbps, uMbps);

        async Task<(LatencyStats, double)> Loaded(Func<CancellationToken, Action<long>, Task> transfer)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            long bytes = 0; Exception? failure = null;
            var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                    try { await transfer(cts.Token, n => Interlocked.Add(ref bytes, n)); }
                    catch (OperationCanceledException) { }
                    catch (Exception e) when (e is HttpRequestException or IOException) { failure = e; await Task.Delay(300); }
            })).ToArray();
            await Task.Delay(2000, ct); // let the queue build before measuring
            var start = Interlocked.Read(ref bytes); var sw = Stopwatch.StartNew();
            var stats = await Measure(target, seconds * 10, 100, ct);
            var mbps = (Interlocked.Read(ref bytes) - start) * 8 / 1e6 / sw.Elapsed.TotalSeconds;
            cts.Cancel();
            await Task.WhenAll(workers);
            if (bytes == 0) throw new InvalidOperationException("The speed-test server could not be reached: " + (failure?.Message ?? "no data"));
            return (stats, mbps);
        }
    }

    sealed class ZeroContent(long length, Action<long> sent) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream s, TransportContext? c) => SerializeToStreamAsync(s, c, default);
        protected override async Task SerializeToStreamAsync(Stream s, TransportContext? c, CancellationToken ct)
        {
            var b = new byte[32768];
            for (var left = length; left > 0; left -= b.Length) { await s.WriteAsync(b.AsMemory(0, (int)Math.Min(left, b.Length)), ct); sent(Math.Min(left, b.Length)); }
        }
        protected override bool TryComputeLength(out long l) { l = length; return true; }
    }

    /// <summary>AWS regions host many game servers, so they are a fair stand-in for "which region is closest".</summary>
    public static readonly (string Name, string Code)[] Regions =
    [
        ("US East (Virginia)", "us-east-1"), ("US East (Ohio)", "us-east-2"), ("US West (Oregon)", "us-west-2"), ("US West (California)", "us-west-1"), ("Canada", "ca-central-1"), ("Brazil", "sa-east-1"),
        ("Ireland", "eu-west-1"), ("London", "eu-west-2"), ("Paris", "eu-west-3"), ("Frankfurt", "eu-central-1"), ("Stockholm", "eu-north-1"), ("Milan", "eu-south-1"),
        ("Bahrain", "me-south-1"), ("UAE", "me-central-1"), ("Cape Town", "af-south-1"), ("Mumbai", "ap-south-1"), ("Singapore", "ap-southeast-1"), ("Sydney", "ap-southeast-2"), ("Tokyo", "ap-northeast-1"), ("Seoul", "ap-northeast-2"), ("Hong Kong", "ap-east-1")
    ];

    /// <summary>Time for one TCP handshake: a round trip, and it works where ping is blocked.</summary>
    static async Task<double?> Handshake(IPAddress a)
    {
        using var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp); using var cts = new CancellationTokenSource(2500);
        try { var t = Stopwatch.GetTimestamp(); await s.ConnectAsync(a, 443, cts.Token); return Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return null; }
    }

    public static async Task<List<(string Name, double? Ms)>> CompareRegions(CancellationToken ct = default)
    {
        using var gate = new SemaphoreSlim(6);
        var r = await Task.WhenAll(Regions.Select(async x =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var a = await Resolve($"ec2.{x.Code}.amazonaws.com"); var best = new List<double>();
                for (var i = 0; i < 4; i++) if (await Handshake(a) is { } ms) best.Add(ms);
                return (x.Name, best.Count == 0 ? null : (double?)best.Min());
            }
            catch (Exception e) when (e is SocketException or ArgumentException) { return (x.Name, null); }
            finally { gate.Release(); }
        }));
        return r.OrderBy(x => x.Item2 ?? double.MaxValue).ToList();
    }

    /// <summary>0-100. Weights: loss hurts most, then jitter, then loaded latency. Distance to the server is not penalised.</summary>
    public static int StabilityScore(LatencyStats s, double? addedUnderLoad = null)
    {
        if (s.Sent == 0 || s.Lost == s.Sent) return 0;
        var score = 100 - Math.Min(50, s.LossPercent * 10) - Math.Min(30, s.Jitter * 1.5) - Math.Min(10, Math.Max(0, s.P95 - s.Median) * .3) - Math.Min(20, (addedUnderLoad ?? 0) * .1);
        return (int)Math.Clamp(Math.Round(score), 0, 100);
    }
}
