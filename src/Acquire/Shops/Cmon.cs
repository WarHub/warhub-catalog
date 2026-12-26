using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>CMON's own site, which shows what it makes and sells nothing: no codes, no barcodes, no prices. Only a real browser is let in.</summary>
public static partial class Cmon
{
    public sealed record Options(string Manufacturer);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var maker = run.Maker(run.Scope<Options>().Manufacturer);
        var counts = new Tally();
        var lines = new Dictionary<string, string>(StringComparer.Ordinal); // by product; the first line that shows it counts
        await DetailQueue.Read(await Pages(run.Site, "products-line", stop), null, counts, async address =>
        {
            var html = await run.Site.GetText(address, stop);
            if (Headline(html) is { } line) foreach (var product in ProductLink().Matches(html).Select(link => link.Groups[1].Value)) lines.TryAdd(product, line);
        });

        var products = await Pages(run.Site, "products", stop);
        var rows = new List<Row>();
        await DetailQueue.Read(products, null, counts, async address =>
        {
            var html = await run.Site.GetText(address, stop);
            var id = address.TrimEnd('/').Split('/')[^1];
            if (Headline(html) is not { } name) counts["extraction_failed"]++;
            else
                rows.Add(new(id, name)
                {
                    Url = address,
                    Manufacturer = maker,
                    ImageUrl = Picture().Match(html) is { Success: true } picture ? picture.Groups[1].Value : null,
                    Hints = new() { ["productLine"] = lines.GetValueOrDefault(id) },
                });
        });
        return new(rows, Full: rows.Count == products.Count) { Counts = counts };
    }

    private static async Task<IReadOnlyList<string>> Pages(SiteClient site, string kind, CancellationToken stop) =>
        [.. (await Sitemap.Addresses(site, $"/wp-sitemap-posts-{kind}-1.xml", stop)).Order(StringComparer.Ordinal)];

    private static string? Headline(string html) => Html.Trimmed(Html.Heading(html));

    [GeneratedRegex("href=\"https?://[^\"]*?/products/([a-z0-9-]+)/\"", RegexOptions.CultureInvariant)] private static partial Regex ProductLink();
    [GeneratedRegex("<meta property=\"og:image\" content=\"([^\"]*)\"", RegexOptions.CultureInvariant)] private static partial Regex Picture();
}
