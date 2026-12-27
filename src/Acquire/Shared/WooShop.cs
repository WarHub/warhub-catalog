using System.Globalization;
using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>A shop made with WooCommerce, whose own interface lists every product.</summary>
public static class WooShop
{
    private const int PageSize = 100;

    /// <summary>The products of a list, each once.</summary>
    /// <param name="query">What narrows the list: <c>category=paints&amp;lang=en</c>.</param>
    /// <param name="shortPageEnds">Takes a page that is not full for the last one, and saves a request. Without it only an empty one is.</param>
    public static async Task<IReadOnlyList<WooProduct>> List(SiteClient site, CancellationToken stop, string? query = null, bool shortPageEnds = false)
    {
        var products = new List<WooProduct>();
        for (var page = 1; ; page++)
        {
            var found = await site.GetJson<IReadOnlyList<WooProduct>>($"/wp-json/wc/store/products?per_page={PageSize}&page={page}{(query is null ? "" : $"&{query}")}", stop);
            products.AddRange(found);
            if (found.Count < (shortPageEnds ? PageSize : 1)) return [.. products.DistinctBy(product => product.Id)];
        }
    }

    /// <summary>The page of a product. Some shops send us from it to itself with a mark of our country behind it, <c>?v=</c>, and answer only there.</summary>
    public static async Task<string> Page(SiteClient site, string address, CancellationToken stop)
    {
        try
        {
            return await site.GetText(address, stop);
        }
        catch (FetchException moved) when (moved.Location?.StartsWith($"{address}?", StringComparison.Ordinal) == true)
        {
            return await site.GetText(moved.Location, stop);
        }
    }
}

public sealed record WooProduct
{
    public required long Id { get; init; }
    /// <summary>With entities in it.</summary>
    public required string Name { get; init; }
    /// <summary>What kind of product the shop makes of it: <c>simple</c>, or that of a plugin.</summary>
    public string? Type { get; init; }
    public string? Permalink { get; init; }
    public string? Sku { get; init; }
    /// <summary>What the shop put into the field for a barcode.</summary>
    [JsonPropertyName("global_unique_id")]
    public string? Barcode { get; init; }
    [JsonPropertyName("short_description")]
    public string? ShortDescription { get; init; }
    public string? Description { get; init; }
    [JsonPropertyName("is_in_stock")]
    public bool? IsInStock { get; init; }
    public WooPrices? Prices { get; init; }
    public IReadOnlyList<WooImage> Images { get; init => field = value ?? []; } = [];
    public IReadOnlyList<WooCategory> Categories { get; init => field = value ?? []; } = [];
    public IReadOnlyList<WooVariation> Variations { get; init => field = value ?? []; } = [];
    public IReadOnlyList<WooAttribute> Attributes { get; init => field = value ?? []; } = [];

    /// <summary>What the shop says under a heading of its own, when that is one thing.</summary>
    public string? Said(string? heading) => heading is not null && Attributes.FirstOrDefault(attribute => attribute.Name == heading)?.Terms is [{ Name: { Length: > 0 } text }] ? text : null;

    public string? Picture => Images.Count > 0 ? Images[0].Src : null;

    public string? Availability => Row.Stock(IsInStock);

    public IReadOnlyList<string> CategorySlugs => [.. Categories.Select(category => category.Slug).OfType<string>().Where(slug => slug.Length > 0).Order(StringComparer.Ordinal)];
}

/// <summary>Whole numbers of the smallest coin.</summary>
public sealed record WooPrices
{
    public string? Price { get; init; }
    [JsonPropertyName("regular_price")]
    public string? RegularPrice { get; init; }
    [JsonPropertyName("currency_code")]
    public string? Currency { get; init; }
    [JsonPropertyName("currency_minor_unit")]
    public int? Decimals { get; init; }

    /// <summary>The price without the sale.</summary>
    public decimal? ListPrice =>
        long.TryParse(string.IsNullOrEmpty(RegularPrice) ? Price : RegularPrice, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var coins) ? coins / (decimal)Math.Pow(10, Decimals ?? 2) : null;
}

public sealed record WooImage(string? Src);

public sealed record WooCategory(string? Slug);

/// <summary>One line of the table below a product, such as its brand or its colours.</summary>
public sealed record WooAttribute(string? Name, IReadOnlyList<WooAttribute.Term>? Terms)
{
    public sealed record Term(string? Name);
}

/// <summary>One way to buy a product, such as a colour, and what is chosen then.</summary>
public sealed record WooVariation(long Id, IReadOnlyList<WooVariation.Choice>? Attributes)
{
    public sealed record Choice(string? Name, string? Value);
}
