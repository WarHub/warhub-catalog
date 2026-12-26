using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Tamiya's own site. The tiles of its lists say all we keep; a product's page adds prose, a price in yen and no barcode.</summary>
public static partial class Tamiya
{
    public sealed record Options(string Manufacturer, IReadOnlyList<Category> Categories);

    /// <param name="Label">What we call it in the hints.</param>
    public sealed record Category(int Id, string Label);

    public sealed record Tile(string Item, string Name, string Url, string? Picture);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var found = new List<(Tile Tile, string Line)>();
        foreach (var category in options.Categories)
            for (var (page, isLast) = (1, false); !isLast; page++)
            {
                var html = await run.Site.GetText($"/english/products/list.html?genre_item=e_{category.Id}&absolutepage={page}", stop);
                found.AddRange(Tiles(html).Select(tile => (tile, category.Label)));
                isLast = !html.Contains($"absolutepage={page + 1}\"", StringComparison.Ordinal);
            }
        return new([.. found.GroupBy(entry => entry.Tile.Item, StringComparer.Ordinal).Select(same => ToRow(same.First().Tile, maker, same.Select(entry => entry.Line)))], Full: true);
    }

    public static IReadOnlyList<Tile> Tiles(string html) => [.. Product().Matches(html).Select(product =>
    {
        var body = product.Groups[3].Value;
        return new Tile(product.Groups[2].Value, Html.Collapsed(Name().Match(body).Groups[1].Value, " "), product.Groups[1].Value, Links.Picture(body));
    })];

    public static Row ToRow(Tile tile, string maker, IEnumerable<string> lines) => new(tile.Item, tile.Name)
    {
        Url = tile.Url,
        Manufacturer = maker,
        Sku = tile.Item,
        ImageUrl = tile.Picture,
        Hints = PaintHints.InLines(lines),
    };

    [GeneratedRegex(@"<a href=""([^""]+)""[^>]*\bdata-article=""([^""]+)""[^>]*>(.*?)</a>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Product();
    // "<h3><span>ITEM 82181</span>LP-81 MIXING BLUE</h3>"
    [GeneratedRegex(@"<h3>\s*<span>.*?</span>(.*?)</h3>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Name();
}
