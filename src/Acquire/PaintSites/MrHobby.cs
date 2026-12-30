using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Mr. Hobby's own site. It shows series and no bottles: one item is <c>Mr.COLOR C1~C189</c>. No page states a barcode or a
/// price; an item's own page adds the size. The English site lacks what is new, so the Japanese one is read for that.
/// </summary>
public static partial class MrHobby
{
    public sealed record Options(string Manufacturer, IReadOnlyList<Category> Categories);

    /// <param name="Label">What we call it in the hints.</param>
    public sealed record Category(int Id, string Label);

    /// <summary>An item in a list.</summary>
    /// <param name="Tag">A word on the corner, such as "Out of Production".</param>
    public sealed record Tile(string Id, string Url, string? Code, string? Name, string? Tag, string? Picture);

    /// <summary>What an item's own page says.</summary>
    public sealed record Facts : IPageFacts
    {
        public string? Name { get; init; }
        public string? Sku { get; init; }
        public int? VolumeMl { get; init; }
        public string? ImageUrl { get; init; }
        public int? DetailMisses { get; init; }
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var found = new List<(Tile Tile, string Line)>();
        foreach (var (language, category) in from language in (string[])["en", "ja"] from category in options.Categories select (language, category))
        {
            var list = $"/{language}/products/category/{category.Id}";
            for (var (page, isLast) = (1, false); !isLast; page++)
            {
                var html = await run.Site.GetText(page == 1 ? list : $"{list}?page={page}", stop);
                found.AddRange(Tiles(html).Select(tile => (tile, category.Label)));
                isLast = !html.Contains($"{list}?page={page + 1}\"", StringComparison.Ordinal);
            }
        }
        var items = found.GroupBy(entry => entry.Tile.Id, StringComparer.Ordinal).ToList();
        var counts = new Tally();
        var pages = await run.Cursor<PagesReadOnce<Facts>>().ReadDue(run, items.ToDictionary(item => item.Key, item => item.First().Tile.Url, StringComparer.Ordinal), counts, (_, html) => FactsOf(html), stop);
        return new([.. items.Select(item => ToRow(item.First().Tile, pages.Of(item.Key), maker, item.Select(entry => entry.Line).Distinct(StringComparer.Ordinal)))], Full: true) { Cursor = pages, Counts = counts };
    }

    public static IReadOnlyList<Tile> Tiles(string html) => [.. Item().Matches(html).Select(item => item.Groups[1].Value).Select(item =>
    {
        var link = Link().Match(item);
        return new Tile(link.Groups[2].Value, link.Groups[1].Value, Text(ItemCode(), item), Text(ItemText(), item), Text(ItemTag(), item), RealPicture(Links.Picture(item)));
    })];

    /// <summary>Null when the page has neither a name nor a number where they belong.</summary>
    public static Facts? FactsOf(string html)
    {
        var (name, number, size) = (Text(PageName(), html), Text(PageNumber(), html), Net().Match(html));
        return name is null && number is null ? null : new()
        {
            Name = name,
            Sku = number,
            VolumeMl = size.Success ? int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            ImageUrl = RealPicture(Text(PagePicture(), html)),
        };
    }

    /// <param name="facts">What its own page says. Some items lead to a page that is not there.</param>
    public static Row ToRow(Tile tile, Facts? facts, string maker, IEnumerable<string> lines)
    {
        var hints = PaintHints.InLines(lines);
        hints["tag"] = tile.Tag;
        hints["volumeMl"] = facts?.VolumeMl;
        return new(tile.Id, facts?.Name ?? tile.Name ?? tile.Code!)
        {
            Url = tile.Url,
            Manufacturer = maker,
            Sku = facts?.Sku ?? tile.Code,
            ImageUrl = facts?.ImageUrl ?? tile.Picture,
            Hints = hints,
        };
    }

    private static string? Text(Regex pattern, string html) => Html.Trimmed(pattern.Match(html).Groups[1].Value);

    private static string? RealPicture(string? address) => address?.Contains("no-image", StringComparison.Ordinal) == true ? null : address;

    [GeneratedRegex(@"<li class=""products__item"">(.*?)</li>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Item();
    [GeneratedRegex(@"href=""([^""]*/products/detail/([0-9]+))""", RegexOptions.CultureInvariant)] private static partial Regex Link();
    [GeneratedRegex(@"class=""products__item-code"">(.*?)</p>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex ItemCode();
    [GeneratedRegex(@"class=""products__item-text"">(.*?)</p>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex ItemText();
    [GeneratedRegex(@"class=""products__item-tag[^""]*"">(.*?)</p>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex ItemTag();

    [GeneratedRegex(@"<h3 class=""common__square-title"">(.*?)</h3>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex PageName();
    [GeneratedRegex(@"(?:Product Number|製品番号)\s*:([^<]+)", RegexOptions.CultureInvariant)] private static partial Regex PageNumber();
    // "Net Amount: 10ml", "NET：18ml". A size in the name is the size of a set's bottles.
    [GeneratedRegex(@"\bNET(?:\s+Amount)?\s*[:：]\s*([0-9]+)\s*ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Net();
    [GeneratedRegex(@"class=""products__img js-thumb""[^>]*?data-src=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex PagePicture();
}
