using System.Globalization;
using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>A shop made with Shopify: lists of 250 products a page, and for each product a page of its own.</summary>
public static class ShopifyShop
{
    private const int LastPage = 100; // Shopify gives nobody more than 25,000 products

    /// <summary>
    /// Every product of <c>/products.json</c>, or of one collection's list. <c>Whole</c> is false when Shopify ended the list
    /// before the shop did, so that a product may be on sale and not in it.
    /// </summary>
    public static async Task<(IReadOnlyList<ShopifyProduct> Products, bool Whole)> List(SiteClient site, string path, CancellationToken stop)
    {
        var products = new List<ShopifyProduct>();
        var whole = false;
        for (var page = 1; page <= LastPage && !whole; page++)
            try
            {
                var found = (await site.GetJson<ListPage>($"{path}?limit=250&page={page}", stop)).Products ?? [];
                products.AddRange(found);
                whole = found.Count == 0;
            }
            catch (FetchException error) when (error.Status == 400) // what it answers past the last page it gives
            {
                break;
            }
        return ([.. products.DistinctBy(product => product.Handle, StringComparer.Ordinal)], whole);
    }

    /// <summary>The product's own page as data. Only there is a barcode stated.</summary>
    /// <param name="prefix">What stands before every path of the shop, such as <c>/en</c>.</param>
    public static Task<ShopifyPage> Page(SiteClient site, string handle, CancellationToken stop, string prefix = "") =>
        site.GetJson<ShopifyPage>($"{prefix}/products/{handle}.js", stop);

    private sealed record ListPage(IReadOnlyList<ShopifyProduct>? Products);
}

/// <summary>A product as a list has it.</summary>
public sealed record ShopifyProduct
{
    private const string OneVariant = "?variant=";

    /// <summary>The shop's own id, and the end of the address. An article of its own adds the number of its variant.</summary>
    public required string Handle { get; init; }
    public required string Title { get; init; }
    public string? Vendor { get; init; }
    [JsonPropertyName("product_type")]
    public string? ProductType { get; init; }
    public IReadOnlyList<string> Tags { get; init => field = value ?? []; } = [];
    [JsonPropertyName("body_html")]
    public string? Description { get; init; }
    /// <summary>When the shop last changed anything of it.</summary>
    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; init => field = value ?? ""; } = "";
    /// <summary>When the shop put it on its pages, or put it back there. The day of its creation may be that of a draft.</summary>
    [JsonPropertyName("published_at")]
    public string? PublishedAt { get; init; }
    public IReadOnlyList<ShopifyVariant> Variants { get; init => field = value ?? []; } = [];
    public IReadOnlyList<ShopifyImage> Images { get; init => field = value ?? []; } = [];

    /// <summary>The variant whose code and price stand for the product.</summary>
    public ShopifyVariant? First => Variants.Count > 0 ? Variants[0] : null;

    public string? Sku => string.IsNullOrEmpty(First?.Sku) ? null : First.Sku;

    /// <summary>In the shop's own time zone.</summary>
    public string? ListedOn => PublishedAt is { Length: > 10 } ? PublishedAt[..10] : null;

    public string? Picture => Images.Count > 0 ? Images[0].Src : null;

    /// <summary>In stock when one of the variants is: true is more than false, and false more than nothing said.</summary>
    public string? Availability => Row.Stock(Variants.Max(variant => variant.Available));

    /// <summary>The product as its variants when their codes say that they are different articles, else as it is.</summary>
    public IEnumerable<ShopifyProduct> Articles()
    {
        var coded = Variants.Where(variant => !string.IsNullOrEmpty(variant.Sku)).ToList();
        return coded.DistinctBy(variant => variant.Sku, StringComparer.Ordinal).Count() < 2 ? [this] : coded.Select(Article);
    }

    /// <summary>The product as its variants, for one that is known to be sold in colours: some shops number only a part of them.</summary>
    public IEnumerable<ShopifyProduct> Colours() => Variants.Count < 2 ? [this] : Variants.Select(Article);

    private ShopifyProduct Article(ShopifyVariant variant) => this with
    {
        Handle = $"{Handle}{OneVariant}{variant.Id}",
        Title = $"{Title}: {variant.Title}",
        Variants = [variant],
        Images = variant.FeaturedImage is { } picture ? [picture] : Images,
    };

    /// <summary>The page this is read from, and which of its variants is meant, if not any.</summary>
    public (string Page, string? Variant) Place => Handle.Split(OneVariant) is [var page, var variant] ? (page, variant) : (Handle, null);
}

public sealed record ShopifyVariant
{
    public string? Id { get; init; }
    public string? Title { get; init; }
    public string? Sku { get; init; }
    public string? Price { get; init; }
    [JsonPropertyName("compare_at_price")]
    public string? CompareAtPrice { get; init; }
    public bool? Available { get; init; }
    public decimal? Grams { get; init; }
    [JsonPropertyName("featured_image")]
    public ShopifyImage? FeaturedImage { get; init; }

    /// <summary>The price without the sale, which the shop then states beside it. A lower one there is the shop's mistake.</summary>
    public decimal? ListPrice => string.IsNullOrEmpty(Price) ? null : new[] { Amount(Price), Amount(CompareAtPrice) }.Max();

    private static decimal? Amount(string? text) => decimal.TryParse(text, NumberStyles.Number & ~NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var amount) ? amount : null;
}

public sealed record ShopifyImage(string? Src);

/// <summary>A product's own page.</summary>
public sealed record ShopifyPage(string? Title, IReadOnlyList<ShopifyPage.Variant>? Variants)
{
    /// <summary>The barcode of one variant, or of the first that has one.</summary>
    public string? Barcode(string? variant) =>
        (Variants ?? []).Where(one => variant is null || one.Id == variant).Select(one => Core.Barcode.Digits(one.Barcode)).FirstOrDefault(digits => digits is not null);

    public sealed record Variant(string? Id, string? Sku, string? Barcode);
}
