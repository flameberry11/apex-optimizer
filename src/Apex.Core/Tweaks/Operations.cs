using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Apex.Core.Engine;
using Apex.Core.Native;
using Microsoft.Win32;
using State = System.Collections.Generic.IReadOnlyDictionary<string, string?>;

namespace Apex.Core.Tweaks;

public static class Cmd
{
    /// <summary>Runs a System32 tool without a shell. Arguments are passed as a list, so nothing is re-parsed.</summary>
    public static string Run(string exe, int timeoutMs, params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exe}.");
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { p.Kill(true); throw new TimeoutException($"{exe} did not finish in {timeoutMs / 1000} s."); }
        var text = (o.Result + e.Result).Trim();
        // 3010 = success, restart required.
        if (p.ExitCode is not (0 or 3010)) throw new InvalidOperationException($"{exe} failed ({p.ExitCode}): {text[..Math.Min(300, text.Length)]}");
        return text;
    }

    /// <summary>For the few cmdlets without a usable native API. The script is a constant; values arrive as environment variables.</summary>
    public static string PowerShell(string script, int timeoutMs, params (string Name, string Value)[] env)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; " + script }) psi.ArgumentList.Add(a);
        foreach (var (n, v) in env) psi.Environment[n] = v;
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { p.Kill(true); throw new TimeoutException("PowerShell did not finish in time."); }
        if (p.ExitCode != 0) throw new InvalidOperationException(e.Result.Trim().Split('\n')[0]);
        return o.Result.Trim();
    }
}

/// <summary>Shared behaviour: options map to complete target states, matching is plain comparison.</summary>
public abstract class StateOperation : ITweakOperation
{
    public required IReadOnlyList<TweakOption> Options { get; init; }
    public abstract IReadOnlyList<string> Targets { get; }
    public virtual string? Unavailable() => null;
    public abstract SortedDictionary<string, string?> Capture();
    public virtual SortedDictionary<string, string?> CaptureLike(State state) => Capture();
    public abstract string? Match(State state);
    public abstract void Apply(string optionKey);
    public abstract void Restore(State state);
    protected abstract bool ValidValue(string target, string? value);

    public void ValidateState(State state)
    {
        if (state.Count != Targets.Count) throw new InvalidDataException("Saved state has the wrong number of values.");
        foreach (var t in Targets)
            if (!state.TryGetValue(t, out var v) || !ValidValue(t, v)) throw new InvalidDataException($"Saved state is not valid for {t}.");
    }

    protected void RequireOption(string key)
    {
        if (Options.All(o => o.Key != key)) throw new ArgumentException($"'{key}' is not an option.");
    }
}

public sealed record RegTarget(RegistryHive Hive, string Path, string Name, RegistryValueKind Kind = RegistryValueKind.DWord)
{
    public string Id => $"{(Hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU")}\\{Path}\\{Name}";
}

/// <summary>Registry values. Option values align with targets; null means the value is absent (the Windows default).</summary>
public sealed class RegistryOperation : StateOperation
{
    public required RegTarget[] Items { get; init; }
    public required Dictionary<string, object?[]> Values { get; init; }
    /// <summary>Key of the option an absent value is equivalent to.</summary>
    public string? AbsentMeans { get; init; }
    public Regex? StringPattern { get; init; }
    public bool RequireExisting { get; init; }

    public override IReadOnlyList<string> Targets => field ??= Items.Select(i => i.Id).ToArray();
    static RegistryKey Root(RegTarget t) => RegistryKey.OpenBaseKey(t.Hive, RegistryView.Registry64);

    public override string? Unavailable()
    {
        if (!RequireExisting) return null;
        foreach (var t in Items) { using var r = Root(t); using var k = r.OpenSubKey(t.Path); if (k is null) return "This setting does not exist on this PC."; }
        return null;
    }

