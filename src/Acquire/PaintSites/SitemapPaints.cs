using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Paint makers' own shops that give no list as data. Their products are found in a sitemap or in the links of their
/// shelves, and each product's page is read once.
/// </summary>
public static partial class SitemapPaints
{
    public sealed record Options(string Manufacturer) : IJsonOnDeserialized
    {
        /// <summary>Complete addresses, as are those of <see cref="Listings"/>.</summary>
        public IReadOnlyList<string> Sitemaps { get; init; } = [];
        /// <summary>Shelves, where the sitemap lacks products.</summary>
        public IReadOnlyList<string> Listings { get; init; } = [];
        /// <summary>A pattern for something in the addresses that are read, where they name the shelf.</summary>
        public string UrlInclude { get; init; } = "";
        /// <summary>A pattern for the address of a product. Its group <c>id</c> is the shop's number for it, <c>category</c> its shelf.</summary>
        public string ProductUrl { get; init; } = @"/(?<category>[^/]+)/(?<id>[0-9]+)-[^/]+\.html$";
        /// <summary>Where a page states a fact, for a shop without data for search engines.</summary>
        public Patterns? Page { get; init; }
        /// <summary>Of the price that <see cref="Page"/> finds.</summary>
        public Currency? Currency { get; init; }

        void IJsonOnDeserialized.OnDeserialized()
        {
            if (Page is not null && Currency is null) throw new JsonException("page finds a price, and no currency says of which money");
            foreach (var pattern in (string?[])[UrlInclude, ProductUrl, Page?.Name, Page?.Mpn, Page?.Ml, Page?.Price, Page?.ImageUrl, Page?.Description]) DataPattern.Check(pattern);
        }
    }

    /// <summary>For each fact a pattern with the fact in its first group.</summary>
    /// <param name="Mpn">The maker's number.</param>
    /// <param name="Description">The text that lists what a box holds.</param>
    public sealed record Patterns(string Name, string Mpn, string Ml, string Price, string ImageUrl, string Description);

    /// <summary>What a product's page says.</summary>
    public sealed record Facts : IPageFacts
    {
        public string? Name { get; init; }
        /// <summary>The number printed on the paint.</summary>
        public string? Mpn { get; init; }
        /// <summary>The shop's number.</summary>
        public string? Reference { get; init; }
        public string? Ean { get; init; }
        public decimal? PriceEur { get; init; }
        public decimal? PriceGbp { get; init; }
        public decimal? PriceUsd { get; init; }
        public string? Availability { get; init; }
        public string? ImageUrl { get; init; }
        public int? Ml { get; init; }
        public IReadOnlyList<string> ContentLines { get; init; } = [];
        public IReadOnlyList<string> ContentCodes { get; init; } = [];
        public int? DetailMisses { get; init; }

        [JsonIgnore] public string? Sku => Mpn ?? Reference;

        [JsonIgnore]
        public Prices Prices
        {
            get => new(Gbp: PriceGbp, Usd: PriceUsd, Eur: PriceEur);
            init => (PriceGbp, PriceUsd, PriceEur) = (value.Gbp, value.Usd, value.Eur);
        }
    }

