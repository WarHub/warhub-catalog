using System.Text.Json.Serialization;
using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>MR. Paint's own shop, made with OpenCart. The tiles of its shelves say all we keep; a product's page repeats them and has no barcode.</summary>
public static partial class OpenCartPaints
{
    /// <param name="Code">A pattern for the maker's number at the start of a name.</param>
    /// <param name="Codes">The numbers of the products whose names have none.</param>
    /// <param name="Shelves">The narrow ones first, because the first that holds a product names its range.</param>
    public sealed record Options(string Manufacturer, Currency Currency, string Code, IReadOnlyDictionary<string, string> Codes, IReadOnlyList<Shelf> Shelves) : IJsonOnDeserialized
    {
        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(Code);

        public string? CodeOf(string name) => DataPattern.Find($@"\A(?:{Code})").Match(name) is { Success: true } code ? code.Value : Codes.GetValueOrDefault(name);
    }

    /// <param name="Label">What we call it in the hints.</param>
    public sealed record Shelf(string Path, string Label);

    public sealed record Tile(string Id, string Name, string? Picture, decimal? Price);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var found = new List<(Tile Tile, string Line)>();
        foreach (var shelf in options.Shelves)
            for (int page = 1, last = 1; page <= last; page++)
            {
                var html = await run.Site.GetText($"/{Links.EscapePath(shelf.Path)}?limit=100&page={page}", stop);
                found.AddRange(Tiles(html).Select(tile => (tile, shelf.Label)));
                last = int.Parse(PageCount().Match(html).Groups[1].Value, CultureInfo.InvariantCulture);
            }
        return new([.. found.GroupBy(entry => entry.Tile.Id, StringComparer.Ordinal).Select(same => ToRow(same.First().Tile, maker, same.Select(entry => entry.Line), options, run.Source.BaseUrl!))], Full: true);
    }

    public static IReadOnlyList<Tile> Tiles(string html) => [.. Product().Matches(html).Select(product => TileOf(product.Groups[1].Value))];

    private static Tile TileOf(string html)
    {
        var picture = Picture().Match(html);
        return new(
            Id().Match(html).Groups[1].Value,
            Html.Collapsed(Name().Match(html).Groups[1].Value, ""),
            picture.Success ? Links.EscapePath(SmallCopy().Replace(Html.Decode(picture.Groups[1].Value), "/image/$1$2"), ":/%") : null,
            Prices.Printed(Price().Match(html).Groups[1].Value));
    }

    public static Row ToRow(Tile tile, string maker, IEnumerable<string> lines, Options options, string baseUrl) => new(tile.Id, tile.Name)
    {
        Url = $"{baseUrl}/index.php?route=product/product&product_id={tile.Id}", // the tile's own link names the shelf
        Manufacturer = maker,
        Sku = options.CodeOf(tile.Name),
        ImageUrl = tile.Picture,
        Prices = Prices.Of(options.Currency, tile.Price),
        Hints = PaintHints.InLines(lines),
    };

    // Every tile is there twice. The second is for a window that opens over the page, and has no box around its picture.
    [GeneratedRegex(@"<div class=""product-thumb[^""]*"">\s*<div class=""image"">(.*?)(?=<div class=""product-thumb|\z)", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Product();
    [GeneratedRegex("product_id=([0-9]+)", RegexOptions.CultureInvariant)] private static partial Regex Id();
    [GeneratedRegex(@"<img\b[^>]*?\balt=""([^""]*)""", RegexOptions.CultureInvariant)] private static partial Regex Name();
    [GeneratedRegex(@"\b(?:data-src|src)=""([^""]+\.(?:jpe?g|png|webp))""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Picture();
    [GeneratedRegex(@"([0-9]+(?:\.[0-9]+)?)\s*€", RegexOptions.CultureInvariant)] private static partial Regex Price();
    // The picture as it was uploaded is /image/paint.jpg, the one on the tile /image/cache/paint-228x228.jpg.
    [GeneratedRegex(@"/image/cache/(.+)-[0-9]+x[0-9]+(\.\w+)\z", RegexOptions.CultureInvariant)] private static partial Regex SmallCopy();
    [GeneratedRegex(@"\(([0-9]+) Pages\)", RegexOptions.CultureInvariant)] private static partial Regex PageCount();
}
