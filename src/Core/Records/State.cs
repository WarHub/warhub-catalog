namespace WarHub.Catalog.Core;

/// <summary><c>state/source-health.yaml</c>: how the last reading of each source ended.</summary>
public sealed record HealthFile(int SchemaVersion, IReadOnlyDictionary<string, SourceHealth> Sources);

public sealed record SourceHealth
{
    public required ReadStatus Status { get; init; }
    public required DateOnly LastRun { get; init; }
    /// <summary>The day of its newest row. Null: it was never read.</summary>
    public DateOnly? LastRead { get; init; }
    /// <summary>Only when it failed.</summary>
    public string? Detail { get; init; }
    public int? Observations { get; init; }
    public bool? FullSweep { get; init; }
    public int? MarkedMissed { get; init; }
    /// <summary>What the reader counted, and how many seconds a site asks us to wait, which need not be whole.</summary>
    public IReadOnlyDictionary<string, double>? Stats { get; init; }
    /// <summary>One line a day, the newest first.</summary>
    public required IReadOnlyList<HealthDay> History { get; init; }
}

public sealed record HealthDay(DateOnly Date, ReadStatus Status, int? Observations = null);

/// <summary><c>state/paint-liveness.yaml</c>: how long each paint has been missing from the upstream list.</summary>
public sealed record LivenessFile
{
    public required int SchemaVersion { get; init; }
    /// <summary>By brand.</summary>
    public required IReadOnlyDictionary<string, BrandLiveness> Sources { get; init; }
    /// <summary>By brand and paint, those that the last run did not find.</summary>
    public required IReadOnlyDictionary<string, PaintLiveness> Records { get; init; }
}

public sealed record BrandLiveness(DateOnly LastRun, DateOnly LastGoodRun, bool LastRunSucceeded, int ProductCount);

public sealed record PaintLiveness(DateOnly LastSeen, int MissStreak);