    public sealed record Product(string Id, string Url, string? Shelf);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var products = Products(await Addresses(run, options, stop), options).ToDictionary(product => product.Id, StringComparer.Ordinal);
        var counts = new Tally { ["products_seen"] = products.Count };
        var pages = await run.Cursor<PagesReadOnce<Facts>>().ReadDue(run, products.ToDictionary(product => product.Key, product => product.Value.Url, StringComparer.Ordinal), counts,
            (id, html) => FactsOf(html, products[id], options, run.Source), stop);
        var rows = products.Values.Select(product => pages.Of(product.Id) is { } facts ? ToRow(product, facts, maker) : null).OfType<Row>();
        return new([.. rows], Full: pages.Due(products.Keys).Count == 0) { Cursor = pages, Counts = counts };
    }

    /// <summary>The addresses in the sitemaps, or the links on the shelves: a shelf holds links of all kinds.</summary>
    private static async Task<IReadOnlyList<string>> Addresses(SourceRun run, Options options, CancellationToken stop)
    {
        var addresses = new List<string>();
        foreach (var sitemap in options.Sitemaps) addresses.AddRange(await Sitemap.Addresses(run.Site, sitemap, stop));
        foreach (var listing in options.Listings)
            addresses.AddRange(Link().Matches(await run.Site.GetText(listing, stop)).Select(link => Links.Whole(Html.Decode(link.Groups[1].Value), run.Source.BaseUrl!)));
        return addresses;
    }

    public static IReadOnlyList<Product> Products(IEnumerable<string> addresses, Options options) =>
    [
        .. addresses.Where(address => DataPattern.Find(options.UrlInclude).IsMatch(address)).Order(StringComparer.Ordinal)
            .Select(address => (Address: address, Found: DataPattern.Find(options.ProductUrl).Match(address.Split('?', '#')[0])))
            .Where(page => page.Found.Success)
            .Select(page => new Product(page.Found.Groups["id"].Value, page.Address, page.Found.Groups["category"] is { Success: true } shelf ? shelf.Value : null))
            .DistinctBy(product => product.Id, StringComparer.Ordinal),
    ];

    /// <summary>Null when the page names no product. What a box holds is decided here, because the page is not kept.</summary>
    public static Facts? FactsOf(string html, Product product, Options options, Source source)
    {
        var (facts, description) = options.Page is { } page ? ByPatterns(html, page, options.Currency!.Value, source.BaseUrl!) : ByData(html);
        if (facts.Name is null) return null;
        var hints = HintsOf(product);
        BoxContents.AddTo(hints, source, facts.Name, facts.Sku, description);
        return facts with { ContentLines = hints["contentLines"].Texts, ContentCodes = hints["contentCodes"].Texts };
    }

    private static (Facts, string Description) ByPatterns(string html, Patterns page, Currency currency, string baseUrl)
    {
        string Found(string pattern) => DataPattern.Find($"(?s){pattern}").Match(html).Groups[1].Value;
        string? Said(string pattern) => Html.Trimmed(Found(pattern));
        return (new()
        {
            Name = Said(page.Name),
            Mpn = Said(page.Mpn),
            Ml = Said(page.Ml) is { } size ? int.Parse(size, CultureInfo.InvariantCulture) : null,
            Prices = Prices.Of(currency, Prices.Printed(Said(page.Price))),
            ImageUrl = Said(page.ImageUrl) is { } picture ? Links.Whole(picture, baseUrl) : null,
        }, Found(page.Description));
    }

    private static (Facts, string Description) ByData(string html)
    {
        var description = Description().Match(html).Groups[1].Value;
        if (JsonLd.Products(html) is not [var product, ..]) return (new(), description);
        var offer = JsonLd.Items(product, "offers").FirstOrDefault(product); // without an offer there is no price in either
        return (new()
        {
            Name = JsonLd.Text(product, "name"),
            Mpn = Html.Trimmed(Code().Match(html).Groups[1].Value),
            Reference = JsonLd.Text(product, "sku"),
            Ean = Barcode.Digits(JsonLd.Barcode(product)),
            Prices = Prices.Parse(JsonLd.Text(offer, "priceCurrency")) is { } currency ? Prices.Of(currency, Prices.Printed(JsonLd.Text(offer, "price"))) : default,
            Availability = JsonLd.Text(offer, "availability") is { } state ? Capital().Replace(state.Split('/')[^1], "_$0").ToLowerInvariant() : null, // "https://schema.org/InStock"
            ImageUrl = JsonLd.Items(product, "image").Select(picture => picture.GetString()).FirstOrDefault(),
            Ml = Html.Lines(description).Select(line => Number(Content().Match(line))).FirstOrDefault(size => size is not null),
        }, description);
    }

    public static Row ToRow(Product product, Facts facts, string maker)
    {
        var hints = HintsOf(product);
        hints["ml"] = Number(Size().Match(facts.Name!)) ?? facts.Ml;
        hints["reference"] = facts.Reference == facts.Sku ? null : facts.Reference;
        hints["contentLines"] = facts.ContentLines.ToArray();
        hints["contentCodes"] = facts.ContentCodes.ToArray();
        return new(product.Id, facts.Name!)
        {
            Url = product.Url,
            Manufacturer = maker,
            Sku = facts.Sku,
            Ean = facts.Ean,
            Prices = facts.Prices,
            ImageUrl = facts.ImageUrl,
            Availability = facts.Availability,
            Hints = hints,
        };
    }

    private static Hints HintsOf(Product product) => new() { ["category"] = "paint", ["categorySlug"] = product.Shelf };

    private static int? Number(Match found) => found.Success ? int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"\bhref=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex Link();
    [GeneratedRegex(@"<span[^>]*>\s*Code:\s*</span>\s*<span[^>]*>\s*([^<\s]+)", RegexOptions.CultureInvariant)] private static partial Regex Code();
    [GeneratedRegex(@"<div class=""prose prose-product"">(.*?)</div>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Description();
    [GeneratedRegex(@"(?<=.)[A-Z]", RegexOptions.CultureInvariant)] private static partial Regex Capital();
    // "Dipping ink 60 ml - PAPYRUS DIP"
    [GeneratedRegex(@"(?<![\w.,])([0-9]+)\s*ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Size();
    // "Content: 1x Acrylic Paint 17ml", "Contains 30ml": one pot, and how much is in it. "Contents: 8x 17ml" is a set.
    [GeneratedRegex(@"\b(?:Contents?|Contains)\b\s*:?\s*(?:1\s*x?\b)?[^0-9.]{0,40}?([0-9]+)\s*ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Content();
}
