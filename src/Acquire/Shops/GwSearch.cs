using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Games Workshop's shop, through the search that its own pages use. An answer has everything about a product but its barcode.</summary>
public static class GwSearch
{
    /// <summary>Where the search takes its questions, and what it calls the list of the products.</summary>
    public const string Index = "https://m5ziqznq2h-dsn.algolia.net/1/indexes/", Products = "prod-lazarus-product-en-gb";
    private const string Shop = "https://www.warhammer.com";
    private const string GameOf = "GameSystemsRoot.lvl0", Miniatures = "productType:miniatureKit";

    /// <summary>One question to the list of the shop's products.</summary>
    public const string Address = $"{Index}{Products}/query";

    /// <summary>What the shop's pages send for every visitor. The key may only search.</summary>
    public static IReadOnlyDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["x-algolia-application-id"] = "M5ZIQZNQ2H",
        ["x-algolia-api-key"] = "92c6a8254f9d34362df8e6d96475e5d8",
    };

    public sealed record Options(string Manufacturer);

    /// <summary>Game by game, because the search shows nobody more than 1,000 products of one question.</summary>
    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var maker = run.Maker(run.Scope<Options>().Manufacturer);
        var games = await run.Site.PostJson<Answer>(Address, new { query = "", hitsPerPage = 0, page = 0, filters = Miniatures, facets = new[] { GameOf } }, stop, Headers);
        var counts = new Tally { ["reported_nbhits"] = games.NbHits };
        var hits = new List<GwHit>();
        foreach (var game in games.Facets?.GetValueOrDefault(GameOf)?.Keys.Order(StringComparer.Ordinal).AsEnumerable() ?? [])
        {
            Answer answer;
            var page = 0;
            do
            {
                answer = await run.Site.PostJson<Answer>(Address, new { query = "", hitsPerPage = 100, page, filters = Miniatures, facetFilters = new[] { new[] { $"{GameOf}:{game}" } } }, stop, Headers);
                hits.AddRange(answer.Hits);
            }
            while (answer.Hits.Count > 0 && ++page < answer.NbPages);
            if (answer.NbHits > 1000) counts["slices_over_pagination_cap"]++;
        }
        var mapping = run.Data.Taxonomy.MappingOf(run.Source.Id);
        var rows = hits.Where(hit => !string.IsNullOrWhiteSpace(hit.Name)).Select(hit => ToRow(hit, maker, mapping, run.Source)).ToList();
        counts["products_seen"] = hits.DistinctBy(hit => hit.ObjectId, StringComparer.Ordinal).Count();
        counts["skipped_missing_name"] = hits.Count - rows.Count;
        return new(rows, Full: counts["slices_over_pagination_cap"] == 0) { Counts = counts };
    }

    public static Row ToRow(GwHit hit, string maker, Mapping mapping, Source source)
    {
        var levels = new[] { "lvl0", "lvl1", "lvl2", "lvl3" }.Where(level => hit.Shelves?.GetValueOrDefault(level) is { Count: > 0 })
            .ToDictionary(level => level, level => hit.Shelves![level].Order(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
        var game = hit.Shelves?.GetValueOrDefault("lvl0") is [var first, ..] ? first : "";
        var hints = new Hints
        {
            // Every shelf, word for word: which army they make it is decided from the evidence, for a product may be on every chapter's.
            ["gameSystem"] = mapping.GameSystem.GetValueOrDefault(game),
            ["hierarchy"] = levels.Count > 0 ? Hint.Of(levels) : default,
            ["material"] = hit.Material?.ToArray(),
        };
        BoxText.AddTo(hints, source, maker, hit.Description);
        return new(hit.ObjectId, hit.Name!)
        {
            Url = string.IsNullOrEmpty(hit.Slug) ? null : $"{Shop}/en-GB/shop/{hit.Slug}",
            Manufacturer = maker,
            Sku = CodeIn(string.IsNullOrEmpty(hit.Sku) ? hit.ObjectId : hit.Sku),
            ImageUrl = hit.Images is [{ Length: > 0 } picture, ..] ? Shop + picture : null,
            Availability = Row.Stock(hit.IsInStock),
            Prices = new(Gbp: hit.Price),
            Hints = hints,
        };
    }

    /// <summary>The maker's code is what follows the shop's own number: "P-123456-99100000001".</summary>
    private static string? CodeIn(string number) => number.LastIndexOf("-", StringComparison.Ordinal) is > 0 and var dash && dash < number.Length - 1 ? number[(dash + 1)..] : null;

    /// <param name="Facets">By field, how many products each value has.</param>
    private sealed record Answer(int NbHits, int NbPages, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>? Facets)
    {
        public IReadOnlyList<GwHit> Hits { get; init; } = [];
    }
}

/// <summary>A product as the search shows it.</summary>
public sealed record GwHit
{
    [JsonPropertyName("objectID")]
    public required string ObjectId { get; init; }
    public string? Name { get; init; }
    public string? Sku { get; init; }
    public string? Slug { get; init; }
    public decimal? Price { get; init; }
    public bool? IsInStock { get; init; }
    public IReadOnlyList<string>? Images { get; init; }
    public string? Description { get; init; }
    /// <summary>"Plastic", "15+ Resin".</summary>
    public IReadOnlyList<string>? Material { get; init; }
    /// <summary>By level, the shelves it is on: "Warhammer 40,000 &gt; Space Marines" is one of the second level.</summary>
    [JsonPropertyName("GameSystemsRoot")]
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Shelves { get; init; }
}
