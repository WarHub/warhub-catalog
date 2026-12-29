using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary><c>catalog/products/&lt;maker&gt;.yaml</c>, or <c>&lt;maker&gt;.&lt;code prefix&gt;.yaml</c> for a maker with too many products for one file.</summary>
public sealed record ProductFile
{
    public required string Manufacturer { get; init; }
    /// <summary>In the order of the ids.</summary>
    public required IReadOnlyList<Product> Products { get; init; }
}

public sealed record Product
{
    /// <summary><c>&lt;maker&gt;/&lt;the maker's code, or the slug of the name&gt;</c>.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? ProductCode { get; init; }
    /// <summary>The number a shop sells it under, where no source states the maker's code.</summary>
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public EanConfidence? EanConfidence { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public IReadOnlyList<string> AdditionalCodes { get; init; } = [];
    public IReadOnlyList<string> Supersedes { get; init; } = [];
    public string? SupersededBy { get; init; }
    public string? BundleOf { get; init; }
    public IReadOnlyList<string> GameSystems { get; init; } = [];
    public string? Faction { get; init; }
    /// <summary>Without a basis, a product has the settings of its games: <see cref="Taxonomy.SettingsOf(Product)"/>.</summary>
    public IReadOnlyList<string> Settings { get; init; } = [];
    public string? Category { get; init; }
    public Role? Role { get; init; }
    /// <summary>What the four fields above rest on.</summary>
    [JsonInclude]
    public ProductBasis Basis { get; private init; } = new();
    public string? Packaging { get; init; }
    public int? Quantity { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public required Status Status { get; init; }
    public string? Availability { get; init; }
    public required DateOnly FirstSeen { get; init; }
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    public string? Url { get; init; }
    public string? ImageUrl { get; init; }
    public IReadOnlyList<BoxItem> Contents { get; init; } = [];
    public ContentsFrom? ContentsFrom { get; init; }
    /// <summary>The keys of the rows it was made from, in the order of the alphabet.</summary>
    public required IReadOnlyList<string> Evidence { get; init; }

    [JsonIgnore]
    public Basis? GameSystemsBasis { get => Basis.GameSystems; init => Basis = Basis with { GameSystems = value }; }
    [JsonIgnore]
    public Basis? SettingsBasis { get => Basis.Settings; init => Basis = Basis with { Settings = value }; }
    [JsonIgnore]
    public Basis? CategoryBasis { get => Basis.Category; init => Basis = Basis with { Category = value }; }
    [JsonIgnore]
    public Basis? RoleBasis { get => Basis.Role; init => Basis = Basis with { Role = value }; }

    [JsonIgnore]
    public string Manufacturer => Id[..Id.IndexOf('/', StringComparison.Ordinal)];

    /// <summary>Every barcode it holds, the primary one first.</summary>
    [JsonIgnore]
    public IEnumerable<string> Barcodes => Ean is null ? AdditionalEans : AdditionalEans.Prepend(Ean);
}

public sealed record ProductBasis(Basis? GameSystems = null, Basis? Settings = null, Basis? Category = null, Basis? Role = null);

/// <summary>One thing in a box, in the words of the box's source.</summary>
public sealed record BoxItem : IJsonOnDeserialized
{
    public string? Code { get; init; }
    public string? Name { get; init; }
    public int? Quantity { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (string.IsNullOrEmpty(Code) && string.IsNullOrEmpty(Name)) throw new JsonException("an item needs a code or a name");
    }
}