    public override SortedDictionary<string, string?> Capture()
    {
        var s = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var t in Items)
        {
            using var r = Root(t);
            s[t.Id] = Encode(HardwareRead(r, t));
        }
        return s;
    }

    static object? HardwareRead(RegistryKey r, RegTarget t)
    {
        using var k = r.OpenSubKey(t.Path);
        return k?.GetValue(t.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    static string? Encode(object? v) => v switch
    {
        null => null,
        int i => "dword:" + unchecked((uint)i).ToString(CultureInfo.InvariantCulture),
        string s => "string:" + s,
        string[] m => "multi:" + string.Join('|', m),
        _ => "other:" + v
    };

    static object Decode(string v) => v.Split(':', 2) switch
    {
        ["dword", var d] => unchecked((int)uint.Parse(d, CultureInfo.InvariantCulture)),
        ["string", var s] => s,
        ["multi", var m] => m.Split('|'),
        _ => throw new InvalidDataException("Unsupported registry value type.")
    };

    public override string? Match(State state)
    {
        foreach (var o in Options)
        {
            var want = Values[o.Key];
            if (Items.Select((t, i) => state[t.Id] == Encode(want[i])).All(x => x)) return o.Key;
        }
        return AbsentMeans is not null && Items.All(t => state[t.Id] is null) ? AbsentMeans : null;
    }

    public override void Apply(string key)
    {
        RequireOption(key);
        for (var i = 0; i < Items.Length; i++) Write(Items[i], Values[key][i]);
    }

    public override void Restore(State state)
    {
        foreach (var t in Items) Write(t, state[t.Id] is { } v ? Decode(v) : null);
    }

    static void Write(RegTarget t, object? value)
    {
        using var r = Root(t);
        if (value is null)
        {
            bool empty;
            using (var k = r.OpenSubKey(t.Path, true)) { k?.DeleteValue(t.Name, false); empty = k is { ValueCount: 0, SubKeyCount: 0 }; }
            // Policy keys exist only to hold values, so do not leave an empty one behind.
            if (empty && t.Path.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase)) r.DeleteSubKey(t.Path, false);
            return;
        }
        using var key = r.CreateSubKey(t.Path, true);
        key.SetValue(t.Name, value, t.Kind);
    }

    protected override bool ValidValue(string target, string? v)
    {
        if (v is null) return true;
        var kind = Items.First(i => i.Id == target).Kind;
        if (kind == RegistryValueKind.DWord) return v.StartsWith("dword:") && uint.TryParse(v[6..], out _);
        if (kind == RegistryValueKind.String && !v.StartsWith("string:") || kind == RegistryValueKind.MultiString && !v.StartsWith("multi:")) return false;
        return v.Length < 1024 && (StringPattern?.IsMatch(v[(v.IndexOf(':') + 1)..]) ?? target.StartsWith("HKCU"));
    }
}

/// <summary>One "Name=Value;" pair inside a string value that Windows Settings shares between several switches.</summary>
public sealed class PackedStringOperation(string path, string valueName, string pair, string? absentMeans) : StateOperation
{
    public override IReadOnlyList<string> Targets => [pair];
    static Dictionary<string, string> Parse(string? s) => (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
    Dictionary<string, string> Load() => Parse(Registry.CurrentUser.OpenSubKey(path)?.GetValue(valueName) as string);
    public override SortedDictionary<string, string?> Capture() => new() { [pair] = Load().GetValueOrDefault(pair) };
    public override string? Match(State s) => s[pair] is not { } v ? absentMeans : Options.Any(o => o.Key == v) ? v : null;
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s[pair]);
    void Set(string? v)
    {
        var d = Load();
        if (v is null) d.Remove(pair); else d[pair] = v;
        using var k = Registry.CurrentUser.CreateSubKey(path);
        k.SetValue(valueName, string.Concat(d.Select(p => $"{p.Key}={p.Value};")));
    }
    protected override bool ValidValue(string t, string? v) => v is null or { Length: < 16 };
}

