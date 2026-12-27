using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Apex.Core.Engine;
using Apex.Core.Native;
using Apex.Core.Tweaks;

namespace Apex.Core.Privileged;

static class PipePeer
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(nint pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(nint pipe, out uint pid);
    public static int Client(NamedPipeServerStream p) => GetNamedPipeClientProcessId(p.SafePipeHandle.DangerousGetHandle(), out var id) ? (int)id : throw new Win32Exception();
    public static int Server(NamedPipeClientStream p) => GetNamedPipeServerProcessId(p.SafePipeHandle.DangerousGetHandle(), out var id) ? (int)id : throw new Win32Exception();
}

/// <summary>
/// UI side of the elevated broker. The broker starts on first need (one UAC prompt per session) and exits
/// when the UI does. If APEX itself runs elevated, operations execute in-process instead.
/// </summary>
public sealed class BrokerClient : IOperationHost, IDisposable
{
    readonly SemaphoreSlim _start = new(1, 1), _write = new(1, 1);
    readonly Dictionary<int, TaskCompletionSource<Response>> _waiting = [];
    readonly Lazy<PrivilegedOperations> _inProcess = new(() => new PrivilegedOperations());
    NamedPipeServerStream? _pipe;
    StreamWriter? _writer;
    int _id;

    public bool Connected => Environment.IsPrivilegedProcess || _pipe?.IsConnected == true;
    public event Action? ConnectionChanged;

    public async Task<T?> Call<T>(string op, object? args = null, int timeoutSeconds = 90)
    {
        var a = JsonSerializer.SerializeToElement(args ?? new { }, PrivilegedOperations.Json);
        if (Environment.IsPrivilegedProcess)
        {
            var r = await Task.Run(() => _inProcess.Value.Execute(op, a));
            return r is null ? default : JsonSerializer.SerializeToElement(r).Deserialize<T>(PrivilegedOperations.Json);
        }
        await Connect();
        var tcs = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = Interlocked.Increment(ref _id);
        lock (_waiting) _waiting[id] = tcs;
        try
        {
            await _write.WaitAsync();
            try { await _writer!.WriteLineAsync(JsonSerializer.Serialize(new Request(id, op, a))); await _writer.FlushAsync(); }
            finally { _write.Release(); }
            var r = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));
            if (!r.Ok) throw new InvalidOperationException(r.Error);
            return r.Result is { ValueKind: not JsonValueKind.Null } e ? e.Deserialize<T>(PrivilegedOperations.Json) : default;
        }
        finally { lock (_waiting) _waiting.Remove(id); }
    }

    public Task Call(string op, object? args = null, int timeoutSeconds = 90) => Call<JsonElement?>(op, args, timeoutSeconds);

    async Task Connect()
    {
        await _start.WaitAsync();
        try
        {
            if (_pipe?.IsConnected == true) return;
            _pipe?.Dispose();
            var exe = Path.Combine(AppContext.BaseDirectory, "Apex.Broker.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("Apex.Broker.exe is missing from the APEX folder.");
            var name = "apex-" + Guid.NewGuid().ToString("N");
            var acl = new PipeSecurity();
            acl.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 65536, 65536, acl);
            Process? p;
            try { p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", Arguments = $"{name} {Environment.ProcessId}" }); }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { pipe.Dispose(); throw new OperationCanceledException("Administrator permission was declined, so nothing was changed."); }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await pipe.WaitForConnectionAsync(cts.Token); }
            catch (OperationCanceledException) { pipe.Dispose(); throw new TimeoutException("The APEX broker did not start."); }
            if (p is null || PipePeer.Client(pipe) != p.Id) { pipe.Dispose(); throw new UnauthorizedAccessException("An unexpected process answered instead of the APEX broker."); }
            _pipe = pipe;
            _writer = new(pipe, new UTF8Encoding(false), 65536, true);
            _ = Task.Run(() => ReadLoop(pipe));
        }
        finally { _start.Release(); }
        ConnectionChanged?.Invoke();
    }

    async Task ReadLoop(NamedPipeServerStream pipe)
    {
        try
        {
            using var r = new StreamReader(pipe, Encoding.UTF8, false, 65536, true);
            while (await r.ReadLineAsync() is { } line)
            {
                var m = JsonSerializer.Deserialize<Response>(line, PrivilegedOperations.Json)!;
                lock (_waiting) if (_waiting.TryGetValue(m.Id, out var t)) t.TrySetResult(m);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or ObjectDisposedException) { Log.Error("broker pipe", e); }
        lock (_waiting) foreach (var t in _waiting.Values) t.TrySetException(new IOException("The APEX broker closed."));
        ConnectionChanged?.Invoke();
    }

    public async Task<SortedDictionary<string, string?>> CaptureAsync(TweakDefinition d) => (await Call<SortedDictionary<string, string?>>("tweak.capture", new TweakArgs(d.Id, null, null)))!;
    public Task ApplyAsync(TweakDefinition d, string optionKey) => Changed(d, Call("tweak.apply", new TweakArgs(d.Id, optionKey, null), 660));
    public Task RestoreAsync(TweakDefinition d, IReadOnlyDictionary<string, string?> state) => Changed(d, Call("tweak.restore", new TweakArgs(d.Id, null, new(state.ToDictionary())), 660));
    static async Task Changed(TweakDefinition d, Task t) { await t; if (d.Operation is FeatureOperation f) await Task.Run(f.Invalidate); }

    public void Dispose() { _pipe?.Dispose(); if (_inProcess.IsValueCreated) _inProcess.Value.Dispose(); }
}

/// <summary>Broker side: connects back to the UI that launched it and serves requests until it goes away.</summary>
public static class BrokerServer
{
    public static async Task<int> Run(string[] args)
    {
        if (args.Length != 2 || !System.Text.RegularExpressions.Regex.IsMatch(args[0], "^apex-[0-9a-f]{32}$") || !int.TryParse(args[1], out var parent)) return 2;
        var ui = Path.Combine(AppContext.BaseDirectory, "Apex.exe");
        if (!string.Equals(Win32.ImagePath(parent), ui, StringComparison.OrdinalIgnoreCase)) { Log.Write("Broker refused: caller is not Apex.exe from this folder."); return 3; }
        using var pipe = new NamedPipeClientStream(".", args[0], PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        await pipe.ConnectAsync(10000);
        if (PipePeer.Server(pipe) != parent) return 4;

        using var ops = new PrivilegedOperations();
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 65536, true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 65536, true);
        using var gate = new SemaphoreSlim(1, 1);
        try
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line.Length > 1_000_000) break;
                var q = JsonSerializer.Deserialize<Request>(line, PrivilegedOperations.Json)!;
                // Requests run concurrently so a long frame capture does not block a GPU revert.
                _ = Task.Run(async () =>
                {
                    Response r;
                    try { var v = ops.Execute(q.Op, q.Args); r = new(q.Id, true, v is null ? null : JsonSerializer.SerializeToElement(v), null); }
                    catch (Exception e) { Log.Error("broker " + q.Op, e); r = new(q.Id, false, null, e.Message); }
                    await gate.WaitAsync();
                    try { await writer.WriteLineAsync(JsonSerializer.Serialize(r)); await writer.FlushAsync(); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                    finally { gate.Release(); }
                });
            }
        }
        catch (Exception e) when (e is IOException or JsonException) { Log.Error("broker loop", e); }
        return 0;
    }
}
