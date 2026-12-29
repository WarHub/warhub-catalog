using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

// What other projects read. The order is that of the fields in the JSON and of the columns in the database; what a record
// does not have is left out, a list too when it is empty, unless it is required. schema/*.json tells readers what each means.

public sealed record PublishedProduct
{
    public required string Id { get; init; }
    public required string Manufacturer { get; init; }
    public string? Ean { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public IReadOnlyList<string> AdditionalCodes { get; init; } = [];
    public required string Name { get; init; }
    /// <summary>By label, as are <see cref="Settings"/> and <see cref="Faction"/>.</summary>
    public IReadOnlyList<string> GameSystems { get; init; } = [];
    public IReadOnlyList<string> Settings { get; init; } = [];
    public string? Faction { get; init; }
    public string? Category { get; init; }
    public Role? Role { get; init; }
    public required Status Status { get; init; }
    public required string Availability { get; init; }
    public required int Quantity { get; init; }
    public string? ProductCode { get; init; }
    public string? Url { get; init; }
    public string? ImageUrl { get; init; }
    public EanConfidence? EanConfidence { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public IReadOnlyList<string> Supersedes { get; init; } = [];
    public string? SupersededBy { get; init; }
    public string? BundleOf { get; init; }
    public IReadOnlyList<string> PaintIds { get; init; } = [];
    public Witness? StatusBasis { get; init; }
    public DateOnly? ReleaseDate { get; init; }
    public DateOnly? FirstListed { get; init; }
    public DateOnly? LastListed { get; init; }
    public DateOnly? WithdrawnDate { get; init; }
    public DateOnly? PriceDate { get; init; }
    public string? ShortCode { get; init; }
    public string? Sku { get; init; }
    /// <summary>In the maker's words. That of a paint is another thing: its set.</summary>
    public string? Range { get; init; }
    public string? Language { get; init; }
    public string? VariantOf { get; init; }
    public int? Models { get; init; }
    public IReadOnlyList<Material> Materials { get; init; } = [];
    public string? Scale { get; init; }
}

public sealed record PublishedPaint
{
    public required string Id { get; init; }
    /// <summary>The brand's name, not its slug.</summary>
    public required string Brand { get; init; }
    public required string Category { get; init; }
    public required Role Role { get; init; }
    public MadeFor? MadeFor { get; init; }
    public required string Range { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<string> FormerNames { get; init; } = [];
    public IReadOnlyList<string> FormerIds { get; init; } = [];
    public string? Hex { get; init; }
    public HexBasis? HexBasis { get; init; }
    public PublishedGradient? Gradient { get; init; }
    public string? ColourFamily { get; init; }
    public string? ColourGroup { get; init; }
    public int? Tone { get; init; }
    public required string Type { get; init; }
    public string? Finish { get; init; }
    public IReadOnlyList<Effect> Effects { get; init; } = [];
    public Opacity? Opacity { get; init; }
    public IReadOnlyList<string> ShiftColours { get; init; } = [];
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Container { get; init; }
    public string? ProductCode { get; init; }
    public string? Ean { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public IReadOnlyList<string> CalculatedEans { get; init; } = [];
    public IReadOnlyList<Sku> Skus { get; init; } = [];
    public string? Url { get; init; }
    public string? ShopUrl { get; init; }
    public string? ImageUrl { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    public DateOnly? PriceDate { get; init; }
    public required Status Status { get; init; }
    public StatusBasis? StatusBasis { get; init; }
    public DateOnly? StatusDate { get; init; }
    public StatedBy? StatedBy { get; init; }
    public DateOnly? Introduced { get; init; }
    public required string Availability { get; init; }
    public bool? SoldSeparately { get; init; }
    public bool? Colourless { get; init; }
    public IReadOnlyList<string> Supersedes { get; init; } = [];
    public string? SupersededBy { get; init; }
    public string? Lineage { get; init; }
    public required IReadOnlyList<Equivalent> Equivalents { get; init; }
    public IReadOnlyList<string> ProductIds { get; init; } = [];
}

public sealed record PublishedGradient(Axis Axis, Shows Shows, IReadOnlyList<PublishedStop> Stops);

public sealed record PublishedStop(double Pos, string Hex);

/// <summary>A paint of another brand that looks like this one.</summary>
public sealed record Equivalent(string Id, double DeltaE, Tier Tier);

public sealed record PublishedBrand
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    /// <summary>1 is the brand that most people paint with.</summary>
    public required int Rank { get; init; }
    public string? Website { get; init; }
    public MadeFor? MadeFor { get; init; }
    public IReadOnlyList<Hobby> Hobbies { get; init; } = [];
    /// <summary><c>current</c> or <c>former</c>.</summary>
    public required string Status { get; init; }
    public DateOnly? RenamedOn { get; init; }
    public string? SucceededBy { get; init; }
    public IReadOnlyList<string> Predecessors { get; init; } = [];
}

/// <summary>One record that a barcode stands on. <paramref name="Catalog"/> is <c>product</c> or <c>paint</c>.</summary>
public sealed record Holder(string Catalog, string Id);

public sealed record PublishedSet
{
    public required string Name { get; init; }
    public required ContentsFrom ContentSkusFrom { get; init; }
    public required IReadOnlyList<PublishedMember> Members { get; init; }
    public IReadOnlyList<UnresolvedMember> Unresolved { get; init; } = [];
}

public sealed record PublishedMember(string PaintId, string Ref, int? Quantity, string? ResolvedBy, string? StatedName);
