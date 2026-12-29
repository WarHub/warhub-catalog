namespace WarHub.Catalog.Core;

/// <summary>A paint, and one of another brand that looks like it. Both are ids.</summary>
/// <param name="DeltaE">The distance of the two colours by CIEDE2000.</param>
public sealed record Equivalence(string Paint, string Other, double DeltaE, Tier Tier);
