namespace WarHub.Catalog.Core;

/// <summary><c>paints/equivalences.yaml</c>: for each paint, those of other brands that look like it.</summary>
public sealed record EquivalencesFile
{
    public required Thresholds Thresholds { get; init; }
    public required int TotalEntries { get; init; }
    public required IReadOnlyList<Equivalence> Equivalences { get; init; }
}

/// <summary>The distance up to which two colours count as close, and up to which one is a substitute.</summary>
public sealed record Thresholds(double Close, double Substitute);

public sealed record Equivalence(PaintRef Source, IReadOnlyList<ColourMatch> Matches);

/// <summary><paramref name="DeltaE"/> is the distance by CIEDE2000.</summary>
public sealed record ColourMatch(PaintRef Paint, double DeltaE, Tier Tier);

public sealed record PaintRef
{
    public required string Brand { get; init; }
    public required string BrandSlug { get; init; }
    public required string Name { get; init; }
    public string? ProductCode { get; init; }
    public required string Set { get; init; }
    public required string Hex { get; init; }
}

/// <summary><c>paints/manifest.yaml</c>: the brands there are.</summary>
public sealed record PaintManifest(string ToolVersion, string SourceRepo, IReadOnlyList<ManifestBrand> Brands);

public sealed record ManifestBrand(string Name, string Slug, bool HasProductCodes);
