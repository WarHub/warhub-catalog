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
    /// <summary>Its group <c>sku</c>, if it has one, is the article number: the shop's own is then the barcode.</summary>
    public string? TitleMatches { get; init; }

    // Pages
    /// <summary>Sitemaps, packed or not, or lists of sitemaps.</summary>
    public IReadOnlyList<string> Sitemaps { get; init; } = [];
    public IReadOnlyList<string> Listings { get; init; } = [];
    /// <summary>What a listing's address ends with from the second page on; <c>{n}</c> is the number.</summary>
    public string? NextPage { get; init; }
    /// <summary>Group 1 is the address of a product.</summary>
    public string? ProductLink { get; init; }
    public string? UrlMatches { get; init; }
    /// <summary>
    /// What the address of a product says of it, in the groups <c>sku</c>, <c>ean</c> and <c>name</c>. An address that does not
    /// fit is no product of the brand. The number comes before that of the page, and with a barcode no page is asked for.
    /// </summary>
    public string? InAddress { get; init; }
    /// <summary>Each product that a page states, with the same groups, where a page sells several or states none for search engines.</summary>
    public string? OnPage { get; init; }
    /// <summary>Group 1 is the size of a product, in millilitres. For a maker that sells one number in several sizes.</summary>
    public string? SizeOnPage { get; init; }

    [JsonIgnore]
    public Politeness Politeness => new() { Rps = Rps, TimeoutSeconds = 60 };

    void IJsonOnDeserialized.OnDeserialized()
    {
        foreach (var pattern in (string?[])[TitleMatches, ProductLink, UrlMatches, InAddress, OnPage, SizeOnPage]) DataPattern.Check(pattern);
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

/// <param name="VolumeMl">Null where the shop's entry does not say how to read it, or the page states none.</param>
public sealed record StoreItem(string Sku, string Ean, string Name, string Url, string Store, int? VolumeMl = null);

/// <summary>
/// One place in <c>paints/confirmed-barcodes.yaml</c> where a person or a script read barcodes that we had made of the maker's
/// numbers, each beside the number or the name of its paint.
/// </summary>
public sealed record BarcodePage
{
    public required string Title { get; init; }
    public required string Url { get; init; }
    public required DateOnly Read { get; init; }
    public required IReadOnlyList<string> Barcodes { get; init; }
}
