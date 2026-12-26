namespace WarHub.Catalog.Core;

/// <summary><c>review/categorize.yaml</c>: how well the products are described, and what people can do about it.</summary>
public sealed record CategorizeReport
{
    public required CategorizeSummary Summary { get; init; }
    public required IReadOnlyList<Disagreement> Conflicts { get; init; }
    /// <summary>Clauses that decide nothing: they never fit, or an earlier one always answers first.</summary>
    public required IReadOnlyList<string> DeadClauses { get; init; }
    /// <summary>By source, what it says of products without a category: what a new clause would have to name.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<UnusedWord>> Unmapped { get; init; }
}

/// <summary>How many products there are, and by basis what their values rest on. A product without a basis counts as <c>none</c>.</summary>
public sealed record CategorizeSummary
{
    public required int Products { get; init; }
    /// <summary>How many have no category.</summary>
    public required int Undecided { get; init; }
    public required IReadOnlyDictionary<string, int> ByBasis { get; init; }
    /// <summary>How many have their category from the tables, a paint's barcode or their name.</summary>
    public required int DecidedThisRun { get; init; }
    public required IReadOnlyDictionary<string, int> GameSystemsByBasis { get; init; }
    public required IReadOnlyDictionary<string, int> SettingsByBasis { get; init; }
    public required IReadOnlyDictionary<string, int> RolesByBasis { get; init; }
}

/// <summary>Two who say different things of a product, for a person to decide.</summary>
public sealed record Disagreement(string Entity, string Type, string Detail);

/// <summary><paramref name="Value"/> is <c>&lt;hint&gt;=&lt;text&gt;</c>.</summary>
public sealed record UnusedWord(string Value, int WouldDecide);
