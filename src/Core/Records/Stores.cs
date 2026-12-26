using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary><c>paints/store-sources.yaml</c>, under the brand's slug: shops that state its barcodes.</summary>
public sealed record BrandStores(IReadOnlyList<Store> Stores);

public enum StorePlatform { Shopify, Pages }

public sealed record Store : IJsonOnDeserialized
{
    public required string Id { get; init; }
    public required StorePlatform Platform { get; init; }
    public required string BaseUrl { get; init; }
    public required decimal Rps { get; init; }

    // Shopify
    public IReadOnlyList<string> Collections { get; init; } = [];
    public IReadOnlyList<string> Vendors { get; init; } = [];
    public IReadOnlyList<string> IncludeTypes { get; init; } = [];
    public string? TitleMatches { get; init; }

    // Pages
    public IReadOnlyList<string> Listings { get; init; } = [];
    /// <summary>What a listing's address ends with from the second page on; <c>{n}</c> is the number.</summary>
    public string? NextPage { get; init; }
    /// <summary>Group 1 is the address of a product.</summary>
    public string? ProductLink { get; init; }
    public string? UrlMatches { get; init; }

    [JsonIgnore]
    public Politeness Politeness => new() { Rps = Rps, TimeoutSeconds = 60 };

    void IJsonOnDeserialized.OnDeserialized()
    {
        foreach (var pattern in (string?[])[TitleMatches, ProductLink, UrlMatches]) DataPattern.Check(pattern);
    }
}

/// <summary><c>paints/stores/&lt;slug&gt;.yaml</c>, under the brand's slug: barcodes that shops state for a brand whose maker states none.</summary>
public sealed record StoreFile
{
    public required IReadOnlyDictionary<string, StoreSnapshot> Stores { get; init; }
    public required IReadOnlyList<StoreItem> Items { get; init; }
}

/// <summary>
/// The last reading of a shop: how many products it had, how many of them have a code and a barcode, and how many of these
/// no shop before it had stated.
/// </summary>
public sealed record StoreSnapshot(string BaseUrl, DateOnly Snapshot, int Scanned, int WithBarcode, int Contributed);

public sealed record StoreItem(string Sku, string Ean, string Name, string Url, string Store);