/// <summary>A processor/bus power setting (AC value) of the active power scheme, via powrprof.</summary>
public sealed class PowerOperation(Guid subgroup, Guid setting, Dictionary<string, uint> values) : StateOperation
{
    public override IReadOnlyList<string> Targets => ["scheme", "ac"];
    public override string? Unavailable() => Power.TryRead(Power.ActiveScheme(), subgroup, setting, out _) ? null : "The active power plan does not expose this setting on this PC.";
    public override SortedDictionary<string, string?> Capture() => Read(Power.ActiveScheme());
    public override SortedDictionary<string, string?> CaptureLike(State state) => Read(Guid.Parse(state["scheme"]!));
    SortedDictionary<string, string?> Read(Guid scheme) => Power.TryRead(scheme, subgroup, setting, out var v)
        ? new() { ["scheme"] = scheme.ToString(), ["ac"] = v.ToString(CultureInfo.InvariantCulture) }
        : throw new InvalidOperationException("The power setting could not be read.");
    public override string? Match(State s) => values.FirstOrDefault(p => p.Value.ToString(CultureInfo.InvariantCulture) == s["ac"]).Key;
    public override void Apply(string key) { RequireOption(key); Power.Write(Power.ActiveScheme(), subgroup, setting, values[key]); }
    public override void Restore(State s) => Power.Write(Guid.Parse(s["scheme"]!), subgroup, setting, uint.Parse(s["ac"]!, CultureInfo.InvariantCulture));
    protected override bool ValidValue(string t, string? v) => t == "ac" ? uint.TryParse(v, out _) : Guid.TryParse(v, out var g) && Power.Schemes().Any(s => s.Id == g);
}

/// <summary>Options re-read on every use, for choices the user can add to while APEX runs.</summary>
public sealed class LiveOptions(Func<IReadOnlyList<TweakOption>> read) : IReadOnlyList<TweakOption>
{
    public TweakOption this[int i] => read()[i];
    public int Count => read().Count;
    public IEnumerator<TweakOption> GetEnumerator() => read().GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Active power plan. Options are the plans installed on this PC.</summary>
public sealed class PowerPlanOperation : StateOperation
{
    public override IReadOnlyList<string> Targets => ["scheme"];
    public override SortedDictionary<string, string?> Capture() => new() { ["scheme"] = Power.ActiveScheme().ToString() };
    public override string? Match(State s) => s["scheme"];
    public override void Apply(string key) { RequireOption(key); Power.Activate(Guid.Parse(key)); }
    public override void Restore(State s) => Power.Activate(Guid.Parse(s["scheme"]!));
    protected override bool ValidValue(string t, string? v) => Guid.TryParse(v, out var g) && Power.Schemes().Any(s => s.Id == g);
}

/// <summary>Service start type through the Service Control Manager, for an allowlisted service.</summary>
public sealed class ServiceOperation(string service) : StateOperation
{
    public static readonly string[] Allowed = ["SysMain", "WSearch", "DiagTrack", "Fax", "MapsBroker", "RetailDemo", "WMPNetworkSvc", "PhoneSvc", "WerSvc", "RemoteRegistry", "Spooler", "bthserv", "PcaSvc", "wisvc", "dmwappushservice", "TrkWks"];
    public override IReadOnlyList<string> Targets => [service];
    string Key => @"SYSTEM\CurrentControlSet\Services\" + service;
    public override string? Unavailable() => Registry.LocalMachine.OpenSubKey(Key) is null ? "This service is not installed." : null;
    public override SortedDictionary<string, string?> Capture()
    {
        using var k = Registry.LocalMachine.OpenSubKey(Key) ?? throw new InvalidOperationException("Service not found.");
        var start = Convert.ToInt32(k.GetValue("Start", 3));
        return new() { [service] = start switch { 2 => Convert.ToInt32(k.GetValue("DelayedAutostart", 0)) == 1 ? "delayed" : "auto", 3 => "manual", 4 => "disabled", _ => "start" + start } };
    }
    public override string? Match(State s) => Options.Any(o => o.Key == s[service]) ? s[service] : null;
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s[service]!);
    void Set(string mode)
    {
        if (!Allowed.Contains(service)) throw new UnauthorizedAccessException("Service is not on the allowlist.");
        Cmd.Run("sc.exe", 15000, "config", service, "start=", mode switch { "auto" => "auto", "delayed" => "delayed-auto", "manual" => "demand", "disabled" => "disabled", _ => throw new InvalidDataException() });
        try
        {
            if (mode is "disabled") Cmd.Run("sc.exe", 15000, "stop", service);
            else if (mode is "auto" or "delayed") Cmd.Run("sc.exe", 15000, "start", service);
        }
        // Already stopped/started, or busy: the start type is what this tweak guarantees.
        catch (InvalidOperationException e) { Log.Write($"service {service}: {e.Message}"); }
    }
    protected override bool ValidValue(string t, string? v) => v is "auto" or "delayed" or "manual" or "disabled";
}

