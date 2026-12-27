using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Paint makers' own shops made with WooCommerce, read shelf by shelf. Their lists say all we keep, but for what a bundle holds.</summary>
public static partial class WooPaints
{
    private const string Bundle = "woosb"; // as the plugin "WPC Product Bundles" names its products

    /// <param name="Categories">The shelves with paints, by name or number.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<string> Categories) : IJsonOnDeserialized
    {
        /// <summary>What else the shop wants to be asked, such as <c>lang: en</c>.</summary>
        public IReadOnlyDictionary<string, string> ExtraParams { get; init; } = ReadOnlyDictionary<string, string>.Empty;
        /// <summary>A pattern for the whole name of a product to read, where the shelves hold others too.</summary>
        public string? Names { get; init; }
        /// <summary>
        /// A pattern that the file name of a picture begins with, where the maker names its pictures by the article: its groups are
        /// <c>sku</c> and <c>ean</c>.
        /// </summary>
        public string? Pictures { get; init; }
        /// <summary>The headings under which the shop states the maker's number and the barcode, where <c>sku</c> is a number of its own.</summary>
        public string? CodeAttribute { get; init; }
        public string? BarcodeAttribute { get; init; }
        /// <summary>The shop's boxes are bundles, and the page of each names the products in it. These pages are read too.</summary>
        public bool Bundles { get; init; }
        /// <summary>
        /// A pattern for the whole number of a product of this maker, in a shop that sells others' too. Its group holds the maker's code.
        /// Left out: all that stands on the shelves is the maker's.
        /// </summary>
        public string? Skus { get; init; }

        void IJsonOnDeserialized.OnDeserialized()
        {
            foreach (var pattern in (string?[])[Names, Pictures, Skus]) DataPattern.Check(pattern);
        }

        /// <summary>The product with the maker's code, or null when somebody else makes it.</summary>
        public WooProduct? OfMaker(WooProduct product) => Skus is null ? product
            : DataPattern.Whole(Skus).Match(product.Sku ?? "") is { Success: true } number ? product with { Sku = number.Groups[1].Value } : null;
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var always = options.ExtraParams.Select(more => $"{more.Key}={more.Value}&");
        Task<IReadOnlyList<WooProduct>> List(string query) => WooShop.List(run.Site, stop, string.Concat(always) + query, shortPageEnds: true);

        var products = new List<WooProduct>();
        foreach (var category in options.Categories) products.AddRange(await List($"category={category}"));
        var named = options.Names is null ? null : DataPattern.Whole(options.Names);
        var rows = new List<Row>();
        foreach (var product in products.DistinctBy(product => product.Id).Select(options.OfMaker).OfType<WooProduct>().Where(product => named?.IsMatch(Html.Decode(product.Name)) != false))
        {
            if (options.Bundles && product.Type == Bundle)
            {
                var bundle = ToRow(product, null, maker, options, run.Source);
                bundle.Hints["contentSkus"] = InBundle(await WooShop.Page(run.Site, product.Permalink!, stop), products, options);
                rows.Add(bundle);
                continue;
            }
            var shown = ArticlesShown(product.Images, options.Pictures);
            IEnumerable<(WooProduct Product, string? Choice)> articles = product.Variations.Count > 0
                ? Variants(product, await List($"type=variation&parent={product.Id}")).Select(variant => (variant.Product, (string?)variant.Choice))
                // A product without a number has that of its pictures, if they show one article alone.
                : [(string.IsNullOrEmpty(product.Sku) && shown.Count == 1 ? product with { Sku = shown.Keys.Single() } : product, null)];
            foreach (var article in articles)
            {
                var row = ToRow(article.Product, article.Choice, maker, options, run.Source);
                // Where pictures have numbers, one without the colour's number shows another colour or all of them.
                rows.Add(shown.GetValueOrDefault(row.Sku ?? "") is { } own ? row with { Ean = own.Ean, ImageUrl = own.Picture } : shown.Count > 0 && article.Choice is not null ? row with { ImageUrl = null } : row);
            }
        }
        return new(rows, Full: true);
    }

