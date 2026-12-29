using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// A shop that ends the address of each product with the maker's number, its name and its barcode. Its sitemaps say all that,
/// so no page is read. It lists what it no longer has too, so it is a database of barcodes and says nothing about sale.
/// </summary>
public static class SitemapBarcodes
{
    /// <param name="Sitemaps">Complete addresses, or paths of the shop.</param>
    /// <param name="Makers">By the name of a maker, a pattern for the addresses of its products. Its groups are <c>id</c>, the shop's own number, <c>sku</c>, <c>name</c> and <c>ean</c>.</param>
    public sealed record Options(IReadOnlyList<string> Sitemaps, IReadOnlyDictionary<string, string> Makers) : IJsonOnDeserialized
    {
        void IJsonOnDeserialized.OnDeserialized()
        {
            foreach (var pattern in Makers.Values) DataPattern.Check(pattern);
        }
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var makers = options.Makers.Select(maker => (Slug: run.Maker(maker.Key), Pattern: maker.Value)).ToList();
        var ours = run.Data.Products.Where(product => product.ProductCode is not null).Select(product => (product.Manufacturer, product.ProductCode)).ToHashSet();
        var counts = new Tally();
        var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        foreach (var sitemap in options.Sitemaps)
            foreach (var address in await Sitemap.Addresses(run.Site, sitemap, stop))
                foreach (var row in makers.Select(maker => ToRow(address, maker.Slug, maker.Pattern)).OfType<Row>().Take(1))
                    if (ours.Contains((row.Manufacturer!, run.Data.Taxonomy.Codes.Normalize(row.Manufacturer!, row.Sku)))) rows.TryAdd(row.Id, row);
                    else counts["skipped_unknown_code"]++;
        return new([.. rows.Values], Full: true) { Counts = counts };
    }

    /// <summary>Null when the address is of another maker's product, or lacks one of the three.</summary>
    public static Row? ToRow(string address, string maker, string pattern) => DataPattern.Find(pattern, often: true).Match(address) is not { Success: true } said ? null
        : new(said.Groups["id"].Value, said.Groups["name"].Value.Replace('-', ' ').Trim())
        {
            Url = address, Manufacturer = maker, Sku = said.Groups["sku"].Value.ToUpperInvariant(), Ean = said.Groups["ean"].Value,
        };
}