/// <summary>Enabled state of an allowlisted scheduled task through the Task Scheduler COM API.</summary>
public sealed class TaskOperation(string folder, string name) : StateOperation
{
    public override IReadOnlyList<string> Targets => [$"{folder}\\{name}"];
    dynamic Open()
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        s.Connect();
        return s.GetFolder(folder).GetTask(name);
    }
    public override string? Unavailable()
    {
        try { _ = (bool)Open().Enabled; return null; }
        catch (Exception e) when (e is COMException or FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException) { return e is UnauthorizedAccessException ? "Only administrators can read this task." : "This task does not exist on this PC."; }
    }
    public override SortedDictionary<string, string?> Capture() => new() { [Targets[0]] = (bool)Open().Enabled ? "on" : "off" };
    public override string? Match(State s) => s[Targets[0]];
    public override void Apply(string key) { RequireOption(key); Open().Enabled = key == "on"; }
    public override void Restore(State s) => Open().Enabled = s[Targets[0]] == "on";
    protected override bool ValidValue(string t, string? v) => v is "on" or "off";
}

/// <summary>Hibernation, switched with powercfg because Windows also has to create or delete hiberfil.sys.</summary>
public sealed class HibernationOperation : StateOperation
{
    public override IReadOnlyList<string> Targets => ["hibernation"];
    public override string? Unavailable() => Native.Power.Hibernation() is { Supported: false, On: false } ? "This PC does not support hibernation." : null;
    public override SortedDictionary<string, string?> Capture() => new() { ["hibernation"] = Native.Power.Hibernation().On ? "on" : "off" };
    public override string? Match(State s) => s["hibernation"];
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s["hibernation"]!);
    static void Set(string key) => Cmd.Run("powercfg.exe", 30000, "/hibernate", key is "on" or "off" ? key : throw new InvalidDataException());
    protected override bool ValidValue(string t, string? v) => v is "on" or "off";
}

/// <summary>Client-area and window animations through SystemParametersInfo.</summary>
public sealed class AnimationOperation : StateOperation
{
    public override IReadOnlyList<string> Targets => ["client", "window"];
    public override SortedDictionary<string, string?> Capture() => new() { ["client"] = Win32.GetClientAnimation() ? "on" : "off", ["window"] = Win32.GetWindowAnimation() ? "on" : "off" };
    public override string? Match(State s) => s["client"] == s["window"] ? s["client"] : null;
    public override void Apply(string key) { RequireOption(key); Win32.SetAnimations(key == "on", key == "on"); }
    public override void Restore(State s) => Win32.SetAnimations(s["client"] == "on", s["window"] == "on");
    protected override bool ValidValue(string t, string? v) => v is "on" or "off";
}

/// <summary>Refresh rate of one display, at the resolution it already uses.</summary>
public sealed class RefreshRateOperation(string device) : StateOperation
{
    public override IReadOnlyList<string> Targets => [device];
    public override SortedDictionary<string, string?> Capture() => new() { [device] = Display.GetRate(device).ToString(CultureInfo.InvariantCulture) };
    public override string? Match(State s) => Options.Any(o => o.Key == s[device]) ? s[device] : null;
    public override void Apply(string key) { RequireOption(key); Display.SetRate(device, int.Parse(key, CultureInfo.InvariantCulture)); }
    public override void Restore(State s) => Display.SetRate(device, int.Parse(s[device]!, CultureInfo.InvariantCulture));
    protected override bool ValidValue(string t, string? v) => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i is > 1 and <= 1000;
}

/// <summary>A numeric SystemParametersInfo setting.</summary>
public sealed class DesktopNumberOperation(string name, uint get, uint set, int max) : StateOperation
{
    public override IReadOnlyList<string> Targets => [name];
    public override SortedDictionary<string, string?> Capture() => new() { [name] = Win32.GetNumber(get).ToString(CultureInfo.InvariantCulture) };
    public override string? Match(State s) => Options.Any(o => o.Key == s[name]) ? s[name] : null;
    public override void Apply(string key) { RequireOption(key); Win32.SetNumber(set, int.Parse(key, CultureInfo.InvariantCulture)); }
    public override void Restore(State s) => Win32.SetNumber(set, int.Parse(s[name]!, CultureInfo.InvariantCulture));
    protected override bool ValidValue(string t, string? v) => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i <= max;
}

