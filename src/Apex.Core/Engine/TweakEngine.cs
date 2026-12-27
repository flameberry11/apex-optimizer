using System.Text.Json;
using Apex.Core.Hardware;

namespace Apex.Core.Engine;

/// <summary>Runs operations either in-process or in the elevated broker.</summary>
public interface IOperationHost
{
    Task<SortedDictionary<string, string?>> CaptureAsync(TweakDefinition d);
    Task ApplyAsync(TweakDefinition d, string optionKey);
    Task RestoreAsync(TweakDefinition d, IReadOnlyDictionary<string, string?> state);
}

public sealed class LocalHost : IOperationHost
{
    public Task<SortedDictionary<string, string?>> CaptureAsync(TweakDefinition d) => Task.Run(d.Operation.Capture);
    public Task ApplyAsync(TweakDefinition d, string optionKey) => Task.Run(() => d.Operation.Apply(optionKey));
    public Task RestoreAsync(TweakDefinition d, IReadOnlyDictionary<string, string?> state) => Task.Run(() =>
    {
        d.Operation.ValidateState(state);
        d.Operation.Restore(state);
    });
}

/// <summary>
/// Transactional engine: capture, journal, apply, verify, then commit or restore. The journal row is written
/// before the system is touched, so a crash at any point leaves enough information to undo the change.
/// </summary>
public sealed class TweakEngine(Store store, HardwareInfo hardware, IReadOnlyList<TweakDefinition> catalog, IOperationHost local, IOperationHost elevated)
{
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Dictionary<string, TweakDefinition> _byId = catalog.ToDictionary(d => d.Id);

    public IReadOnlyList<TweakDefinition> Catalog => catalog;
    public event Action? Changed;
    /// <summary>Called once before the first permanent change of a batch, e.g. to create a restore point.</summary>
    public Func<string, Task>? BeforeBatch { get; set; }

    public TweakDefinition? Find(string id) => _byId.GetValueOrDefault(id);
    IOperationHost Host(TweakDefinition d) => d.RequiresAdmin ? elevated : local;

    /// <summary>Reads without elevation when possible, so browsing never raises a UAC prompt.</summary>
    public TweakStatus Status(TweakDefinition d, HashSet<string>? open = null)
    {
        open ??= OpenIds();
        try
        {
            if (d.Incompatibility(hardware) is { } why) return new(d, null, "Not available", why, open.Contains(d.Id));
            var state = d.Operation.Capture();
            var key = d.Operation.Match(state);
            return new(d, key, key is null ? "Custom: " + Describe(state) : d.Label(key), null, open.Contains(d.Id));
        }
        catch (Exception e)
        {
            return new(d, null, "Could not read", e.Message, open.Contains(d.Id));
        }
    }

    static string Describe(IReadOnlyDictionary<string, string?> s) => s.Values.All(v => v is null) ? "not set, Windows decides" : string.Join(", ", s.Where(p => p.Key != "scheme").Select(p => p.Value ?? "not set").Distinct());

    public List<TweakStatus> StatusAll(Func<TweakDefinition, bool>? filter = null)
    {
        var open = OpenIds();
        return catalog.Where(filter ?? (_ => true)).AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(d => Status(d, open)).ToList();
    }

    HashSet<string> OpenIds() => store.Journal(openOnly: true).Select(j => j.TweakId).ToHashSet();

