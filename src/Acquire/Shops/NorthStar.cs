using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The shops that North Star runs on one software: its own, which sells ninety makers' goods beside its own, and those of
/// three makers. A shelf's pages say all that a product's page says, and no page states a barcode.
/// </summary>
public static partial class NorthStar
{
    public enum ShelfKind { Makers, Ranges }

    /// <param name="Shelf">A page with the menu of all shelves.</param>
    public sealed record Options(string Shelf)
    {
        /// <summary>What the shelves of the menu are: other makers and the shop's own games, or ranges of the one maker whose shop it is.</summary>
        public ShelfKind Shelves { get; init; }
    }

    /// <param name="Address">What follows <c>list.php?</c>.</param>
    /// <param name="Maker">Null: we do not know whose the goods on it are.</param>
    public sealed record Shelf(string Address, string Label, string? Maker = null);

    /// <summary>A product on a page of a shelf.</summary>
    /// <param name="Price">The normal one, also in a sale.</param>
    public sealed record Tile(string Number, string Code, string Name, decimal Price);

    /// <summary>What a shelf says of a product beyond its tile.</summary>
    /// <param name="IsSoldOut">Null when it does not say.</param>
    public sealed record Place(string Section, string Theme, bool? IsSoldOut);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var menu = await run.Site.GetText(options.Shelf, stop);
        var shelves = Shelves(menu, run.Source, options.Shelves, run.Data.Taxonomy);
        var parts = Parts(menu);
        var found = new List<(Tile Tile, Shelf Shelf, Place? Place)>();
        foreach (var shelf in shelves.Where(shelf => shelf.Maker is not null))
        {
            var (tiles, lastPage) = await ReadShelf(run.Site, shelf.Address, stop);
            Dictionary<string, Place> places;
            if (lastPage.Contains("multilist.php?", StringComparison.Ordinal)) places = Places(await run.Site.GetText($"/multilist.php?{shelf.Address}", stop));
            else
            {
                places = new(StringComparer.Ordinal);
                foreach (var part in parts[shelf.Address])
                    foreach (var tile in (await ReadShelf(run.Site, part.Address, stop)).Tiles) places.TryAdd(tile.Code, new(part.Label, "", null));
            }
            found.AddRange(tiles.Select(tile => (tile, shelf, places.GetValueOrDefault(tile.Code))));
        }
        var rows = found.GroupBy(entry => entry.Tile.Number, StringComparer.Ordinal)
            .Select(same => ToRow(same.First().Tile, same.First().Place, [.. same.Select(entry => entry.Shelf)], options.Shelves, run.Source.BaseUrl!)).ToList();
        return new(rows, Full: true) { Counts = new Tally { ["skipped_shelves"] = shelves.Count(shelf => shelf.Maker is null) } };
    }

    /// <summary>All pages of a shelf or of a part of one.</summary>
    private static async Task<(IReadOnlyList<Tile> Tiles, string LastPage)> ReadShelf(SiteClient site, string address, CancellationToken stop)
    {
        var tiles = new List<Tile>();
        for (var page = 1; ; page++)
        {
            var html = await site.GetText($"/list.php?{address}&page={page}", stop);
            tiles.AddRange(Tiles(html));
            if (LastPage().Match(html) is not { Success: true } last || page >= int.Parse(last.Groups[1].Value, CultureInfo.InvariantCulture)) return (tiles, html);
        }
    }

    /// <summary>
    /// The shelves in the order in which they claim a product that stands on several: other makers' first, because their
    /// goods also stand on the shop's own shelves, then as the descriptor names them, then as the menu does.
    /// </summary>
    public static IReadOnlyList<Shelf> Shelves(string menu, Source source, ShelfKind kind, Taxonomy taxonomy)
    {
        var shelves = MenuShelf().Matches(menu).Select(link => new Shelf(link.Groups[1].Value, Html.Collapsed(link.Groups[2].Value, ""))).Distinct();
        if (kind == ShelfKind.Ranges) return [.. shelves.Select(shelf => shelf with { Maker = source.Makes[0] })];
        var order = source.MakerByVendor.Keys.ToList();
        return [.. shelves.Select(shelf => shelf with { Maker = source.MakerByVendor.GetValueOrDefault(shelf.Label) ?? taxonomy.MakerOfVendor(shelf.Label) })
            .OrderBy(shelf => source.Makes.Contains(shelf.Maker, StringComparer.Ordinal))
            .ThenBy(shelf => order.IndexOf(shelf.Label) is >= 0 and var place ? place : order.Count)];
    }

    /// <summary>By the address of a shelf, the parts of it.</summary>
    public static ILookup<string, Shelf> Parts(string menu) => MenuPart().Matches(menu)
        .Select(link => (Shelf: link.Groups[1].Value, Part: new Shelf($"{link.Groups[1].Value}&{link.Groups[2].Value}", Html.Collapsed(link.Groups[3].Value, "")))).Distinct()
        .ToLookup(entry => entry.Shelf, entry => entry.Part, StringComparer.Ordinal);

    public static IReadOnlyList<Tile> Tiles(string html) => [.. html.Split("<p class=\"prodpara\">").SelectMany(part => Product().Matches(part)).Select(tile =>
    {
        var title = Html.Collapsed(tile.Groups[2].Value, "").Split(" - ", 2);
        return new Tile(tile.Groups[1].Value, title[0], title.Length > 1 ? title[1] : "", decimal.Parse(tile.Groups[3].Value, NumberStyles.Number, CultureInfo.InvariantCulture));
    })];

    /// <summary>By the maker's number, what the list of a whole shelf says: products under headings, <c>section - theme</c>. A long section goes on under a second one.</summary>
    public static Dictionary<string, Place> Places(string html)
    {
        var places = new Dictionary<string, Place>(StringComparer.Ordinal);
        var (section, theme) = ("", "");
        foreach (var line in HeadingOrProduct().Matches(html).Select(match => match.Groups))
            if (line["heading"].Success)
            {
                var heading = $" {Html.Collapsed(line["heading"].Value, "").Replace("(CONTINUED...)", "", StringComparison.Ordinal).Trim()} ".Split(" - ", 2);
                (section, theme) = (heading[0].Trim(), heading.Length > 1 ? heading[1].Trim() : "");
            }
            else places.TryAdd(Html.Collapsed(line["code"].Value, ""), new(section, theme, line["name"].Value.Contains("<strong>(Out of Stock)</strong>", StringComparison.Ordinal)));
        return places;
    }

    /// <param name="shelves">Those it stands on. The first one says whose it is.</param>
    public static Row ToRow(Tile tile, Place? place, IReadOnlyList<Shelf> shelves, ShelfKind kind, string shop) => new(tile.Number, tile.Name)
    {
        Url = $"{shop}/prod.php?prod={tile.Number}",
        Manufacturer = shelves[0].Maker,
        Sku = ShopsPrefix().Replace(tile.Code, "") is { Length: > 0 } code ? code : null,
        Prices = new(Gbp: tile.Price),
        Availability = Row.Stock(!place?.IsSoldOut),
        ImageUrl = $"{shop}/product-images/{tile.Number}/lg/1.webp",
        Hints = new()
        {
            ["vendor"] = kind == ShelfKind.Ranges ? null : shelves[0].Label,
            ["shelves"] = shelves.Select(shelf => shelf.Label).Distinct(StringComparer.Ordinal).ToArray(),
            ["section"] = string.IsNullOrEmpty(place?.Section) ? null : place.Section,
            ["theme"] = string.IsNullOrEmpty(place?.Theme) ? null : place.Theme,
        },
    };

    [GeneratedRegex(@"<li[^>]*>\s*<a href=""/?list\.php\?((?:man|cat)=[0-9]+)&amp;page=1"">([^<]*)</a>", RegexOptions.CultureInvariant)] private static partial Regex MenuShelf();
    [GeneratedRegex(@"<li[^>]*>\s*<a href=""/?list\.php\?(cat=[0-9]+)&amp;(sub=[0-9]+)&amp;page=1"">([^<]*)</a>", RegexOptions.CultureInvariant)] private static partial Regex MenuPart();
    [GeneratedRegex("You are on page [0-9]+ of ([0-9]+)", RegexOptions.CultureInvariant)] private static partial Regex LastPage();
    // In a sale "rbpwas" is the normal price.
    [GeneratedRegex(@"<a href=""prod\.php\?prod=([0-9]+)""><img src=""product-images/[^>]*></a>(?:<br />)?\s*<a href=""prod\.php\?prod=\1"">(.*?)</a>.*?<span class=""rbp(?:was)?"">&pound;([0-9.,]+)</span>",
        RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Product();
    [GeneratedRegex(@"<h2>(?<heading>.*?)</h2>|<p class=""multi""><span>(?<code>.*?)</span><span class=""text"">(?<name>.*?)</span>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex HeadingOrProduct();
    // Before a maker's own number of a book. With four digits after it, it is North Star's number of a book, and other shops use that too.
    [GeneratedRegex(@"\ABP-(?=[A-Z]|[0-9]{5})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex ShopsPrefix();
}
