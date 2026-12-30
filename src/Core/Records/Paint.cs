using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary><c>paints/brands/&lt;slug&gt;.yaml</c>.</summary>
public sealed record BrandFile
{
    public required string Brand { get; init; }
    public required string BrandSlug { get; init; }
    /// <summary><c>former</c> for a brand that goes on under another name.</summary>
    public string? Status { get; init; }
    public DateOnly? RenamedOn { get; init; }
    public string? SucceededBy { get; init; }
    public required string Source { get; init; }
    public required string License { get; init; }
    /// <summary>Ids once published that name no paint any more. They are never given to another.</summary>
    public IReadOnlyList<string> RetiredIds { get; init; } = [];
    public required IReadOnlyList<Paint> Paints { get; init; }
}

public sealed record Paint
{
    public required string Name { get; init; }
    public required string Id { get; init; }
    public required Status Status { get; init; }
    public StatusBasis? StatusBasis { get; init; }
    public DateOnly? StatusDate { get; init; }
    /// <summary>Left out where the maker, or the list that the brand is built from, names the paint.</summary>
    public StatedBy? StatedBy { get; init; }
    /// <summary>Only ever false: the paint comes in a set and not alone.</summary>
    public bool? SoldSeparately { get; init; }
    /// <summary>Only ever true. It tells a medium or varnish from a paint whose colour nobody knows yet.</summary>
    public bool? Colourless { get; init; }
    public required Role Role { get; init; }
    /// <summary>Left out for models and miniatures.</summary>
    public MadeFor? MadeFor { get; init; }
    public required DateOnly FirstSeen { get; init; }
    public DateOnly? Introduced { get; init; }
    /// <summary>One release of a paint of Games Workshop, which sells several under one name and set.</summary>
    public string? ReleaseKey { get; init; }
    public string? Lineage { get; init; }
    public IReadOnlyList<string> FormerNames { get; init; } = [];
    public IReadOnlyList<string> FormerIds { get; init; } = [];
    public string? ProductCode { get; init; }
    public string? Ean { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public IReadOnlyList<Sku> Skus { get; init; } = [];
    /// <summary>The maker's page of the paint, or of its range where the maker has none for each paint. A shop's page is found by the barcode when the catalog is published.</summary>
    public string? Url { get; init; }
    public string? ImageUrl { get; init; }
    /// <summary>What the maker asks for it, or asked last. A shop's price is none.</summary>
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    /// <summary>The first day on which the maker is known to have asked this price.</summary>
    public DateOnly? PriceDate { get; init; }
    public IReadOnlyList<string> Supersedes { get; init; } = [];
    public string? SupersededBy { get; init; }
    public required PaintDetails Details { get; init; }

    /// <summary>Every barcode it holds, the primary one first.</summary>
    [JsonIgnore]
    public IEnumerable<string> Barcodes => Ean is null ? AdditionalEans : AdditionalEans.Prepend(Ean);
}

public sealed record PaintDetails
{
    public required string Set { get; init; }
    /// <summary><c>#RRGGBB</c>, or empty when nobody knows the colour or there is none.</summary>
    public required string Hex { get; init; }
    public HexBasis? HexBasis { get; init; }
    /// <summary>The colour is missing, or neither the maker nor the list shows it. A colour of the maker takes its place.</summary>
    [JsonIgnore]
    public bool WantsColour => Hex.Length == 0 || HexBasis is Core.HexBasis.Standard or Core.HexBasis.Shop or Core.HexBasis.Community or Core.HexBasis.Estimate;
    public Gradient? Gradient { get; init; }
    public string? ColourFamily { get; init; }
    public string? ColourGroup { get; init; }
    public int? Tone { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public Container? Container { get; init; }
    public required string Type { get; init; }
    public string? Finish { get; init; }
    /// <summary>In the order of the enum.</summary>
    public IReadOnlyList<Effect> Effects { get; init; } = [];
    /// <summary>What the maker states, or what follows from the type. Left out where neither says it.</summary>
    public Opacity? Opacity { get; init; }
    /// <summary>The hues of a paint that shifts, in the maker's words.</summary>
    public IReadOnlyList<string> ShiftColours { get; init; } = [];
}

/// <summary>A colour that runs from one shade to another, as a chip or tile shows it.</summary>
public sealed record Gradient(Axis Axis, Shows Shows, IReadOnlyList<GradientStop> Stops)
{
    private const double Near = 10; // CIEDE2000, up to which one paint may still stand in for another

    /// <summary>Whether a colour is one that it runs through, or nearly.</summary>
    public bool Holds(string hex) => hex.Length > 0 && Stops.Any(stop => Colour.DeltaE2000(Colour.ToLab(stop.Hex), Colour.ToLab(hex)) <= Near);
}

/// <summary><paramref name="Pos"/> is the share of the way, from 0 to 1.</summary>
public sealed record GradientStop(decimal Pos, string Hex);

/// <summary>One article number under which a paint is or was sold.</summary>
public sealed record Sku
{
    public required string Code { get; init; }
    public string? Ean { get; init; }
    public string? Region { get; init; }
    public DateOnly? Introduced { get; init; }
    public DateOnly? Withdrawn { get; init; }
    /// <summary>In rosters only: the maker's present lists have it.</summary>
    public bool? Listed { get; init; }
}
