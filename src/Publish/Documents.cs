using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

/// <summary>
/// A published JSON document. All kinds have one head, and after it what is theirs; what a kind does not have is null and
/// left out. The fields stand in the order of the file. The schema of a kind says what it must have.
/// </summary>
public sealed record Document
{
    [JsonIgnore] public string Path { get; init; } = "";
    [JsonIgnore] public int Records => Total ?? Products?.Count ?? Paints?.Count ?? Barcodes?.Count ?? Sets?.Count ?? 0;

    public string SchemaVersion => Documents.SchemaVersion;
    public required string Kind { get; init; }
    public required string Version { get; init; }
    public required string GeneratedAt { get; init; }
    public string? GitCommit { get; init; }

    public Partition? Partition { get; init; }
    public PublishedBrand? Brand { get; init; }
    public IReadOnlyDictionary<string, int>? Counts { get; init; }
    public Origin? Source { get; init; }
    public IReadOnlyList<PublishedBrand>? Brands { get; init; }
    public IReadOnlyList<PublishedProduct>? Products { get; init; }
    public IReadOnlyList<PublishedPaint>? Paints { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<Holder>>? Barcodes { get; init; }
    public IReadOnlyDictionary<string, PublishedSet>? Sets { get; init; }

    public string? PartitionType { get; init; }
    public int? Total { get; init; }
    public IReadOnlyList<IndexEntry>? Partitions { get; init; }
    public IReadOnlyList<LabelledKey>? Settings { get; init; }
}

/// <summary>The part of a catalog that a document holds: the products of a game, or the paints of a brand.</summary>
public sealed record Partition(string Type, string Key, string Label);

public sealed record Origin(string Repo, ReleasePage? Release, string? PageUrl);

public sealed record ReleasePage(string Tag, string Url);

/// <summary>One partition in an index. A game has a setting; a brand has a life.</summary>
public sealed record IndexEntry(string Key, string Label, int Records, string File, string? Setting = null, int? Rank = null, string? Website = null,
    MadeFor? MadeFor = null, IReadOnlyList<Hobby>? Hobbies = null, string? Status = null, DateOnly? RenamedOn = null,
    string? SucceededBy = null, IReadOnlyList<string>? Predecessors = null);

public sealed record LabelledKey(string Key, string Label);

/// <summary>The document that readers fetch first: what there is, how large it is, and its hash.</summary>
public sealed record Manifest(string SchemaVersion, string Kind, string Version, string GeneratedAt, string? GitCommit, Origin Source,
    IReadOnlyDictionary<string, int> Counts, IReadOnlyList<ManifestEntry> Files);

public sealed record ManifestEntry(string Path, string Kind, string? Partition, int? Records, int Bytes, string Sha256);

public static class Documents
{
    /// <summary>It changes only when a reader has to: a field that goes, or gets another name, type or meaning. Readers refuse one they do not know.</summary>
    public const string SchemaVersion = "1.1";

    /// <summary>One line; every character that is not ASCII, and the few that mean something in HTML, as \uXXXX.</summary>
    public static JsonSerializerOptions Json { get; } = new(Core.Json.Strict) { Encoder = JavaScriptEncoder.Default };

