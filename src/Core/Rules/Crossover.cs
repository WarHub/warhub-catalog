namespace WarHub.Catalog.Core;

/// <summary>What a row of a paint source is in the product catalog.</summary>
public sealed record Placement(string Category, Role? Role);

/// <summary>Which rows of a paint source are products, such as boxed sets and brushes, and not paints.</summary>
public static class Crossover
{
    /// <summary>Null: the row is a paint, or its source has none that are products.</summary>
    public static Placement? Of(Source source, string name, string? code, Hints hints)
    {
        if (source.CrossoverToProducts is not { } rule || rule.NoneOf.Any(clause => clause.Matches(name, code, hints))) return null;
        return rule.AnyOf.FirstOrDefault(clause => clause.Matches(name, code, hints)) is { } first
            ? new(first.Category ?? rule.Category, first.Role)
            : null;
    }
}