    public async Task<List<ApplyResult>> ApplyAsync(IEnumerable<(string Id, string Option)> changes, bool temporary = false, bool atomic = false)
    {
        var results = new List<ApplyResult>();
        var done = new List<string>();
        var batch = Guid.NewGuid().ToString("N");
        await _gate.WaitAsync();
        try
        {
            var list = changes.ToList();
            var planned = list.ToDictionary(c => c.Id, c => c.Option);
            var prepared = false;
            foreach (var (id, option) in list)
            {
                var r = Precheck(id, option, planned, out var d);
                if (r is null)
                {
                    var before = await Task.Run(() => d!.Operation.Capture());
                    if (d!.Operation.Match(before) == option) { results.Add(new(id, d.Name, true, "Already set; nothing changed.")); continue; }
                    if (!prepared && !temporary && BeforeBatch is not null) { prepared = true; await BeforeBatch(string.Join(", ", list.Select(l => l.Id))); }
                    r = await ApplyOne(d, option, before, temporary, batch);
                    if (r.Success) done.Add(id);
                }
                results.Add(r);
                if (!r.Success && atomic)
                {
                    foreach (var u in Enumerable.Reverse(done)) results.Add(await RollbackCore(u));
                    break;
                }
            }
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
        return results;
    }

    ApplyResult? Precheck(string id, string option, Dictionary<string, string> planned, out TweakDefinition? d)
    {
        d = Find(id);
        if (d is null) return new(id, id, false, "Unknown tweak.");
        if (d.Operation.Options.All(o => o.Key != option)) return new(id, d.Name, false, $"'{option}' is not a valid option.");
        if (d.Incompatibility(hardware) is { } why) return new(id, d.Name, false, why);
        if (option == d.DefaultKey) return null;
        foreach (var other in d.Conflicts.Select(Find).OfType<TweakDefinition>())
        {
            var key = planned.GetValueOrDefault(other.Id) ?? Status(other).CurrentKey;
            if (key is not null && key != other.DefaultKey) return new(id, d.Name, false, $"Conflicts with '{other.Name}'. Set that back to its default first.");
        }
        foreach (var dep in d.Dependencies.Select(Find).OfType<TweakDefinition>())
        {
            var key = planned.GetValueOrDefault(dep.Id) ?? Status(dep).CurrentKey;
            if (key != dep.RecommendedKey) return new(id, d.Name, false, $"Needs '{dep.Name}' set to '{dep.Label(dep.RecommendedKey)}' first.");
        }
        return null;
    }

    async Task<ApplyResult> ApplyOne(TweakDefinition d, string option, SortedDictionary<string, string?> before, bool temporary, string batch)
    {
        var id = store.JournalBegin(d.Id, d.Name, option, JsonSerializer.Serialize(before), temporary, batch);
        try
        {
            await Host(d).ApplyAsync(d, option);
            var after = await Verify(d, s => d.Operation.Match(s) == option);
            if (after is null) throw new InvalidOperationException("Windows did not keep the new value.");
            store.JournalSet(id, JournalState.Applied, JsonSerializer.Serialize(after));
            Log.Write($"Applied {d.Id}={option}");
            return new(d.Id, d.Name, true, $"Set to {d.Label(option)}.", d.Restart);
        }
        catch (Exception e)
        {
            Log.Error("apply " + d.Id, e);
            try
            {
                var now = await Task.Run(() => d.Operation.CaptureLike(before));
                if (!Same(now, before)) await Host(d).RestoreAsync(d, before);
                store.JournalSet(id, JournalState.Failed, error: e.Message);
                return new(d.Id, d.Name, false, $"{e.Message} The original value is in place.");
            }
            catch (Exception undo)
            {
                // Entry stays Pending so recovery offers it again.
                Log.Error("undo " + d.Id, undo);
                return new(d.Id, d.Name, false, $"{e.Message} Undo also failed ({undo.Message}); use Backup & Recovery.");
            }
        }
    }

    /// <summary>Some providers (WMI, adapters) publish a change with a delay, so allow it to settle.</summary>
    static async Task<SortedDictionary<string, string?>?> Verify(TweakDefinition d, Func<SortedDictionary<string, string?>, bool> ok, IReadOnlyDictionary<string, string?>? like = null)
    {
        for (var i = 0; i < 8; i++)
        {
            try
            {
                var s = await Task.Run(() => like is null ? d.Operation.Capture() : d.Operation.CaptureLike(like));
                if (ok(s)) return s;
            }
            catch (Exception e) when (i < 7) { Log.Error("verify " + d.Id, e); }
            await Task.Delay(100 * (i + 1));
        }
        return null;
    }

    static bool Same(IReadOnlyDictionary<string, string?> a, IReadOnlyDictionary<string, string?> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    public async Task<ApplyResult> RollbackAsync(string id)
    {
        await _gate.WaitAsync();
        try { return await RollbackCore(id); }
        finally { _gate.Release(); Changed?.Invoke(); }
    }

    /// <summary>Restores the state captured by the oldest open entry: the value before APEX first touched it.</summary>
    async Task<ApplyResult> RollbackCore(string id, bool temporaryOnly = false)
    {
        var open = store.Journal(openOnly: true).Where(j => j.TweakId == id && (!temporaryOnly || j.Temporary)).OrderBy(j => j.Id).ToList();
        if (open.Count == 0) return new(id, id, false, "Nothing to roll back.");
        var name = open[0].Name;
        var d = Find(id);
        if (d is null) return new(id, name, false, "The device or setting is no longer present, so it cannot be restored now.");
        try
        {
            var before = JsonSerializer.Deserialize<SortedDictionary<string, string?>>(open[0].BeforeJson)!;
            if (!Same(await Task.Run(() => d.Operation.CaptureLike(before)), before))
            {
                await Host(d).RestoreAsync(d, before);
                if (await Verify(d, s => Same(s, before), before) is null) throw new InvalidOperationException("The original value did not read back.");
            }
            if (temporaryOnly) foreach (var j in open) store.JournalSet(j.Id, JournalState.RolledBack);
            else store.JournalClose(id);
            Log.Write($"Rolled back {id}");
            return new(id, d.Name, true, "Original value restored.", d.Restart);
        }
        catch (Exception e)
        {
            Log.Error("rollback " + id, e);
            return new(id, name, false, "Rollback failed: " + e.Message);
        }
    }

    public Task<List<ApplyResult>> RollbackAllAsync() => RollbackMany(_ => true, false);
    /// <summary>Undoes gaming-session changes, including those orphaned by a crash.</summary>
    public Task<List<ApplyResult>> RollbackTemporaryAsync() => RollbackMany(j => j.Temporary, true);

    async Task<List<ApplyResult>> RollbackMany(Func<JournalEntry, bool> filter, bool temporaryOnly)
    {
        var results = new List<ApplyResult>();
        await _gate.WaitAsync();
        try
        {
            foreach (var id in store.Journal(openOnly: true).Where(filter).Select(j => j.TweakId).Distinct().ToList())
                results.Add(await RollbackCore(id, temporaryOnly));
        }
        finally { _gate.Release(); }
        if (results.Count > 0) Changed?.Invoke();
        return results;
    }

    /// <summary>Entries whose apply never completed: the process or machine died mid-change.</summary>
    public List<JournalEntry> Interrupted() => store.Journal(openOnly: true).Where(j => j.State == JournalState.Pending).ToList();
}
