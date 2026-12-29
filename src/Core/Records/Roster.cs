namespace WarHub.Catalog.Core;

/// <summary><c>paints/rosters/&lt;slug&gt;.yaml</c>: every release of a brand of Games Workshop that its own files and shop attest.</summary>
public sealed record RosterFile
{
    public required string Brand { get; init; }
    public required string BrandSlug { get; init; }
    public required IReadOnlyList<Release> Releases { get; init; }
}

public sealed record Release
{
    public required string ReleaseKey { get; init; }
    /// <summary>What the releases of one paint share.</summary>
    public required string Lineage { get; init; }
    public required string Name { get; init; }
    public required NameSource NameSource { get; init; }
    public IReadOnlyList<string> FormerNames { get; init; } = [];
    public required string Set { get; init; }
    public int? VolumeMl { get; init; }
    public required Status Status { get; init; }
    public required StatusBasis StatusBasis { get; init; }
    public DateOnly? StatusDate { get; init; }
    public DateOnly? Introduced { get; init; }
    public string? ProductCode { get; init; }
    public string? Ean { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    /// <summary>The barcodes that only shops state.</summary>
    public IReadOnlyList<ShopBarcode> ShopBarcodes { get; init; } = [];
    public required IReadOnlyList<Sku> Skus { get; init; }
    public string? ColourFamily { get; init; }
    public bool? Colourless { get; init; }
    public string? ColourGroup { get; init; }
    public int? Tone { get; init; }
    /// <summary>Its page in the maker's present shop.</summary>
    public string? Url { get; init; }
    public string? ImageUrl { get; init; }
    /// <summary>What the maker's shop asks for it, or asked on the last page of it that an archive kept.</summary>
    public decimal? PriceGbp { get; init; }
    public DateOnly? PriceDate { get; init; }
    public IReadOnlyList<ReleaseLink> Supersedes { get; init; } = [];
    public ReleaseLink? SupersededBy { get; init; }
}

public sealed record ShopBarcode(string Ean, IReadOnlyList<string> StatedBy);

/// <summary>A release of the same paint, in the same brand or in the one that took its place.</summary>
public sealed record ReleaseLink(string BrandSlug, string ReleaseKey, Succession Reason);
