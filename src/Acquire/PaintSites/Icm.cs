using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// ICM's own site. Its list of paints and boxes comes in parts, by the form that its page sends. A product's own page adds
/// the size and what is in a box. No page states a barcode or a price.
/// </summary>
public static partial class Icm
{
    private const string List = "/wp-admin/admin-ajax.php";

    /// <param name="Type">What the site calls the list: <c>paint</c>.</param>
    public sealed record Options(string Manufacturer, string Type);

    /// <summary>A product in the list.</summary>
    /// <param name="Id">The end of its address.</param>
    public sealed record Tile(string Id, string Url, string Name, string? Code, string? Picture, bool IsComing);

    /// <summary>What a product's own page says.</summary>
    public sealed record Facts : IPageFacts
    {
        /// <summary>Of one bottle, also in a box.</summary>
        public int? VolumeMl { get; init; }
        public IReadOnlyList<string> ContentCodes { get; init; } = [];
        public int? DetailMisses { get; init; }
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var tiles = new Dictionary<string, Tile>(StringComparer.Ordinal);
        // Past the end the site sends nothing.
        for (var (page, isLast) = (0, false); !isLast; page++)
        {
            var known = tiles.Count;
            var part = await run.Site.PostForm(List, string.Create(CultureInfo.InvariantCulture, $"action=myfilter&type={options.Type}&page={page}"), stop);
            foreach (var tile in Tiles(part)) tiles.TryAdd(tile.Id, tile);
            isLast = tiles.Count == known;
        }
        foreach (var other in run.Source.ExcludeKeys) tiles.Remove(other);
        var counts = new Tally();
        var pages = await run.Cursor<PagesReadOnce<Facts>>().ReadDue(run, tiles.ToDictionary(tile => tile.Key, tile => tile.Value.Url, StringComparer.Ordinal), counts, (_, html) => FactsOf(html), stop);
        return new([.. tiles.Values.Select(tile => ToRow(tile, pages.Of(tile.Id), maker))], Full: true) { Cursor = pages, Counts = counts };
    }

    public static IReadOnlyList<Tile> Tiles(string html) =>
    [
        .. Item().Matches(html).Select(item => new Tile(
            item.Groups["id"].Value,
            item.Groups["url"].Value,
            Html.Collapsed(Name().Match(item.Value).Groups[1].Value, " "),
            Html.Trimmed(Number().Match(item.Value).Groups[1].Value),
            Html.Trimmed(Picture().Match(item.Value).Groups[1].Value),
            item.Value.Contains("tag_soon", StringComparison.Ordinal))),
    ];

    /// <summary>Null when the page is no product's.</summary>
    public static Facts? FactsOf(string html) => !ItemNumber().IsMatch(html) ? null : new()
    {
        VolumeMl = Volume().Match(html) is { Success: true } size ? int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) : null,
        // Below it the page has the numbers of similar products.
        ContentCodes = [.. Number().Matches(InBox().Match(html).Value).Select(number => number.Groups[1].Value)],
    };

    public static Row ToRow(Tile tile, Facts? facts, string maker) => new(tile.Id, tile.Name)
    {
        Url = tile.Url,
        Manufacturer = maker,
        Sku = tile.Code,
        ImageUrl = tile.Picture,
        Availability = tile.IsComing ? "preorder" : null,
        Hints = new() { ["category"] = "paint", ["volumeMl"] = facts?.VolumeMl, ["contentCodes"] = facts?.ContentCodes.ToArray() },
    };

    [GeneratedRegex(@"<a href=""(?<url>[^""]+/(?<id>[^""/]+)/?)"" class=""catalog-item-card"".*?</a>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Item();
    [GeneratedRegex(@"class=""desc-tit"">(.*?)</div>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Name();
    [GeneratedRegex("№ *([0-9]+)", RegexOptions.CultureInvariant)] private static partial Regex Number();
    [GeneratedRegex(@"background-image: *url\( *([^ )]+)", RegexOptions.CultureInvariant)] private static partial Regex Picture();

    [GeneratedRegex("<div class=\"tit\">Item number</div>", RegexOptions.CultureInvariant)] private static partial Regex ItemNumber();
    [GeneratedRegex(@"<div class=""tit"">Volume</div>\s*<div class=""text"">\s*([0-9]+) *ml", RegexOptions.CultureInvariant)] private static partial Regex Volume();
    [GeneratedRegex(@"Consists of.*?(?=Similar products|\z)", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex InBox();
}