/// <summary>"Enhance pointer precision". The two thresholds are kept so undo is exact.</summary>
public sealed class PointerPrecisionOperation : StateOperation
{
    static readonly string[] Names = ["threshold1", "threshold2", "acceleration"];
    public override IReadOnlyList<string> Targets => Names;
    public override SortedDictionary<string, string?> Capture() { var v = Win32.GetMouse(); return new(Names.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => (string?)v[x.i].ToString(CultureInfo.InvariantCulture))); }
    public override string? Match(State s) => s["acceleration"] == "0" ? "off" : "on";
    public override void Apply(string key) { RequireOption(key); Win32.SetMouse(key == "on" ? [6, 10, 1] : [0, 0, 0]); }
    public override void Restore(State s) => Win32.SetMouse(Names.Select(n => int.Parse(s[n]!, CultureInfo.InvariantCulture)).ToArray());
    protected override bool ValidValue(string t, string? v) => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i <= (t == "acceleration" ? 2 : 1000);
}

/// <summary>Keyboard shortcuts for Sticky, Filter and Toggle Keys. The accessibility features themselves are not touched.</summary>
public sealed class KeyAidShortcutOperation : StateOperation
{
    static readonly Win32.KeyAid[] Aids = [Win32.KeyAid.Sticky, Win32.KeyAid.Filter, Win32.KeyAid.Toggle];
    public override IReadOnlyList<string> Targets { get; } = Aids.Select(a => a.ToString()).ToArray();
    public override SortedDictionary<string, string?> Capture() => new(Aids.ToDictionary(a => a.ToString(), a => (string?)(Win32.GetAidShortcut(a) ? "on" : "off")));
    public override string? Match(State s) => s.Values.Distinct().Count() == 1 ? s.Values.First() : null;
    public override void Apply(string key) { RequireOption(key); foreach (var a in Aids) Win32.SetAidShortcut(a, key == "on"); }
    public override void Restore(State s) { foreach (var a in Aids) Win32.SetAidShortcut(a, s[a.ToString()] == "on"); }
    protected override bool ValidValue(string t, string? v) => v is "on" or "off";
}

/// <summary>A global TCP parameter, read from the MSFT_* CIM classes and written with netsh.</summary>
public sealed class TcpOperation(string cimClass, string? filter, string property, string[] netsh, Dictionary<string, int> values) : StateOperation
{
    public override IReadOnlyList<string> Targets => [property];
    public override SortedDictionary<string, string?> Capture()
    {
        var v = HardwareQuery($"SELECT * FROM {cimClass}{(filter is null ? "" : " WHERE " + filter)}");
        return new() { [property] = values.FirstOrDefault(p => p.Value == v).Key ?? "raw" + v };
    }
    int HardwareQuery(string q) => Hardware.HardwareDetector.Query(q, m => Convert.ToInt32(m[property]), @"root\StandardCimv2")[0];
    public override string? Match(State s) => Options.Any(o => o.Key == s[property]) ? s[property] : null;
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s[property]!);
    void Set(string key) => Cmd.Run("netsh.exe", 15000, [.. netsh[..^1], netsh[^1] + key]);
    protected override bool ValidValue(string t, string? v) => v is not null && values.ContainsKey(v);
}

/// <summary>Congestion provider of the "internet" template. Provider names are not localized, labels are, so match tokens.</summary>
public sealed class CongestionOperation : StateOperation
{
    static readonly string[] Known = ["cubic", "bbr2", "newreno", "ctcp", "dctcp", "default"];
    public override IReadOnlyList<string> Targets => ["provider"];
    public override SortedDictionary<string, string?> Capture()
    {
        var text = Cmd.Run("netsh.exe", 15000, "int", "tcp", "show", "supplemental", "template=internet");
        var v = text.Split('\n').Select(l => l.Split(':').Last().Trim().ToLowerInvariant()).FirstOrDefault(t => Known.Contains(t));
        return new() { ["provider"] = v ?? throw new InvalidOperationException("The congestion provider could not be read.") };
    }
    public override string? Match(State s) => Options.Any(o => o.Key == s["provider"]) ? s["provider"] : null;
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s["provider"]!);
    static void Set(string p) => Cmd.Run("netsh.exe", 15000, "int", "tcp", "set", "supplemental", "template=internet", "congestionprovider=" + p);
    protected override bool ValidValue(string t, string? v) => Known.Contains(v);
}

