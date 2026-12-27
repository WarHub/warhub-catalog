using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Paint makers' own shops made with Shopify. Names, types, tags and shelves are kept as the shop has them; which range a paint belongs to is read out of them later.</summary>
public static partial class ShopifyPaints
{
    /// <param name="Currency">Of every price; the list does not say. Null for one we have no field for; the prices then are none.</param>
    public sealed record Options(Currency? Currency) : IJsonOnDeserialized
    {
        /// <summary>What stands before every path where the shop has several languages: <c>/en</c>.</summary>
        public string PathPrefix { get; init; } = "";
        /// <summary>The shelves to read in place of the whole shop, where only a shelf says which range a paint belongs to.</summary>
        public IReadOnlyList<string> Collections { get; init; } = [];
        /// <summary>After the shelves the whole shop too, for what stands on none.</summary>
        public bool StoreWide { get; init; }
        /// <summary>Only products of these vendors are read.</summary>
        public IReadOnlyList<string> Vendors { get; init; } = [];
        /// <summary>Whose the products are, where <c>vendor</c> names who fills the bottles. Else the vendor is the maker.</summary>
        public string? Manufacturer { get; init; }
        /// <summary>
        /// With <see cref="IncludeTags"/>: only products of one of these types or with one of these tags, and of one of
        /// <see cref="Vendors"/> besides. A product without a type has the type "".
        /// </summary>
        public IReadOnlyList<string> IncludeTypes { get; init; } = [];
        public IReadOnlyList<string> IncludeTags { get; init; } = [];
        /// <summary>A pattern for the whole number of a paint, where the shop files its paints under no type.</summary>
        public string? IncludeCodes { get; init; }
        /// <summary>A pattern for something in the titles that are read, where neither type nor tag tells a paint from a shirt.</summary>
        public string? IncludeTitles { get; init; }
        /// <summary>A product is sold in several colours, and each is an article of its own.</summary>
        public bool Variants { get; init; }
        /// <summary>A product is sold in several sizes. The smallest is the paint, and its number and price count.</summary>
        public bool SizeVariants { get; init; }
        /// <summary>By the hint that keeps it, the line of the text after which a fact stands: <c>{finish: Finish}</c>.</summary>
        public IReadOnlyDictionary<string, string> Facts { get; init; } = ReadOnlyDictionary<string, string>.Empty;
        /// <summary>The titles and texts print sizes.</summary>
        public bool Sizes { get; init; }
        /// <summary>The shop states no barcodes, so no product's page is read.</summary>
        public bool SkipDetails { get; init; }

        void IJsonOnDeserialized.OnDeserialized()
        {
            DataPattern.Check(IncludeCodes);
            DataPattern.Check(IncludeTitles);
        }

        public bool Takes(ShopifyProduct product) =>
            (Vendors.Count == 0 || Vendors.Contains(product.Vendor, StringComparer.OrdinalIgnoreCase))
            && ((IncludeTypes.Count == 0 && IncludeTags.Count == 0) || IncludeTypes.Contains(product.ProductType, StringComparer.Ordinal) || product.Tags.Intersect(IncludeTags, StringComparer.Ordinal).Any())
            && (IncludeCodes is null || DataPattern.Whole(IncludeCodes).IsMatch(product.Sku ?? ""))
            && (IncludeTitles is null || DataPattern.Find(IncludeTitles).IsMatch(product.Title));
    }

    /// <param name="Shelves">The shelves of our scope that hold it.</param>
    public sealed record Listed(ShopifyProduct Product, string[] Shelves);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var fixedMaker = options.Manufacturer is { } name ? run.Maker(name) : null;
        var (listed, whole) = await List(run.Site, options, stop);
        var counts = new Tally { ["products_seen"] = listed.Count };
        var ours = new List<(Listed Item, string Maker)>();
        foreach (var item in listed)
            if (!options.Takes(item.Product)) counts["out_of_scope"]++;
            else if ((fixedMaker ?? run.Data.Taxonomy.MakerOfVendor(item.Product.Vendor ?? "")) is { } maker) ours.Add((item, maker));
            else counts["skipped_unknown_vendor"]++;