    private sealed record Shown(string Picture, string? Ean);

    /// <summary>By article, its first picture, and the barcode if a name gives one.</summary>
    private static Dictionary<string, Shown> ArticlesShown(IReadOnlyList<WooImage> images, string? pictures)
    {
        var start = pictures is null ? null : DataPattern.Find(pictures);
        return (start is null ? [] : images.Select(image => (Picture: image.Src!, Name: start.Match(image.Src?.Split('/')[^1] ?? ""))).Where(image => image.Name.Success && image.Name.Index == 0))
            .GroupBy(image => image.Name.Groups["sku"].Value, StringComparer.Ordinal)
            .ToDictionary(article => article.Key, article => new Shown(article.First().Picture, article.Select(image => image.Name.Groups["ean"].Value).FirstOrDefault(ean => ean.Length > 0)), StringComparer.Ordinal);
    }

    /// <summary>The numbers of what the page of a bundle lists. What the shop's shelves do not have keeps its name, so that it is seen to be missing.</summary>
    public static string[] InBundle(string page, IEnumerable<WooProduct> products, Options options)
    {
        var numbers = products.DistinctBy(product => product.Id).ToDictionary(product => $"{product.Id}", product => product.Said(options.CodeAttribute) ?? product.Sku, StringComparer.Ordinal);
        return [.. BundledProduct().Matches(page).Select(item => numbers.GetValueOrDefault(item.Groups["id"].Value) ?? Html.Decode(item.Groups["name"].Value))];
    }

    /// <summary>
    /// A colour that is chosen in the shop is an article with a price of its own. Only the product it belongs to says which colour
    /// it is, and one of which it says nothing has no name.
    /// </summary>
    public static IEnumerable<(WooProduct Product, string Choice)> Variants(WooProduct product, IReadOnlyList<WooProduct> variants)
    {
        var choices = product.Variations.ToDictionary(variation => variation.Id, variation => string.Join(' ', (variation.Attributes ?? []).Select(choice => choice.Value)));
        foreach (var variant in variants)
            if (choices.GetValueOrDefault(variant.Id) is { Length: > 0 } choice)
                yield return (variant with { Name = $"{product.Name}: {choice}", Categories = product.Categories }, choice);
    }

    public static Row ToRow(WooProduct product, string? choice, string maker, Options options, Source source)
    {
        var name = Html.Decode(product.Name);
        var sku = product.Said(options.CodeAttribute) ?? (string.IsNullOrEmpty(product.Sku) ? null : product.Sku);
        var hints = new Hints
        {
            ["category"] = "paint",
            ["categorySlugs"] = product.CategorySlugs.ToArray(),
            ["variant"] = choice,
            // The sets of a shop without lists of contents name their paints in this text, and nobody has read it better yet.
            ["description"] = source.Contents is null && !string.IsNullOrWhiteSpace(product.ShortDescription) ? product.ShortDescription : null,
        };
        BoxContents.AddTo(hints, source, name, sku, $"{product.ShortDescription}<br>{product.Description}");
        return new($"{product.Id}", name)
        {
            Url = product.Permalink,
            Manufacturer = maker,
            Sku = sku,
            Ean = Barcode.Digits(product.Said(options.BarcodeAttribute)),
            ImageUrl = product.Picture,
            Availability = product.Availability,
            // A maker that shows its paints and sells none of them has 0 there.
            Prices = Prices.Parse(product.Prices?.Currency) is { } currency && product.Prices!.ListPrice is > 0 and var price ? Prices.Of(currency, price) : default,
            Hints = hints,
        };
    }

    [GeneratedRegex(@"<div class=""woosb-product [^>]*?data-name=""(?<name>[^""]*)""[^>]*?data-id=""(?<id>[0-9]+)""", RegexOptions.CultureInvariant)] private static partial Regex BundledProduct();
}
