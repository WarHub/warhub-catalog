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
    /// <summary>The maker's second, shorter number. Several products may have the same.</summary>
    public string? ShortCode { get; init; }
    /// <summary>The number a shop sells it under, where no source states the maker's code.</summary>
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public EanConfidence? EanConfidence { get; init; }
    public IReadOnlyList<string> AdditionalEans { get; init; } = [];
    public IReadOnlyList<string> AdditionalCodes { get; init; } = [];
    public IReadOnlyList<string> Supersedes { get; init; } = [];
    public string? SupersededBy { get; init; }
    public string? BundleOf { get; init; }
    /// <summary>The same product in English, or for the rest of the world. It has the same number but for the first digits, or the same name but for the language.</summary>
    public string? VariantOf { get; init; }
    /// <summary>Two letters, where one language is printed on or in it.</summary>
    public string? Language { get; init; }
    /// <summary>The maker's range it belongs to, in the maker's words.</summary>
    public string? Range { get; init; }
    public IReadOnlyList<string> GameSystems { get; init; } = [];
    public string? Faction { get; init; }
    /// <summary>Without a basis, a product has the settings of its games: <see cref="Taxonomy.SettingsOf(Product)"/>.</summary>
    public IReadOnlyList<string> Settings { get; init; } = [];
    public string? Category { get; init; }
    public Role? Role { get; init; }
    public string? Packaging { get; init; }
    public int? Quantity { get; init; }
    /// <summary>How many models are in it, as the maker states it.</summary>
    public int? Models { get; init; }
    /// <summary>What they are made of, as far as the maker states it.</summary>
    public IReadOnlyList<Material> Materials { get; init; } = [];
    /// <summary><c>28mm</c> or <c>1:72</c>, as the maker states it.</summary>
    public string? Scale { get; init; }
    public int? VolumeMl { get; init; }
    public int? WeightG { get; init; }
    public required Status Status { get; init; }
    public string? Availability { get; init; }
    /// <summary>What status, category, role, games and settings rest on.</summary>
    [JsonInclude]
    public ProductBasis Basis { get; private init; } = new();
    /// <summary>As the maker states it. A day in the future is one, too.</summary>
    public DateOnly? ReleaseDate { get; init; }
    /// <summary>Where the release date is not known: the first day on which someone is known to have listed it. It came out a few weeks later at most, or any time before.</summary>
    public DateOnly? FirstListed { get; init; }
    /// <summary>The last day on which someone is known to have sold it. Only of what nobody sells now.</summary>
    public DateOnly? LastListed { get; init; }
    /// <summary>As the maker states it.</summary>
    public DateOnly? WithdrawnDate { get; init; }
    /// <summary>What the maker asks for it, or asked last. A shop's price is none.</summary>
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    /// <summary>The first day on which the maker is known to have asked this price.</summary>
    public DateOnly? PriceDate { get; init; }
    public string? Url { get; init; }
    public string? ImageUrl { get; init; }
    public IReadOnlyList<BoxItem> Contents { get; init; } = [];
    public ContentsFrom? ContentsFrom { get; init; }
    /// <summary>The keys of the rows it was made from, in the order of the alphabet.</summary>
    public required IReadOnlyList<string> Evidence { get; init; }

    [JsonIgnore]
    public Witness? StatusBasis { get => Basis.Status; init => Basis = Basis with { Status = value }; }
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

public sealed record ProductBasis(Witness? Status = null, Basis? Category = null, Basis? Role = null, Basis? GameSystems = null, Basis? Settings = null);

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