    /// <summary>In the order of the manifest.</summary>
    public static IReadOnlyList<Document> Of(PublishedCatalog catalog, Provenance provenance)
    {
        const string OfGame = "gameSystem", OfBrand = "brand";

        Document New(string path, string kind) => new()
        {
            Path = path,
            Kind = kind,
            Version = provenance.Version,
            GeneratedAt = provenance.GeneratedAt,
            GitCommit = provenance.GitCommit,
            Source = OriginOf(provenance, path),
        };
        Document Index(string path, string kind, string type, int total, IEnumerable<IndexEntry> partitions) =>
            New(path, kind) with { GitCommit = null, Source = null, PartitionType = type, Total = total, Partitions = [.. partitions] };
        string GameFile(Game game) => $"products/by-system/{game.Slug}.json";
        string BrandFile(PublishedBrand brand) => $"paints/by-brand/{brand.Key}.json";

        return
        [
            New("products.json", "product-catalog") with
            {
                Counts = Counts(("products", catalog.Products.Count), ("currentProducts", Current(catalog.Products)), ("gameSystems", catalog.Games.Count)),
                Products = catalog.Products,
            },
            .. catalog.Games.Select(part => New(GameFile(part.Game), "product-catalog-partition") with
            {
                Partition = new(OfGame, part.Game.Slug, part.Game.Label),
                Counts = Counts(("products", part.Products.Count), ("currentProducts", Current(part.Products))),
                Products = part.Products,
            }),
            Index("products/index.json", "product-index", OfGame, catalog.Products.Count,
                catalog.Games.Select(part => new IndexEntry(part.Game.Slug, part.Game.Label, part.Products.Count, GameFile(part.Game), part.Game.Setting))) with
            {
                Settings = catalog.Settings,
            },
            New("paints.json", "paint-catalog") with
            {
                Counts = Counts(("paints", catalog.Paints.Count), ("brands", catalog.Brands.Count)),
                Brands = [.. catalog.Brands.Select(part => part.Brand)],
                Paints = catalog.Paints,
            },
            .. catalog.Brands.Select(part => New(BrandFile(part.Brand), "paint-catalog-partition") with
            {
                Partition = new(OfBrand, part.Brand.Key, part.Brand.Label),
                Brand = part.Brand,
                Counts = Counts(("paints", part.Paints.Count)),
                Paints = part.Paints,
            }),
            Index("paints/index.json", "paint-index", OfBrand, catalog.Paints.Count,
                catalog.Brands.Select(part => new IndexEntry(part.Brand.Key, part.Brand.Label, part.Paints.Count, BrandFile(part.Brand), Rank: part.Brand.Rank, Website: part.Brand.Website,
                    MadeFor: part.Brand.MadeFor, Hobbies: part.Brand.Hobbies, Status: part.Brand.Status,
                    RenamedOn: part.Brand.RenamedOn, SucceededBy: part.Brand.SucceededBy, Predecessors: part.Brand.Predecessors))),
            New("barcodes.json", "barcode-index") with { Counts = catalog.Barcodes.Counts, Barcodes = catalog.Barcodes.Holders },
            New("set-contents.json", "set-contents") with { Counts = CountsOf(catalog.Sets), Sets = catalog.Sets },
        ];
    }

    public static Manifest ManifestOf(PublishedCatalog catalog, IEnumerable<ManifestEntry> files, Provenance provenance) => new(
        SchemaVersion, "manifest", provenance.Version, provenance.GeneratedAt, provenance.GitCommit, OriginOf(provenance, null),
        Counts(("products", catalog.Products.Count), ("paints", catalog.Paints.Count), ("barcodes", catalog.Barcodes.Holders.Count),
            ("crossCatalogBarcodes", catalog.Barcodes.InBoth), ("sets", catalog.Sets.Count), ("setMembers", catalog.Sets.Values.Sum(set => set.Members.Count))),
        [.. files]);

    private static Origin OriginOf(Provenance provenance, string? path) => new(
        provenance.Repo,
        provenance.ReleaseTag is { } tag ? new(tag, $"https://github.com/{provenance.Repo}/releases/tag/{tag}") : null,
        provenance.PageBaseUrl is { } page && path is not null ? $"{page}/{path}" : provenance.PageBaseUrl);

    private static Dictionary<string, int> CountsOf(IReadOnlyDictionary<string, PublishedSet> sets)
    {
        var (members, unresolved) = (sets.Values.SelectMany(set => set.Members).ToList(), sets.Values.Sum(set => set.Unresolved.Count));
        return Counts(("sets", sets.Count), ("refs", members.Count + unresolved), ("members", members.Count), ("paints", members.DistinctBy(member => member.PaintId, StringComparer.Ordinal).Count()),
            ("unresolved", unresolved), ("unresolvedAtPublish", 0)); // None since the sets are made with the release, but the format has it.
    }

    private static int Current(IEnumerable<PublishedProduct> products) => products.Count(product => product.SupersededBy is null);

    private static Dictionary<string, int> Counts(params IEnumerable<(string Name, int Count)> counts) =>
        counts.ToDictionary(count => count.Name, count => count.Count, StringComparer.Ordinal);
}
