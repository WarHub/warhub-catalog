using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Corvus Belli's own shop, through the interface that its pages use. It states no barcode. A book or a boxed game is one
/// product with a choice of language, and each language has a number of its own, so each is a row.
/// </summary>
public static class CorvusBelli
{
    private const string Interface = "https://aiscbwsb6vb3xbysk57tnk3miy.appsync-api.eu-west-1.amazonaws.com/graphql";
    private const string Shop = "https://store.corvusbelli.com/en/", Pictures = "https://assets.corvusbelli.net/store/products/";

    /// <summary>What the shop's pages send for every visitor.</summary>
    private static readonly IReadOnlyDictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.Ordinal) { ["x-api-key"] = "da2-xxsxwilwsvhuhauw4d7e3qhocy" };

    private const string Query = """
        query products($category: ICategory!, $lang: LANG!, $filters: [INameValue], $page: Int, $sort: PRODUCT_SORT, $rating: Int) {
            products: listProducts(category: $category, lang: $lang, filters: $filters, page: $page, sort: $sort, rating: $rating) {
                products {
                    price
                    shortname
                    reference
                    outstock
                    slug
                    preorder
                    category { cat, game, type }
                    img { front { img } }
                    meta { options { group, option, outstock, reference } }
                }
                pages
            }
        }
        """;

    /// <param name="Sections">The parts of the shop's menu to read. A product in two of them belongs to the first.</param>
    public sealed record Options(string Manufacturer, IReadOnlyList<Section> Sections) : IJsonOnDeserialized
    {
        /// <summary>A pattern for the numbers of other makers' goods.</summary>
        public string? NotOurs { get; init; }

        void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(NotOurs);
    }

    /// <param name="As">What the ids of its rows begin with.</param>
    /// <param name="Type">What the interface calls it, with <see cref="Game"/>.</param>
    public sealed record Section(string As, string Type)
    {
        public string? Game { get; init; }
        /// <summary>The game of its products, if all have one.</summary>
        public string? GameSystem { get; init; }
    }

    /// <summary>One thing that a product's page sells.</summary>
    /// <param name="Language">Null when there is no choice.</param>
    /// <param name="IsMain">The one that keeps the id of the product.</param>
    public sealed record Edition(string? Number, string? Language, bool IsMain, bool IsSoldOut);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var found = new List<(Section Section, CorvusProduct Product)>();
        foreach (var section in options.Sections) found.AddRange((await List(run.Site, section, stop)).Select(product => (section, product)));
        var products = found.Where(entry => entry.Product.Id.Length > 0).DistinctBy(entry => entry.Product.Id, StringComparer.Ordinal).ToList();

        var counts = new Tally { ["products_seen"] = products.Count };
        var offers = products.SelectMany(entry => entry.Product.Languages).CountBy(language => language.Number, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var games = options.Sections.Select(section => section.GameSystem).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var rows = new List<Row>();
        foreach (var (section, product) in products)
            if (product.Name.Length == 0) counts["skipped_missing_name"]++;
            else if (options.NotOurs is { } others && DataPattern.Find(others).IsMatch(product.Number)) counts["skipped_not_ours"]++;
            else rows.AddRange(Editions(product, offers).Select(edition => ToRow(product, edition, section, games, maker)));
        return new(rows, Full: true) { Counts = counts };
    }

    private static async Task<IReadOnlyList<CorvusProduct>> List(SiteClient site, Section section, CancellationToken stop)
    {
        var category = new Dictionary<string, string>(StringComparer.Ordinal) { ["type"] = section.Type };
        if (section.Game is { } game) category["game"] = game;
        var products = new List<CorvusProduct>();
        for (var page = 1; ; page++)
        {
            var answer = await site.PostJson<Answer>(Interface, new { query = Query, variables = new { category, lang = "en", filters = Array.Empty<string>(), page } }, stop, Headers);
            var part = answer.Data?.Products;
            products.AddRange(part?.Products ?? []);
            if (part?.Products is not { Count: > 0 } || page >= part.Pages) return products;
        }
    }

    /// <param name="offers">By number, how many products offer it.</param>
    public static IReadOnlyList<Edition> Editions(CorvusProduct product, IReadOnlyDictionary<string, int> offers)
    {
        // A bundle offers the languages of the book in it, under the book's numbers. They belong to the product whose own number begins alike.
        var languages = product.Languages.Where(language => offers[language.Number] == 1 || Family(language.Number) == Family(product.Number)).ToList();
        if (languages.Count == 0) return [new(product.Number.Length > 0 ? product.Number : null, null, IsMain: true, product.Outstock == true)];
        var main = languages.Find(language => language.Option == "English") ?? languages[0];
        return [.. languages.Select(language => new Edition(language.Number, language.Option, language == main, language.Outstock == true))];
    }

    private static string Family(string number) => number.Length > 5 ? number[..5] : number;

    /// <param name="games">Those that the sections name.</param>
    public static Row ToRow(CorvusProduct product, Edition edition, Section section, IReadOnlySet<string> games, string maker)
    {
        // Its page, its picture and its game go by the product's own shelf, not by the one it was found on: some of Warcrow's bases stand on Infinity's too.
        var shelf = new[] { product.Category?.Type, product.Category?.Game, product.Category?.Cat }.Where(name => !string.IsNullOrEmpty(name)).Select(name => name!).ToList();
        var picture = Html.Trimmed(product.Img?.Front?.Img);
        return new($"{section.As}:{product.Id}{(edition.IsMain ? "" : $":{edition.Language!.ToLowerInvariant()}")}", product.Name + (edition.Language is null or "English" ? "" : $" ({edition.Language})"))
        {
            Url = $"{Shop}{string.Join('/', shelf.Append(product.Id))}",
            Manufacturer = maker,
            Sku = edition.Number,
            ImageUrl = picture is null ? null : $"{Pictures}{string.Join('/', shelf.Take(2))}/front/xl/{picture}",
            Prices = new(Eur: product.Price is > 0 ? product.Price : null),
            Availability = Row.Stock(!edition.IsSoldOut && product.Preorder != true),
            Hints = new() { ["shelf"] = string.Join(" > ", shelf), ["gameSystem"] = shelf.Take(2).LastOrDefault(games.Contains) ?? section.GameSystem },
        };
    }

    private sealed record Answer(Answer.Named? Data)
    {
        public sealed record Named(Part? Products);

        public sealed record Part(IReadOnlyList<CorvusProduct>? Products, decimal? Pages);
    }
}