        var barcodes = options.SkipDetails ? new() : await run.Cursor<ShopifyBarcodes>().ReadDue(run, [.. ours.Select(one => one.Item.Product)], counts, stop, options.PathPrefix);
        return new([.. ours.Select(one => ToRow(one.Item, one.Maker, barcodes.Of(one.Item.Product.Handle), options, run.Source))], Full: whole)
        {
            Cursor = barcodes,
            Listed = listed.Select(item => item.Product.Handle).ToHashSet(StringComparer.Ordinal), // what is no paint is still on sale
            Counts = counts,
        };
    }

    /// <summary>A product that stands on several shelves is one product.</summary>
    private static async Task<(IReadOnlyList<Listed> Products, bool Whole)> List(SiteClient site, Options options, CancellationToken stop)
    {
        var found = new List<(ShopifyProduct Product, string? Shelf)>();
        var whole = true;
        foreach (var shelf in options.Collections.Cast<string?>().Concat(options.Collections.Count == 0 || options.StoreWide ? [null] : []))
        {
            var (products, isWhole) = await ShopifyShop.List(site, $"{options.PathPrefix}{(shelf is null ? "" : $"/collections/{shelf}")}/products.json", stop);
            found.AddRange(products.SelectMany(product => options.Variants ? product.Colours() : [options.SizeVariants ? WithSmallestFirst(product) : product]).Select(product => (product, shelf)));
            whole &= isWhole;
        }
        return ([.. found.GroupBy(entry => entry.Product.Handle, StringComparer.Ordinal)
            .Select(same => new Listed(same.First().Product, [.. same.Select(entry => entry.Shelf).OfType<string>().Order(StringComparer.Ordinal)]))], whole);
    }

    public static Row ToRow(Listed item, string maker, string? barcode, Options options, Source source)
    {
        var product = item.Product;
        var hints = new Hints
        {
            ["category"] = "paint",
            ["productType"] = product.ProductType,
            ["tags"] = product.Tags.Order(StringComparer.Ordinal).ToArray(),
            ["collections"] = item.Shelves,
            ["grams"] = product.First is { Grams: > 0 } variant ? variant.Grams : null,
            ["sizes"] = options.Sizes ? SizesIn(product) : [],
            ["ml"] = options.SizeVariants ? Millilitres(product.First) : null,
        };
        foreach (var (hint, label) in options.Facts) hints[hint] = Fact(product.Description, label);
        BoxContents.AddTo(hints, source, product.Title, product.Sku, product.Description);
        return new(product.Handle, product.Title)
        {
            Url = $"{source.BaseUrl}{options.PathPrefix}/products/{product.Handle}",
            Manufacturer = maker,
            Sku = product.Sku,
            Ean = barcode,
            ImageUrl = product.Picture,
            Availability = product.Availability,
            Prices = options.Currency is { } currency ? Prices.Of(currency, product.First?.ListPrice) : default,
            Hints = hints,
        };
    }

    private static ShopifyProduct WithSmallestFirst(ShopifyProduct product) => product with { Variants = [.. product.Variants.OrderBy(variant => Millilitres(variant) ?? int.MaxValue)] };

    private static int? Millilitres(ShopifyVariant? variant) => VariantSize().Match(variant?.Title ?? "") is { Success: true } size ? int.Parse(size.Groups[1].ValueSpan, CultureInfo.InvariantCulture) : null;

    private static string? Fact(string? text, string label) =>
        Html.Lines(text ?? "").Where(line => line.Length > 0).SkipWhile(line => !line.TrimEnd(':').Equals(label, StringComparison.OrdinalIgnoreCase)).ElementAtOrDefault(1);

    /// <summary>Every size that the title and then the text print, written as <c>18 ml</c> or <c>8 x 18 ml</c>.</summary>
    private static string[] SizesIn(ShopifyProduct product) =>
    [
        .. Size().Matches(Html.Decode(Tag().Replace($"{product.Title}\n{product.Description}", " ")))
            .Select(size => $"{(size.Groups[1].Success ? $"{size.Groups[1].Value} x " : "")}{size.Groups[2].Value} {size.Groups[3].Value.ToLowerInvariant()}")
            .Distinct(StringComparer.Ordinal),
    ];

    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)] private static partial Regex Tag();
    [GeneratedRegex(@"^([0-9]{1,4})\s?ml\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex VariantSize();
    [GeneratedRegex(@"\b(?:([0-9]{1,3})\s?x\s?)?([0-9]{1,4})\s?(ml|g)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Size();
}
