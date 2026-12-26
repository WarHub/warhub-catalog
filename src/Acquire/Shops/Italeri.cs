using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Italeri's own shop. The tiles of its shelves say all that a product's page says, and no page states a barcode.</summary>
public static partial class Italeri
{
    /// <summary>One value of a filter of the shop's search.</summary>
    /// <param name="Label">What we call it in the hints.</param>
    public sealed record Filter(int Id, string Label);

    /// <param name="Shelves">What is read.</param>
    /// <param name="Periods">Times of history. They only mark what a shelf holds, because they list kits of every shelf.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<Filter> Shelves, IReadOnlyList<Filter> Periods);

    /// <summary>A product in a list.</summary>
    /// <param name="Price">The price without the sale.</param>
    public sealed record Tile(string Id, string Url, string Code, string? Scale, string Name, string? Picture, decimal? Price, bool IsSoldOut);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var found = new List<(Tile Tile, string Shelf)>();
        foreach (var shelf in options.Shelves)
            found.AddRange((await Search(run.Site, "idCategoria", shelf.Id, stop)).Select(tile => (tile, shelf.Label)));
        var periods = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var period in options.Periods)
            foreach (var tile in await Search(run.Site, "periodo", period.Id, stop)) periods.TryAdd(tile.Id, period.Label);
        return new([.. found.GroupBy(entry => entry.Tile.Id, StringComparer.Ordinal)
            .Select(same => ToRow(same.First().Tile, maker, same.Select(entry => entry.Shelf), periods.GetValueOrDefault(same.Key)))], Full: true);
    }

    private static async Task<IReadOnlyList<Tile>> Search(SiteClient site, string filter, int value, CancellationToken stop)
    {
        var tiles = new List<Tile>();
        for (int page = 1, last = 1; page <= last; page++)
        {
            // It finds nothing unless all its filters are in the address.
            var filters = new[] { "idCategoria", "scala", "periodo", "nazione", "decals", "linea", "skill" }.Select(name => $"{name}={(name == filter ? value : 0)}");
            var html = await site.GetText($"/en/risultati?{string.Join('&', filters)}&page={page}", stop);
            tiles.AddRange(Tiles(html));
            last = PageLink().Matches(html).Select(link => int.Parse(link.Groups[1].Value, CultureInfo.InvariantCulture)).Append(last).Max();
        }
        return tiles;
    }

    public static IReadOnlyList<Tile> Tiles(string html) => [.. Product().Matches(html).Select(product => TileOf(product.Groups[1].Value)).OfType<Tile>()];

    private static Tile? TileOf(string html)
    {
        var (link, code, name, picture) = (Link().Match(html), Code().Match(html), Name().Match(html), Picture().Match(html));
        if (!link.Success || !code.Success || !name.Success) return null;
        return new(
            link.Groups[2].Value, link.Groups[1].Value, code.Groups[1].Value,
            code.Groups[2].Success ? $"{code.Groups[2].Value}:{code.Groups[3].Value}" : null,
            Html.Collapsed(name.Groups[1].Value, ""),
            picture.Success ? Links.EscapePath(Html.Decode(picture.Groups[1].Value), ":/%()") : null,
            Euros().Matches(html).Max(price => (decimal?)decimal.Parse(price.Groups[1].Value, CultureInfo.InvariantCulture)),
            html.Contains("SOLD OUT", StringComparison.Ordinal));
    }

    public static Row ToRow(Tile tile, string maker, IEnumerable<string> shelves, string? period) => new(tile.Id, tile.Name)
    {
        Url = tile.Url,
        Manufacturer = maker,
        Sku = tile.Code,
        ImageUrl = tile.Picture,
        Prices = new(Eur: tile.Price),
        Availability = Row.Stock(tile.IsSoldOut ? false : tile.Price is null ? null : true),
        Hints = new() { ["shelves"] = shelves.Distinct(StringComparer.Ordinal).ToArray(), ["period"] = period, ["scale"] = tile.Scale },
    };

    [GeneratedRegex("<!-- singolo prodotto -->(.*?)<!-- fine singolo prodotto -->", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Product();
    [GeneratedRegex(@"href=""([^""]*/product/([0-9]+))""", RegexOptions.CultureInvariant)] private static partial Regex Link();
    // "6047 - Scale 1 : 72"
    [GeneratedRegex(@"<label class=""lighter"">\s*(\w+)\s*(?:-\s*Scale\s*([0-9]+)\s*:\s*([0-9]+))?", RegexOptions.CultureInvariant)] private static partial Regex Code();
    [GeneratedRegex(@"<h3 class=""card-title[^>]*>(.*?)</h3>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Name();
    [GeneratedRegex(@"<img src=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex Picture();
    [GeneratedRegex(@"€\s*([0-9]+(?:\.[0-9]+)?)", RegexOptions.CultureInvariant)] private static partial Regex Euros();
    [GeneratedRegex("[;&]page=([0-9]+)", RegexOptions.CultureInvariant)] private static partial Regex PageLink();
}
