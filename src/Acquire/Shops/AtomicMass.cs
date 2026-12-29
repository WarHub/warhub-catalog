using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Atomic Mass Games' own site, which is made with WordPress, whose interface lists every product with its text. Prices and barcodes are only in the shops it links to.</summary>
public static partial class AtomicMass
{
    public sealed record Options(string Manufacturer);

    /// <summary>The words the site files its products under, by their numbers.</summary>
    public sealed record Words(IReadOnlyDictionary<int, string> Games, IReadOnlyDictionary<int, string> Types, IReadOnlyDictionary<int, string> Factions);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var maker = run.Maker(run.Scope<Options>().Manufacturer);
        async Task<Dictionary<int, string>> Named(string kind) => (await List<Term>(run.Site, kind, "id,name", stop)).ToDictionary(term => term.Id, term => Html.Decode(term.Name));
        var words = new Words(await Named("game_line"), await Named("product_type"), await Named("faction"));
        var products = await List<AtomicMassProduct>(run.Site, "character", "slug,link,title,content,yoast_head_json.og_image,game_line,product_type,faction", stop);
        var rows = products.Select(product => ToRow(product, maker, words, run.Source)).OfType<Row>().ToList();
        return new(rows, Full: true) { Counts = new Tally { ["skipped_no_code"] = products.Count - rows.Count } };
    }

    private static async Task<IReadOnlyList<T>> List<T>(SiteClient site, string kind, string fields, CancellationToken stop)
    {
        var items = new List<T>();
        for (int page = 1, last = 1; page <= last; page++)
        {
            var (found, pages) = await site.GetJson<IReadOnlyList<T>>($"/wp-json/wp/v2/{kind}?per_page=100&page={page}&_fields={Uri.EscapeDataString(fields)}", "X-WP-TotalPages", stop);
            items.AddRange(found);
            last = int.Parse(pages ?? throw new JsonException($"{kind}: the answer does not say how many pages there are"), CultureInfo.InvariantCulture);
        }
        return items;
    }

    /// <summary>Null for a page without a number. It is none of a product, or of one that is not announced yet.</summary>
    public static Row? ToRow(AtomicMassProduct product, string maker, Words words, Source source)
    {
        var banner = product.Content.Rendered.Split("</section>", 2)[0]; // further down are the numbers and buttons of other products
        if (ProductCode().Match(banner) is not { Success: true } code) return null;
        string[] Of(IReadOnlyDictionary<int, string> names, IReadOnlyList<int> numbers) => [.. numbers.Select(number => names[number]).Order(StringComparer.Ordinal)];
        var games = Of(words.Games, product.GameLine);
        var hints = new Hints
        {
            ["game"] = games,
            ["type"] = Of(words.Types, product.ProductType),
            // "Star Wars: Legion Rebel Alliance"
            ["factions"] = Of(words.Factions, product.Faction).Select(faction => games.FirstOrDefault(game => faction.StartsWith(game, StringComparison.Ordinal)) is { } game ? faction[game.Length..].Trim() : faction)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
        };
        BoxText.AddTo(hints, source, maker, banner);
        return new(product.Slug, Html.Collapsed(product.Title.Rendered, ""))
        {
            Url = product.Link,
            Manufacturer = maker,
            Sku = code.Groups[1].Value,
            ImageUrl = product.Yoast?.Pictures is [var picture, ..] ? picture.Url : null,
            // A button to order it before it is out says neither.
            Availability = Row.Stock(Button().Match(banner) is { Success: true } button ? button.Groups[1].Success : null),
            Hints = hints,
        };
    }

    private sealed record Term(int Id, string Name);

    [GeneratedRegex(@"<span class=""product-code"">\s*([^<\s]+)\s*</span>", RegexOptions.CultureInvariant)] private static partial Regex ProductCode();
    [GeneratedRegex(@"<a class=""btn btn-style[^""]*""[^>]*>\s*(?:((?:buy|order|available) now)|currently unavailable)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Button();
}

public sealed record AtomicMassProduct
{
    public required string Slug { get; init; }
    public required string Link { get; init; }
    public required Text Title { get; init; }
    public required Text Content { get; init; }
    [JsonPropertyName("yoast_head_json")]
    public Head? Yoast { get; init; }
    [JsonPropertyName("game_line")]
    public IReadOnlyList<int> GameLine { get; init; } = [];
    [JsonPropertyName("product_type")]
    public IReadOnlyList<int> ProductType { get; init; } = [];
    public IReadOnlyList<int> Faction { get; init; } = [];

    /// <summary>As HTML.</summary>
    public sealed record Text(string Rendered);

    public sealed record Head([property: JsonPropertyName("og_image")] IReadOnlyList<Picture>? Pictures);

    public sealed record Picture(string? Url);
}
