using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Shops made with Lightspeed eCom, whose listing as data has all that a product's page has, the barcode too.</summary>
public static partial class Lightspeed
{
    /// <param name="Listing">The path of the listing of everything. The articles' pages lie beside it.</param>
    public sealed record Options(string Listing);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var listing = run.Scope<Options>().Listing;
        var pages = new List<LightspeedPage>();
        for (int number = 1, last = 1; number <= last; number++)
        {
            // By title: the usual order is by what sells, which changes between two pages, and then an article is shown twice and another never.
            pages.Add(await run.Site.GetJson<LightspeedPage>($"{listing}{(number == 1 ? "" : $"page{number}.html")}?format=json&limit=100&sort=asc", stop));
            last = pages[^1].Collection.Pages;
        }

        var taxonomy = run.Data.Taxonomy;
        var articles = pages.SelectMany(page => page.Collection.Articles).DistinctBy(article => article.Id, StringComparer.Ordinal).ToList();
        var ours = articles.Select(article => (Article: article, Maker: taxonomy.MakerOfVendor(article.Vendor))).Where(entry => entry.Maker is not null).ToList();
        // The articles lie beside the listing: "/en/collection/" gives "/en/".
        var folder = run.Source.BaseUrl + listing[..(listing.TrimEnd('/').LastIndexOf("/", StringComparison.Ordinal) + 1)];
        return new([.. ours.Select(entry => ToRow(entry.Article, entry.Maker!, pages[^1].Shop, folder, taxonomy.Codes))], Full: articles.Count >= pages[^1].Collection.Count)
        {
            Listed = articles.Select(article => article.Id).ToHashSet(StringComparer.Ordinal), // also what is of a maker we do not know: it is on sale
            Counts = new Tally { ["products_seen"] = articles.Count, ["skipped_unknown_vendor"] = articles.Count - ours.Count },
        };
    }

    public static Row ToRow(LightspeedArticle article, string maker, LightspeedShop shop, string folder, MakerCodes codes)
    {
        var number = string.IsNullOrEmpty(article.Code) ? article.Sku ?? "" : article.Code;
        return new(article.Id, NameOf(article.Title, number, maker, codes))
        {
            Url = folder + article.Url,
            Manufacturer = maker,
            Sku = number.Length > 0 ? number : null,
            Ean = article.Ean?.Trim() is { Length: > 0 } barcode ? barcode : null,
            Availability = Row.Stock(article.Available),
            ImageUrl = article.Image is null or "0" ? null : $"https://cdn.webshopapp.com/shops/{shop.Id}/files/{article.Image}/image.jpg",
            Prices = Prices.Parse(shop.Currency) is { } currency && article.Price?.WithTax is > 0 and var price ? Prices.Of(currency, price) : default,
            Hints = new() { ["vendor"] = article.Vendor },
        };
    }

    /// <summary>
    /// The title without the number that the shop ends it with: "Wet Palette - TL5051". What stands there is the number when
    /// the article's own ends in the same way, or when it is a code of the maker's: the shop also misprints them.
    /// </summary>
    public static string NameOf(string title, string number, string maker, MakerCodes codes)
    {
        title = title.Trim();
        if (NumberAtEnd().Match(title) is not { Success: true } ending || Bare(ending.Groups[2].Value) is not { Length: > 0 } tail) return title;
        var article = Bare(number);
        // The Army Painter's numbers end in a P for the pack that the title leaves out.
        var isNumber = article.EndsWith(tail, StringComparison.Ordinal) || (article is [.. var single, 'P'] && single.EndsWith(tail, StringComparison.Ordinal));
        return isNumber || codes.Normalize(maker, ending.Groups[2].Value) is not null ? ending.Groups[1].Value : title;
    }

    private static string Bare(string number) => string.Concat(number.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    [GeneratedRegex(@"\A(.*\S)\s+[-–]\s*(\S+(?: \S+)?)\z", RegexOptions.CultureInvariant)] private static partial Regex NumberAtEnd();
}

/// <summary>A page of the listing.</summary>
public sealed record LightspeedPage(LightspeedShop Shop, LightspeedPage.Part Collection)
{
    /// <param name="Count">How many articles the listing has on all its pages.</param>
    /// <param name="Products">By id; an empty list when there are none.</param>
    public sealed record Part([property: JsonRequired] int Count, [property: JsonRequired] int Pages, [property: JsonRequired] JsonElement Products)
    {
        public IReadOnlyList<LightspeedArticle> Articles => Products.ValueKind == JsonValueKind.Object ? [.. Products.Deserialize<Dictionary<string, LightspeedArticle>>(Json.Site)!.Values] : [];
    }
}

public sealed record LightspeedShop(string Id, string? Currency);

public sealed record LightspeedArticle
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>The end of the address.</summary>
    public required string Url { get; init; }
    public string? Code { get; init; }
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public bool Available { get; init; }
    /// <summary>The number of the picture; 0 when there is none.</summary>
    public string? Image { get; init; }
    public Cost? Price { get; init; }
    /// <summary>False when there is none.</summary>
    public JsonElement Brand { get; init; }

    public string Vendor => Brand.ValueKind == JsonValueKind.Object ? Brand.GetProperty("title").GetString() ?? "" : "";

    public sealed record Cost([property: JsonPropertyName("price_incl")] decimal? WithTax);
}