/// <summary>An advanced property the adapter's own driver publishes. Only values the driver lists can be written.</summary>
public sealed class NicPropertyOperation(Guid adapter, string keyword, string[] valid) : StateOperation
{
    string Query => $"SELECT * FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE RegistryKeyword='{keyword}'";
    public override IReadOnlyList<string> Targets => [keyword];
    ManagementObject? Find()
    {
        using var s = new ManagementObjectSearcher(@"root\StandardCimv2", Query);
        return s.Get().Cast<ManagementObject>().FirstOrDefault(m => (m["InstanceID"] as string ?? "").Contains(adapter.ToString(), StringComparison.OrdinalIgnoreCase));
    }
    public override string? Unavailable() { using var m = Find(); return m is null ? "The adapter driver does not expose this property." : null; }
    public override SortedDictionary<string, string?> Capture()
    {
        using var m = Find() ?? throw new InvalidOperationException("Adapter property not found.");
        return new() { [keyword] = ((string[])m["RegistryValue"])[0] };
    }
    public override string? Match(State s) => Options.Any(o => o.Key == s[keyword]) ? s[keyword] : null;
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s[keyword]!);
    void Set(string v) => Cmd.PowerShell(
        "$a = Get-NetAdapter -IncludeHidden | Where-Object InterfaceGuid -eq $env:APEX_ADAPTER; Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $env:APEX_KEYWORD -RegistryValue $env:APEX_VALUE",
        60000, ("APEX_ADAPTER", adapter.ToString("B").ToUpperInvariant()), ("APEX_KEYWORD", keyword), ("APEX_VALUE", v));
    protected override bool ValidValue(string t, string? v) => v is not null && valid.Contains(v);
}

/// <summary>IPv4 DNS servers of one adapter. "dhcp" returns control to the router.</summary>
public sealed class DnsOperation(Guid adapter, int index, Dictionary<string, string[]> servers) : StateOperation
{
    public override IReadOnlyList<string> Targets => ["servers"];
    public override SortedDictionary<string, string?> Capture()
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{adapter:B}");
        var v = (k?.GetValue("NameServer") as string ?? "").Replace(' ', ',').Trim(',');
        return new() { ["servers"] = v.Length == 0 ? "dhcp" : v };
    }
    public override string? Match(State s) => s["servers"] == "dhcp" ? "dhcp" : servers.FirstOrDefault(p => string.Join(',', p.Value) == s["servers"]).Key;
    public override void Apply(string key) { RequireOption(key); Set(key == "dhcp" ? null : servers[key]); }
    public override void Restore(State s) => Set(s["servers"] == "dhcp" ? null : s["servers"]!.Split(','));
    void Set(string[]? list)
    {
        using var s = new ManagementObjectSearcher($"SELECT * FROM Win32_NetworkAdapterConfiguration WHERE InterfaceIndex={index}");
        using var m = s.Get().Cast<ManagementObject>().FirstOrDefault() ?? throw new InvalidOperationException("Adapter not found.");
        using var p = m.GetMethodParameters("SetDNSServerSearchOrder");
        p["DNSServerSearchOrder"] = list;
        using var r = m.InvokeMethod("SetDNSServerSearchOrder", p, null);
        var code = Convert.ToUInt32(r["ReturnValue"]);
        if (code > 1) throw new InvalidOperationException($"Windows refused the DNS change (code {code}).");
        try { Cmd.Run("ipconfig.exe", 10000, "/flushdns"); } catch (InvalidOperationException e) { Log.Error("flushdns", e); }
    }
    protected override bool ValidValue(string t, string? v) => v == "dhcp" || v is not null && v.Split(',').Length is > 0 and < 9 && v.Split(',').All(a => System.Net.IPAddress.TryParse(a, out _));
}

