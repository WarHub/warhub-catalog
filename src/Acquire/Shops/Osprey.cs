using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The games of Osprey Publishing, one row for each printed format of a title. A shelf shows ten titles, and robots.txt
/// forbids its other pages, so we walk from title to title for as long as they are of a wanted imprint or series.
/// </summary>
public static partial class Osprey
{
    private static readonly string[] Printed = ["Paperback", "Hardback", "Game"];

    /// <param name="Series">Wanted under any imprint: the first games are older than theirs.</param>
    /// <param name="Shelves">Paths to start from.</param>
    /// <param name="Titles">Paths of titles to which nothing leads.</param>
    public sealed record Options(string Manufacturer, string Imprint, IReadOnlyList<string> Series, IReadOnlyList<string> Shelves, IReadOnlyList<string> Titles);

    /// <summary>The titles of the last run. They are read again, whatever leads to them now.</summary>
    public sealed record Known
    {
        public IReadOnlyList<string> Titles { get; init; } = [];
    }

    /// <summary>The page of one format of a title.</summary>
    public sealed record Address(string Title, string Isbn)
    {
        public string Path => $"/uk/{Title}-{Isbn}/";
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var counts = new Tally();
        var queue = new Queue<Address>();
        var (linked, read) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        void Follow(string html)
        {
            foreach (var address in Addresses(html).Where(address => linked.Add(address.Title))) queue.Enqueue(address);
        }

        // The menu above a shelf leads to titles of any imprint.
        foreach (var shelf in options.Shelves) Follow(After(await run.Site.GetText(shelf, stop), "id=\"search-header\""));
        foreach (var title in options.Titles) Follow(title);
        foreach (var address in run.Cursor<Known>().Titles.SelectMany(Addresses)) queue.Enqueue(address);

        var rows = new List<Row>();
        while (queue.TryDequeue(out var address))
        {
            if (!read.Add(address.Isbn)) continue;
            string html;
            try
            {
                html = await run.Site.GetText(address.Path, stop);
            }
            catch (FetchException error) when (error.Location?.Contains("page-not-found", StringComparison.Ordinal) == true)
            {
                counts["gone"]++;
                continue;
            }
            var facts = Facts(html);
            if (facts.GetValueOrDefault("Imprint") != options.Imprint && !options.Series.Contains(facts.GetValueOrDefault("Series"), StringComparer.Ordinal))
            {
                counts["other_imprints"]++;
                continue;
            }
            Follow(After(html, ">Product details<"));
            var others = OtherFormats(html);
            foreach (var other in others) queue.Enqueue(other);
            if (Printed.Contains(facts.GetValueOrDefault("Format"), StringComparer.Ordinal)) rows.Add(ToRow(address, html, maker, run.Source.BaseUrl!));
            else if (others.Count == 0) counts["electronic_only"]++;
        }
        return new(rows, Full: true)
        {
            Cursor = new Known { Titles = [.. rows.OrderBy(row => row.Id, StringComparer.Ordinal).Select(row => row.Url![run.Source.BaseUrl!.Length..])] },
            Counts = counts,
        };
    }

    public static IReadOnlyList<Address> Addresses(string html) => [.. TitleLink().Matches(html).Select(link => new Address(link.Groups[1].Value, link.Groups[2].Value))];

    /// <summary>The printed ones. An electronic book has a barcode on nothing.</summary>
    public static IReadOnlyList<Address> OtherFormats(string html) => [.. FormatLink().Matches(html)
        .Where(link => Printed.Contains(Html.Collapsed(link.Groups[3].Value, ""), StringComparer.Ordinal)).Select(link => new Address(link.Groups[1].Value, link.Groups[2].Value))];

    /// <summary>The table of a page: ISBN, Imprint, Series, Format, Published.</summary>
    private static Dictionary<string, string> Facts(string html)
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var fact in Fact().Matches(html).Select(match => match.Groups)) facts[Html.Collapsed(fact[1].Value, "")] = Html.Collapsed(fact[2].Value, "");
        return facts;
    }

    public static Row ToRow(Address address, string html, string maker, string shop)
    {
        var facts = Facts(html);
        var (heading, price, picture) = (Heading().Match(html), Price().Match(html), Picture().Match(html));
        var series = facts.GetValueOrDefault("Series") is { Length: > 0 } name ? name : null;
        return new(address.Isbn, Html.Collapsed(heading.Groups[1].Value, ""))
        {
            Url = shop + address.Path,
            Manufacturer = maker,
            Sku = address.Isbn,
            Ean = Barcode.Normalize(facts.GetValueOrDefault("ISBN")),
            Prices = new(Gbp: price.Success ? decimal.Parse(price.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture) : null),
            // One that can be ordered before it is out is in stock too; the release date tells.
            Availability = Row.Stock(Stock().Match(html).Groups[1].Value switch { "in-stock" => true, "out-of-stock" => false, _ => null }),
            ImageUrl = picture.Success ? Html.Decode(picture.Groups[1].Value) : null,
            Hints = new()
            {
                ["vendor"] = series ?? facts["Imprint"],
                ["format"] = facts["Format"],
                ["series"] = series,
                ["subtitle"] = Html.Collapsed(heading.Groups[2].Value, "") is { Length: > 0 } subtitle ? subtitle : null,
                ["releaseDate"] = facts.GetValueOrDefault("Published") is { Length: > 0 } day ? $"{DateOnly.ParseExact(day, "d MMM yyyy", CultureInfo.InvariantCulture):yyyy-MM-dd}" : null,
            },
        };
    }

    private static string After(string html, string mark) => html.IndexOf(mark, StringComparison.Ordinal) is >= 0 and var place ? html[(place + mark.Length)..] : "";

    [GeneratedRegex("/uk/([a-z0-9-]+)-(97[89][0-9]{10})/", RegexOptions.CultureInvariant)] private static partial Regex TitleLink();
    [GeneratedRegex(@"<th>(.*?)</th>\s*<td>(.*?)</td>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Fact();
    [GeneratedRegex(@"<a href=""/uk/([a-z0-9-]+)-(97[89][0-9]{10})/""[^>]*class=""format-option""[^>]*>\s*<span class=""format-option__title"">(.*?)</span>",
        RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex FormatLink();
    [GeneratedRegex(@"<h1>(.*?)</h1>(?:\s*<h3>(.*?)</h3>)?", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Heading();
    [GeneratedRegex(@"<span class=""stock-status ([a-z-]+)"">", RegexOptions.CultureInvariant)] private static partial Regex Stock();
    // The recommended price, where the site sells for less; its own price then has another class.
    [GeneratedRegex(@"__(?:sell-price"">|rrp-price"">RRP <b>)&#xA3;([0-9.,]+)<", RegexOptions.CultureInvariant)] private static partial Regex Price();
    [GeneratedRegex(@"<meta property=""og:image"" content=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex Picture();
}
