using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

/// <summary>
/// A catalog of a few rows. The makers are <c>iron</c>, whose codes look like IW-123, or IRON, and <c>oak</c>, which has none; the
/// key of a row names one of the sources below. What a test does not decide is empty.
/// </summary>
internal sealed class Small
{
    private static readonly string[] EmptyMatches =
    [
        "joins: {}", "reassignManufacturer: {}", "rejectEans: {}", "rejectEansByCode: {}", "aliases: {}", "supersessions: {}", "rejectSupersessions: []", "reassignCodes: {}", "preferEans: {}", "bundles: {}", "rejectCodes: []",
        "codeAliases: {}",
    ];

    private readonly Review review = new();
    private IReadOnlyList<Product>? products;

    /// <summary>By id. A test gives one of them the property that it is about.</summary>
    public Dictionary<string, Source> Sources { get; } = new[]
    {
        New("person", SourceKind.Curated), New("maker", SourceKind.Manufacturer) with { Makes = ["iron"] }, New("shop", SourceKind.Retailer), New("store", SourceKind.Retailer),
        New("archive", SourceKind.Archive), New("numbers", SourceKind.BarcodeDb), New("paints", SourceKind.Manufacturer) with { Catalog = Core.Catalog.Paints },
    }.ToDictionary(source => source.Id, StringComparer.Ordinal);

    public required IReadOnlyList<Observation> Rows { get; init; }
    /// <summary>The parts of <c>matches.yaml</c> that are not empty.</summary>
    public string Matches { get; init; } = "";
    public string Overrides { get; init; } = "products: {}";
    public string Contents { get; init; } = "{}";
    public string Retract { get; init; } = "[]";
    public string Retained { get; init; } = "{}";
    public string Guesses { get; init; } = "{}";
    /// <summary>What <c>iron</c> has besides its code pattern.</summary>
    public string Iron { get; init; } = "";

    public IReadOnlyList<Product> Products => products ??= Made();

    public Product this[string id] => Products.Single(product => product.Id == id);

    /// <summary>The only one.</summary>
    public Product Product => Products.Single();

    /// <summary>Each product with the keys of its rows.</summary>
    public IReadOnlyList<string> Groups => [.. Products.Select(product => $"{product.Id}: {string.Join(' ', product.Evidence)}")];

    /// <summary>The ids of what stands in <c>conflicts.yaml</c>, in its order.</summary>
    public IReadOnlyList<string?> Conflicts { get { _ = Products; return [.. review.Conflicts.Select(remark => remark.Entity)]; } }

    /// <summary>What was said to people, as it stands in the two files.</summary>
    public IReadOnlyList<string> Remarks
    {
        get
        {
            _ = Products;
            return [.. review.Conflicts.Concat(review.Rehomed).Select(remark => JsonSerializer.Serialize(remark, Json.Strict).Replace('"', '\'')).Order(StringComparer.Ordinal)];
        }
    }

    public IReadOnlyList<Problem> Notices { get { _ = Products; return review.Notices; } }

    /// <summary>A barcode with its check digit, one for each number.</summary>
    public static string Ean(int number)
    {
        var digits = $"9900000{number:00000}";
        return digits + ((10 - digits.Select((digit, place) => (digit - '0') * (place % 2 == 0 ? 1 : 3)).Sum() % 10) % 10);
    }

    public static Observation Row(string key, string name, string? sku = null, string? ean = null, string? maker = "iron", string hints = "{}", string seen = "2020-01-01/2020-12-31") => new()
    {
        Key = key, Name = name, Sku = sku, Ean = ean, Manufacturer = maker, Hints = Yaml.Parse<Hints>(hints, "hints"), Extractor = "test/1", Archived = key.StartsWith("archive:", StringComparison.Ordinal),
        MissStreak = 0, FirstSeen = DateOnly.ParseExact(seen.Split('/')[0], "yyyy-MM-dd"), LastSeen = DateOnly.ParseExact(seen.Split('/')[1], "yyyy-MM-dd"),
    };

    private static Source New(string id, SourceKind kind) => new() { Id = id, Kind = kind, Strategy = "none" };

    private IReadOnlyList<Product> Made()
    {
        var evidence = Rows.GroupBy(row => row.SourceId, StringComparer.Ordinal).ToDictionary(rows => rows.Key, IReadOnlyList<Observation> (rows) => [.. rows], StringComparer.Ordinal);
        var matches = Yaml.Parse<Matches>(string.Join('\n', EmptyMatches.Where(line => !$"\n{Matches}".Contains($"\n{line.Split(':')[0]}:", StringComparison.Ordinal)).Append(Matches)), "matches.yaml");
        var makers = Yaml.Parse<MakersFile>($$"""
            manufacturers:
              - {slug: iron, name: Iron Works, codePattern: 'IW-\d{3}[A-Z]?|IRON', vendorNames: [Ironworks], {{Iron}}}
              - {slug: oak, name: Oak, vendorNames: []}
            """, "manufacturers.yaml").Manufacturers;
        var taxonomy = new Taxonomy(makers.ToDictionary(maker => maker.Slug, StringComparer.Ordinal))
        {
            Games = ((string[])["war", "guessed", "other"]).ToDictionary(slug => slug, slug => new Game(slug, slug), StringComparer.Ordinal),
            Factions = new Dictionary<string, string>(StringComparer.Ordinal) { ["elves"] = "Elves", ["orcs"] = "Orcs" },
            Words = Yaml.Parse<CategoriesFile>("""
                schemaVersion: 1
                categories: [{slug: miniatures, label: M, status: current, definition: M}, {slug: paint-set, label: P, status: current, definition: P}]
                packaging: [{slug: box, label: B, status: current, definition: B}]
                roles: []
                """, "categories.yaml"),
            Mappings = new Dictionary<string, Mapping>(StringComparer.Ordinal) { ["shop"] = new() { GameSystem = new Dictionary<string, string>(StringComparer.Ordinal) { ["WAR"] = "war" } } },
        };
        var decisions = new Decisions(
            matches, Yaml.Parse<ProductOverrides>($"retract: {Retract}\n{Overrides}", "overrides.yaml"),
            Yaml.Parse<Dictionary<string, IReadOnlyList<BoxItem>>>(Contents, "set-contents.yaml"), Yaml.Parse<RetainedEans>($"retained: {Retained}", "retained-eans.yaml"),
            Yaml.Parse<Dictionary<string, Classification>>(Guesses, "guesses.yaml"), taxonomy);
        return ProductRecords.Fill(Join.Run(Listings.Of(evidence, Sources, matches, taxonomy, review), matches, taxonomy, review), decisions, review);
    }
}