public sealed record CorvusProduct
{
    public string? Slug { get; init; }
    public string? Shortname { get; init; }
    public string? Reference { get; init; }
    public decimal? Price { get; init; }
    public bool? Outstock { get; init; }
    public bool? Preorder { get; init; }
    public Shelf? Category { get; init; }
    public Views? Img { get; init; }
    public Details? Meta { get; init; }

    public string Id => Html.Trimmed(Slug) ?? "";
    public string Name => Html.Trimmed(Shortname) ?? "";
    /// <summary>The maker's number, whole: what follows the hyphen parts one product from another.</summary>
    public string Number => Html.Trimmed(Reference) ?? "";
    public IReadOnlyList<Choice> Languages => [.. (Meta?.Options ?? []).Where(choice => Html.Trimmed(choice.Group) == "lang" && choice.Number.Length > 0)];

    public sealed record Shelf(string? Type, string? Game, string? Cat);

    public sealed record Views(View? Front);

    public sealed record View(string? Img);

    public sealed record Details(IReadOnlyList<Choice>? Options);

    /// <summary>A thing to choose, such as the language: <c>lang</c>, <c>English</c>.</summary>
    public sealed record Choice(string? Group, string Option, bool? Outstock, string? Reference)
    {
        public string Number => Html.Trimmed(Reference) ?? "";
    }
}
