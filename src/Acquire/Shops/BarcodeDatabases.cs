using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Databases that name the article of a barcode. They are asked about the barcodes that only one of our sources states, because
/// a second one that says the same makes them certain.
/// </summary>
public static partial class BarcodeDatabases
{
    public enum Database { Upcitemdb, GoUpc }

    public sealed record Options(Database Db);

    private sealed record Article(string? Title, string? Brand);
    private sealed record Answer(IReadOnlyList<Article>? Items);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var database = run.Scope<Options>().Db;
        var uncertain = run.Data.Products.Where(product => product.EanConfidence == EanConfidence.Provisional).ToList();
        var counts = new Tally();
        var rows = new List<Row>();
        await DetailQueue.Read(uncertain, run.Budget, counts, async product =>
        {
            var barcode = product.Ean!;
            var article = database == Database.Upcitemdb
                ? (await run.Site.GetJson<Answer>($"/prod/trial/lookup?upc={barcode}", stop)).Items?.FirstOrDefault()
                : ArticleOn(await run.Site.GetText($"/search?q={barcode}", stop));
            var title = article?.Title?.Trim() ?? "";
            if (title.Length == 0) counts["misses"]++;
            else if (!IsBy(run.Data.Taxonomy.Makers[product.Manufacturer], $"{title} {article!.Brand}")) counts["mismatched_title"]++;
            else rows.Add(new(barcode, title) { Manufacturer = product.Manufacturer, Ean = barcode });
        });
        return new(rows, Full: false) { Counts = counts };
    }

    private static Article ArticleOn(string html) => new(Html.Collapsed(Heading().Match(html).Groups[1].Value, ""), Html.Collapsed(Brand().Match(html).Groups[1].Value, ""));

    /// <summary>Anybody can enter a barcode there, and some stand at another maker's article.</summary>
    private static bool IsBy(Maker maker, string words) => maker.VendorNames.Prepend(maker.Name).Any(name => words.Contains(name, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("""<h1[^>]*class="product-name"[^>]*>(.*?)</h1>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Heading();
    [GeneratedRegex("""<td[^>]*class="metadata-label"[^>]*>\s*Brand\s*</td>\s*<td[^>]*>(.*?)</td>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Brand();
}