/// <summary>IPv4 MTU of one adapter.</summary>
public sealed class MtuOperation(Guid adapter, int index) : StateOperation
{
    public override IReadOnlyList<string> Targets => ["mtu"];
    int? Read() => NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id.Equals(adapter.ToString("B"), StringComparison.OrdinalIgnoreCase))?.GetIPProperties().GetIPv4Properties()?.Mtu;
    public override string? Unavailable() { try { return Read() is > 0 ? null : "The adapter is disconnected."; } catch (NetworkInformationException) { return "The adapter has no IPv4 configuration."; } }
    public override SortedDictionary<string, string?> Capture() => new() { ["mtu"] = (Read() ?? throw new InvalidOperationException("The adapter is disconnected.")).ToString(CultureInfo.InvariantCulture) };
    public override string? Match(State s) => Options.Any(o => o.Key == s["mtu"]) ? s["mtu"] : null;
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s["mtu"]!);
    void Set(string mtu) => Cmd.Run("netsh.exe", 15000, "interface", "ipv4", "set", "subinterface", index.ToString(CultureInfo.InvariantCulture), "mtu=" + mtu, "store=persistent");
    protected override bool ValidValue(string t, string? v) => int.TryParse(v, out var i) && i is >= 576 and <= 9000;
}

/// <summary>An allowlisted optional feature through DISM.</summary>
public sealed class FeatureOperation(string feature) : StateOperation
{
    static readonly Lazy<Dictionary<string, int>> Initial = new(Load);
    static readonly Dictionary<string, int> Changed = [];
    static Dictionary<string, int> Load() => Hardware.HardwareDetector.Query("SELECT Name,InstallState FROM Win32_OptionalFeature", m => (N: (string)m["Name"], S: Convert.ToInt32(m["InstallState"])))
        .GroupBy(x => x.N).ToDictionary(g => g.Key, g => g.First().S);
    public override IReadOnlyList<string> Targets => [feature];
    public override string? Unavailable() => Initial.Value.TryGetValue(feature, out var s) && s is 1 or 2 ? null : "This feature is not part of this Windows edition.";
    public override SortedDictionary<string, string?> Capture()
    {
        int v; lock (Changed) v = Changed.GetValueOrDefault(feature, Initial.Value.GetValueOrDefault(feature));
        return new() { [feature] = v == 1 ? "on" : "off" };
    }
    /// <summary>WMI enumerates every feature (seconds), so only re-read after a change.</summary>
    public override SortedDictionary<string, string?> CaptureLike(State state) => Refresh();
    SortedDictionary<string, string?> Refresh()
    {
        var v = Load().GetValueOrDefault(feature);
        lock (Changed) Changed[feature] = v;
        return Capture();
    }
    public override string? Match(State s) => s[feature];
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s[feature]!);
    void Set(string v)
    {
        Cmd.Run("Dism.exe", 600000, "/Online", v == "on" ? "/Enable-Feature" : "/Disable-Feature", "/FeatureName:" + feature, "/NoRestart", "/English");
        Refresh();
    }
    /// <summary>The broker changes the feature in another process; the UI process calls this to drop its cached value.</summary>
    public void Invalidate() => Refresh();
    protected override bool ValidValue(string t, string? v) => v is "on" or "off";
}

/// <summary>Memory compression through the MMAgent cmdlets, which have no public native equivalent. Reading needs elevation.</summary>
public sealed class MemoryCompressionOperation : StateOperation
{
    public override IReadOnlyList<string> Targets => ["compression"];
    public override string? Unavailable() => Environment.IsPrivilegedProcess ? null : "Windows only lets administrators read this setting. Start APEX as administrator to manage it.";
    public override SortedDictionary<string, string?> Capture() => new() { ["compression"] = Cmd.PowerShell("(Get-MMAgent).MemoryCompression", 30000).Equals("True", StringComparison.OrdinalIgnoreCase) ? "on" : "off" };
    public override string? Match(State s) => s["compression"];
    public override void Apply(string key) { RequireOption(key); Set(key); }
    public override void Restore(State s) => Set(s["compression"]!);
    static void Set(string v) => Cmd.PowerShell(v == "on" ? "Enable-MMAgent -MemoryCompression" : "Disable-MMAgent -MemoryCompression", 30000);
    protected override bool ValidValue(string t, string? v) => v is "on" or "off";
}
