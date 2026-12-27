using Apex.Core.Hardware;

namespace Apex.Core.Engine;

public enum RiskLevel { Low, Medium, High }

/// <summary>How well a tweak is supported by primary sources.</summary>
public enum EvidenceQuality
{
    /// <summary>Vendor or Microsoft documentation describes the setting and its effect.</summary>
    Documented,
    /// <summary>Documented, but whether it helps depends on the workload: benchmark it.</summary>
    Situational,
    /// <summary>The setting is what the Windows Settings UI writes; the storage location itself is not documented.</summary>
    SettingsUi
}

public enum RestartNeed { None, AppRestart, SignOut, AdapterRestart, Reboot }

public enum BenchmarkKind { None, Cpu, Memory, Storage, Gpu, Latency, Bufferbloat, Frames, Background }

public static class Categories
{
    public const string Windows = "Windows", Power = "CPU & Power", Memory = "Memory", Network = "Network",
        Gaming = "Gaming", Storage = "Storage", Gpu = "GPU", Services = "Services", Tasks = "Scheduled tasks",
        Privacy = "Privacy", Ai = "Copilot & AI", Features = "Windows features";
}

/// <summary>One selectable state of a tweak. Tweaks never accept free-form values.</summary>
public sealed record TweakOption(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The only thing a tweak can do to the system. Targets are fixed by the definition, so a captured state
/// holds values only (never paths or commands) and can be validated before an elevated restore.
/// </summary>
public interface ITweakOperation
{
    IReadOnlyList<TweakOption> Options { get; }
    IReadOnlyList<string> Targets { get; }
    /// <summary>Null when the target exists on this system, otherwise a readable reason.</summary>
    string? Unavailable();
    SortedDictionary<string, string?> Capture();
    /// <summary>Re-reads the same place an earlier state came from (a power scheme may no longer be the active one).</summary>
    SortedDictionary<string, string?> CaptureLike(IReadOnlyDictionary<string, string?> state) => Capture();
    /// <summary>Key of the option the system currently matches, or null for a custom value.</summary>
    string? Match(IReadOnlyDictionary<string, string?> state);
    void Apply(string optionKey);
    /// <summary>Throws <see cref="InvalidDataException"/> when a state does not belong to this operation.</summary>
    void ValidateState(IReadOnlyDictionary<string, string?> state);
    void Restore(IReadOnlyDictionary<string, string?> state);
}

public sealed record TweakDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public required string Description { get; init; }
    public required string ExpectedImpact { get; init; }
    public required RiskLevel Risk { get; init; }
    public required EvidenceQuality Evidence { get; init; }
    public required string DocUrl { get; init; }
    public required ITweakOperation Operation { get; init; }
    public required string DefaultKey { get; init; }
    public required string RecommendedKey { get; init; }
    public string RecommendationNote { get; init; } = "";
    public int MinBuild { get; init; } = 19041;
    public int MaxBuild { get; init; } = int.MaxValue;
    public bool RequiresAdmin { get; init; } = true;
    public RestartNeed Restart { get; init; } = RestartNeed.None;
    public BenchmarkKind Benchmark { get; init; } = BenchmarkKind.None;
    public IReadOnlyList<string> Conflicts { get; init; } = [];
    public IReadOnlyList<string> Dependencies { get; init; } = [];
    /// <summary>Returns a reason when hardware does not qualify, null otherwise.</summary>
    public Func<HardwareInfo, string?>? Hardware { get; init; }
    public string HardwareText { get; init; } = "Any";
    /// <summary>The right value depends on the network or system, so APEX shows it but never suggests changing it unmeasured.</summary>
    public bool MeasureFirst { get; init; }
    /// <summary>A trade-off or a matter of taste: APEX offers it with a note, but never suggests changing it.</summary>
    public bool Optional { get; init; }
    /// <summary>True when the definition was generated for a device found on this PC.</summary>
    public bool Dynamic { get; init; }

    public string OsText => MaxBuild == int.MaxValue ? $"Windows build {MinBuild} or later" : $"Windows builds {MinBuild}-{MaxBuild}";

    static readonly (string On, string Off)[] SwitchPairs = [("on", "off"), ("1", "0"), ("allowed", "blocked"), ("user", "blocked"), ("user", "deny"), ("user", "required"), ("included", "excluded"), ("auto", "off")];
    /// <summary>The option keys behind an on/off switch, or null when the setting has more than two real states.</summary>
    public (string On, string Off)? Switch
    {
        get
        {
            // A service is on in any start mode except disabled; switching on returns it to how Windows ships it.
            if (Operation is Tweaks.ServiceOperation) return (DefaultKey == "disabled" ? "manual" : DefaultKey, "disabled");
            var keys = Operation.Options.Select(o => o.Key).ToArray();
            return keys.Length != 2 ? null : SwitchPairs.Where(p => keys.Contains(p.On) && keys.Contains(p.Off)).Select(p => ((string, string)?)p).FirstOrDefault();
        }
    }

    public string? Incompatibility(HardwareInfo hw)
    {
        if (hw.WindowsBuild < MinBuild || hw.WindowsBuild > MaxBuild) return $"Needs {OsText}; this PC runs {hw.WindowsBuild}.";
        return Hardware?.Invoke(hw) ?? Operation.Unavailable();
    }

    public string Label(string? key) => key is null ? "Custom" : Operation.Options.FirstOrDefault(o => o.Key == key)?.Label ?? key;
}

public sealed record TweakStatus(TweakDefinition Definition, string? CurrentKey, string CurrentText, string? Unavailable, bool HasRollback)
{
    public bool IsRecommended => CurrentKey == Definition.RecommendedKey;
    public bool IsAvailable => Unavailable is null;
}

public enum JournalState { Pending, Applied, RolledBack, Failed }

public sealed record JournalEntry(long Id, string TweakId, string Name, string OptionKey, string BeforeJson, string? AfterJson,
    JournalState State, bool Temporary, string Batch, DateTime CreatedUtc, string? Error);

public sealed record ApplyResult(string TweakId, string Name, bool Success, string Message, RestartNeed Restart = RestartNeed.None);
