using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Shops made with Shopify that sell miniatures and all that belongs to them.</summary>
public static class Shopify
{
    /// <param name="Currency">Of every price; the list does not say.</param>
    public sealed record Options(Currency Currency) : IJsonOnDeserialized
    {
        /// <summary>Whose the products are, where <c>vendor</c> names a range or a game. Else the vendor is the maker.</summary>
        public string? Manufacturer { get; init; }
        /// <summary>With <see cref="Vendors"/>: only products with one of these tags or of one of these vendors are read. Either is enough.</summary>
        public IReadOnlyList<string> Tags { get; init; } = [];
        public IReadOnlyList<string> Vendors { get; init; } = [];
        /// <summary>Variants with different codes are different products.</summary>
        public bool Variants { get; init; }
        /// <summary>A pattern for the whole barcode, where the shop fills the field with numbers of its own too.</summary>
        public string? BarcodeOf { get; init; }

        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(BarcodeOf);

        public bool Takes(ShopifyProduct product) =>
            (Tags.Count == 0 && Vendors.Count == 0) || Vendors.Contains(product.Vendor, StringComparer.OrdinalIgnoreCase) || product.Tags.Intersect(Tags, StringComparer.Ordinal).Any();
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var fixedMaker = options.Manufacturer is { } name ? run.Maker(name) : null;
        var (listed, whole) = await ShopifyShop.List(run.Site, "/products.json", stop);
        var products = options.Variants ? [.. listed.SelectMany(product => product.Articles())] : listed;
        var counts = new Tally { ["products_seen"] = products.Count, ["enumeration_capped"] = whole ? 0 : 1 };
        var ours = new List<(ShopifyProduct Product, string Maker)>();
        foreach (var product in products)
            if (!options.Takes(product)) counts["out_of_scope"]++;
            else if ((fixedMaker ?? run.Data.Taxonomy.MakerOfVendor(product.Vendor ?? "")) is { } maker) ours.Add((product, maker));
            else counts["skipped_unknown_vendor"]++;

        var barcodes = await run.Cursor<ShopifyBarcodes>().ReadDue(run, [.. ours.Select(one => one.Product)], counts, stop, taken: options.BarcodeOf);
        var mapping = run.Data.Taxonomy.MappingOf(run.Source.Id);
        return new([.. ours.Select(one => ToRow(one.Product, one.Maker, barcodes.Of(one.Product.Handle), options.Currency, mapping, run.Source))], Full: whole)
        {
            Cursor = barcodes,
            // A product we do not read is still on sale, and so is one whose vendor we do not know any more.
            Listed = products.Select(product => product.Handle).ToHashSet(StringComparer.Ordinal),
            Counts = counts,
        };
    }

    public static Row ToRow(ShopifyProduct product, string maker, string? barcode, Currency currency, Mapping mapping, Source source)
    {
        var type = product.ProductType ?? "";
        var hints = new Hints
        {
            ["productType"] = type.Length > 0 ? type : null,
            ["vendor"] = string.IsNullOrEmpty(product.Vendor) ? null : product.Vendor,
            ["tags"] = product.Tags.Order(StringComparer.Ordinal).ToArray(),
            ["gameSystem"] = mapping.GameSystem.GetValueOrDefault(type),
            ["category"] = mapping.Category.GetValueOrDefault(type),
            ["listedDate"] = product.ListedOn,
        };
        BoxContents.AddTo(hints, source, product.Title, product.Sku, product.Description);
        BoxText.AddTo(hints, source, maker, product.Description);
        return new(product.Handle, product.Title)
        {
            Url = $"{source.BaseUrl}/products/{product.Handle}",
            Manufacturer = maker,
            Sku = product.Sku,
            Ean = barcode,
            ImageUrl = product.Picture,
            Availability = product.Availability,
            Prices = Prices.Of(currency, product.First?.ListPrice),
            Hints = hints,
        };
    }
}
