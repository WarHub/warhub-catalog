using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Gaianotes' own site: a page for each series, with all its bottles and boxes on it, and a chart that writes the colour of
/// each bottle into its markup. The names are Japanese, and no page states a barcode.
/// </summary>
public static partial class Gaianotes
{
    /// <param name="Index">The page that leads to the series.</param>
    /// <param name="Series">Which of the pages it leads to show paints.</param>
    /// <param name="Chart">The page with the colours.</param>
    public sealed record Options(string Manufacturer, string Index, string Series, string Chart) : IJsonOnDeserialized
    {
        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(Series);
    }

    /// <summary>What a page shows under one heading.</summary>
    /// <param name="Mark">A word in front of the name, such as 生産終了 for a paint that is no longer made.</param>
    /// <param name="IsInBox">It stands among the contents of the last item that does not.</param>
    private sealed record Item(string Title, string? Mark, ILookup<string, string> Fields, string[] Sheen, string? Picture, bool IsInBox)
    {
        public string? Code { get; } = TitleWithCode().Match(Title) is { Success: true } title ? title.Groups[1].Value : null;
        /// <summary>A colour that only a box has comes with a dash in its place.</summary>
        public string? Number { get; } = Fields["品番"].FirstOrDefault(number => number.Any(char.IsAsciiDigit));
        public string? Id => Code ?? Number;
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var folder = options.Index[..(options.Index.LastIndexOf('/', StringComparison.Ordinal) + 1)];
        var isSeries = DataPattern.Whole(options.Series);
        var colours = ColoursOf(await run.Site.GetText(options.Chart, stop));
        var series = Link().Matches(await run.Site.GetText(options.Index, stop)).Select(link => link.Groups[1].Value)
            .Where(page => isSeries.IsMatch(page)).Distinct(StringComparer.Ordinal).ToList();
        var rows = new List<Row>();
        foreach (var page in series) rows.AddRange(RowsOf(await run.Site.GetText(folder + page, stop), run.Source.BaseUrl + folder, page, maker, colours));
        // A bottle that is sold may also stand in a box on another page, and its reissue before it.
        return new([.. rows.OrderBy(row => row.Hints["onlyInBox"].IsTrue).DistinctBy(row => row.Id, StringComparer.Ordinal)], Full: true);
    }

    /// <summary>By the picture beside the colour, because the chart prints one number twice.</summary>
    public static IReadOnlyDictionary<string, string> ColoursOf(string html) => Chip().Matches(html)
        .GroupBy(chip => PictureName(chip.Groups[1].Value), StringComparer.Ordinal)
        .ToDictionary(chips => chips.Key, chips => Colour.Hex(chips.First().Groups[2].Value)!, StringComparer.Ordinal);

    /// <summary>The bottles of a page, and its boxes, which also say what is in them.</summary>
    public static IReadOnlyList<Row> RowsOf(string html, string folder, string page, string maker, IReadOnlyDictionary<string, string> colours)
    {
        var items = ItemsOf(Comment().Replace(html, ""));
        var rows = new List<Row>();
        for (var at = 0; at < items.Count; at++)
        {
            var item = items[at];
            if (item.Id is not { } id) continue;
            var contents = item.IsInBox ? [] : items.Skip(at + 1).TakeWhile(next => next.IsInBox).ToList();
            var hasCodes = contents.TrueForAll(paint => paint.Code is not null);
            rows.Add(new(id, item.Code is { } code ? item.Title[code.Length..].Trim() : item.Title)
            {
                Url = folder + page,
                Manufacturer = maker,
                Sku = id,
                ImageUrl = item.Picture is { } picture ? folder + picture : null,
                Hints = new()
                {
                    ["number"] = item.Number,
                    ["line"] = page,
                    ["tag"] = item.Mark,
                    ["ml"] = Size().Match(item.Fields["内容量"].First()) is { Success: true } size ? int.Parse(size.Groups[1].ValueSpan, CultureInfo.InvariantCulture) : (int?)null,
                    ["sheen"] = item.Sheen,
                    ["hex"] = item.Picture is { } shown ? colours.GetValueOrDefault(PictureName(shown)) : null,
                    ["onlyInBox"] = item.IsInBox ? true : default(Hint),
                    ["contentCodes"] = hasCodes ? contents.Select(paint => paint.Code!).ToArray() : [],
                    ["contentLines"] = hasCodes ? [] : contents.Select(paint => paint.Title).ToArray(),
                },
            });
        }
        return rows;
    }

    private static List<Item> ItemsOf(string html)
    {
        var items = new List<Item>();
        var headings = Heading().Matches(html);
        var isInBox = false;
        for (var at = 0; at < headings.Count; at++)
        {
            var before = html[(at == 0 ? 0 : headings[at - 1].Index)..headings[at].Index];
            var after = html[headings[at].Index..(at + 1 < headings.Count ? headings[at + 1].Index : html.Length)];
            isInBox = before.Contains("\"setcolor_title\"", StringComparison.Ordinal) || (isInBox && !before.Contains("\"left_image", StringComparison.Ordinal));
            var fields = Field().Matches(after).ToLookup(field => Text(field.Groups[1]), field => Text(field.Groups[2]).TrimStart('：', ' '), StringComparer.Ordinal);
            if (!fields.Contains("内容量")) continue; // no product
            var mark = Mark().Match(headings[at].Value);
            items.Add(new(Text(headings[at].Groups[1]), mark.Success ? mark.Groups[1].Value : null, fields, [.. Sheen().Matches(after).Select(sheen => Text(sheen.Groups[1]))],
                Picture().Matches(before).LastOrDefault()?.Groups[1].Value, isInBox));
        }
        return items;
    }

    private static string Text(Group html) => Html.Collapsed(html.Value, " ");

    /// <summary>A page and the chart may show the same picture in two formats.</summary>
    private static string PictureName(string address) => address[..address.LastIndexOf('.', StringComparison.Ordinal)];

    [GeneratedRegex(@"<a href=""([^""/]+\.html)""", RegexOptions.CultureInvariant)] private static partial Regex Link();
    [GeneratedRegex(@"<img src=""([^""]+)""[^>]*>\s*<p class=""number"">.*?background-color: *(#[0-9A-Fa-f]{6})", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Chip();
    [GeneratedRegex("<!--.*?-->", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Comment();
    [GeneratedRegex(@"<h2>(?:<span class=""[a-z]+"">[^<]*</span>)*(.*?)</h2>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Heading();
    [GeneratedRegex(@"^<h2><span class=""[a-z]+"">([^<]+)</span>", RegexOptions.CultureInvariant)] private static partial Regex Mark();
    [GeneratedRegex(@"^([A-Z][A-Za-z]{0,3}-?[0-9]{1,4}[A-Za-z]?|[0-9]{3,4}) ", RegexOptions.CultureInvariant)] private static partial Regex TitleWithCode();
    [GeneratedRegex(@"<dt>(.*?)</dt>\s*<dd>(.*?)</dd>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Field();
    [GeneratedRegex(@"<div class=""colortype[0-9]+"">(.*?)</div>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Sheen();
    [GeneratedRegex(@"<img src=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex Picture();
    // "各15ml" and "10本入り各15ml" are the bottles of a box.
    [GeneratedRegex("^([0-9]+)ml", RegexOptions.CultureInvariant)] private static partial Regex Size();
}
