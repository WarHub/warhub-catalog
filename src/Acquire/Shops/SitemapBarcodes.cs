using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// A shop that has the maker's number in the address of each product, and often the barcode too. Where it has not, the page is
/// read, but only of a product that has none yet. It lists what it no longer has too, so it says nothing about sale.
/// </summary>
public static class SitemapBarcodes
{
    /// <param name="Sitemaps">Complete addresses, or paths of the shop.</param>
    /// <param name="Makers">By the name of a maker, a pattern for the addresses of its products. Its groups are <c>id</c>, the shop's own number, <c>sku</c>, <c>name</c> and <c>ean</c>, or only <c>sku</c>.</param>
    public sealed record Options(IReadOnlyList<string> Sitemaps, IReadOnlyDictionary<string, string> Makers) : IJsonOnDeserialized
    {
        void IJsonOnDeserialized.OnDeserialized()
        {
            foreach (var pattern in Makers.Values) DataPattern.Check(pattern);
        }

        public bool ReadsPages => Makers.Values.Any(pattern => !StatesBarcode(pattern));
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var makers = options.Makers.Select(maker => (Slug: run.Maker(maker.Key), Pattern: maker.Value)).ToList();
        var ours = run.Data.Products.Where(product => product.ProductCode is not null).ToLookup(product => (product.Manufacturer, product.ProductCode));
        var counts = new Tally();
        var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        var pages = new Dictionary<string, Row>(StringComparer.Ordinal);
        foreach (var sitemap in options.Sitemaps)
            foreach (var address in await Sitemap.Addresses(run.Site, sitemap, stop))
                foreach (var row in makers.Select(maker => ToRow(address, maker.Slug, maker.Pattern)).OfType<Row>().Take(1))
                {
                    var products = ours[(row.Manufacturer!, run.Data.Taxonomy.Codes.Normalize(row.Manufacturer!, row.Sku))].ToList();
                    if (products.Count == 0) counts["skipped_unknown_code"]++;
                    else if (row.Ean is not null) rows.TryAdd(row.Id, row);
                    else if (products.Exists(product => product.Ean is null)) pages.TryAdd(row.Id, row);
                }
        if (!options.ReadsPages) return new([.. rows.Values], Full: true) { Counts = counts };

        var fetched = run.Cursor<SitemapPages.Pages>().Fetched.ToDictionary(StringComparer.Ordinal);
        await DetailQueue.Read(SitemapPages.Due(pages.Keys, fetched), run.Budget, counts, async id =>
        {
            var facts = SitemapPages.FactsOf(await run.Site.GetText(pages[id].Url!, stop));
            fetched[id] = run.Today;
            if (facts?.Ean is null) counts["without_barcode"]++;
            // The number alone may be another maker's.
            else if (SitemapPages.MakerOf(facts, run.Data.Taxonomy) != pages[id].Manufacturer) counts["skipped_other_maker"]++;
            else rows.TryAdd(id, pages[id] with { Name = facts.Name, Ean = facts.Ean });
        });
        return new([.. rows.Values], Full: false) { Cursor = new SitemapPages.Pages { Fetched = fetched }, Counts = counts };
    }

    /// <summary>Null when the address is of another maker's product. Without a number of the shop's own the path is the id.</summary>
    public static Row? ToRow(string address, string maker, string pattern) => DataPattern.Find(pattern, often: true).Match(address) is not { Success: true } said ? null
        : new(said.Groups["id"] is { Success: true } id ? id.Value : SitemapPages.PathOf(address), said.Groups["name"].Value.Replace('-', ' ').Trim())
        {
            Url = address, Manufacturer = maker, Sku = said.Groups["sku"].Value.ToUpperInvariant(), Ean = said.Groups["ean"] is { Success: true } ean ? ean.Value : null,
        };

    private static bool StatesBarcode(string pattern) => pattern.Contains("(?<ean>", StringComparison.Ordinal);
}
