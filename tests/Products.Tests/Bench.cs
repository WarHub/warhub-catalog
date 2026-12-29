using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

/// <summary>
/// One product of the maker iron, "Box", and what the stage makes of it. The tables are written as in their files; the shops
/// are named by who they are: <c>maker</c> is the maker's own, <c>shop</c>, <c>shop2</c> and <c>shop3</c> are retailers, <c>old</c> is an archive.
/// </summary>
internal sealed class Bench
{
    public static readonly Product Found = new()
    {
        Id = "iron/1", Name = "Box", Status = Status.Current, Evidence = [],
        CategoryBasis = Basis.Unknown, GameSystemsBasis = Basis.Unknown, SettingsBasis = Basis.Unknown,
    };

    public static readonly Matches NoMatches = Read<Matches>("{joins: {}, reassignManufacturer: {}, rejectEans: {}, rejectEansByCode: {}, aliases: {}, supersessions: {}, rejectSupersessions: [], reassignCodes: {}, preferEans: {}, bundles: {}, rejectCodes: [], codeAliases: {}}");

    public string[] Tables { get; init; } = [];
    public string Lexicon { get; init; } = "[]";
    public ArmiesFile? Armies { get; init; }
    public Mapping Words { get; init; } = new();
    public Paint[] Paints { get; init; } = [];
    public string Overrides { get; init; } = "{}";
    public List<Listing> Rows { get; init; } = [];

    public Taxonomy Taxonomy => new(new Dictionary<string, Maker>(StringComparer.Ordinal) { ["iron"] = Read<Maker>("{slug: iron, name: Iron, codePattern: '[0-9]{4}', editions: {'60': {language: en}, '04': {language: de, of: '60'}, '56': {of: '99'}, '99': {}}, numberedApart: '[0-9]{2}8[0-9]', vendorNames: []}") })
    {
        Games = Read<GamesFile>("""
            gameSystems:
              - {slug: arena, label: Arena, setting: future}
              - {slug: sieges, label: Sieges, setting: past}
              - {slug: duel, label: The Duel, setting: past}
              - {slug: chess, label: Chess, settingless: true}
              - {slug: other, label: Other Games, catchAll: true}
            """).GameSystems.ToDictionary(game => game.Slug, StringComparer.Ordinal),
        Factions = Labels.ToDictionary(StringComparer.Ordinal),
        Languages = Read<LanguagesFile>("languages: [{slug: en, label: English, words: [English, ENG]}, {slug: de, label: German, words: [German, Deutsch, DEU]}]").Languages.ToDictionary(language => language.Slug, StringComparer.Ordinal),
        Words = new() { SchemaVersion = 1, Categories = [], Roles = [], Packaging = Read<Word[]>("[{slug: single, label: Single, status: frozen, definition: x}, {slug: old-box, label: Box, status: frozen, mapsTo: set, definition: x}, {slug: box, label: Box, status: frozen, definition: x}]") },
        Lexicon = new("", Read<LexiconEntry[]>(Lexicon)),
        Mappings = new Dictionary<string, Mapping>(StringComparer.Ordinal) { ["maker"] = Words },
        Tables = Tables.Select(table => Read<RuleTable>($"reason: x\n{table}")).ToDictionary(table => table.About, StringComparer.Ordinal),
        Armies = Armies is null ? new Dictionary<string, ArmiesFile>(StringComparer.Ordinal) : new Dictionary<string, ArmiesFile>(StringComparer.Ordinal) { ["iron"] = Armies },
    };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["knights"] = "Knights", ["red-knights"] = "Red Knights", ["blue-knights"] = "Blue Knights", ["blue-guard"] = "Blue Guard", ["king-s-guard"] = "King's Guard", ["undead"] = "Undead", ["mummies"] = "Mummies", ["elves"] = "Elves", ["crusade"] = "Crusade", ["engines"] = "Engines",
    };

    public static T Read<T>(string yaml) => Yaml.Parse<T>(yaml, "test");

    public static Listing Row(string source, string hints = "{}", string name = "Box", string id = "1", string? defaults = null) => new()
    {
        Source = new()
        {
            Id = source, Strategy = "none", DefaultHints = Read<Dictionary<string, string>>(defaults ?? "{}"),
            Kind = source switch { "maker" => SourceKind.Manufacturer, "old" => SourceKind.Archive, "legacy" => SourceKind.Curated, _ => SourceKind.Retailer },
        },
        Name = name,
        Maker = "iron",
        Stated = new() { Key = $"{source}:{id}", Name = name, Archived = false, Extractor = "x", FirstSeen = new(2026, 1, 1), LastSeen = new(2026, 1, 1), MissStreak = 0, Hints = Read<Hints>(hints) },
    };

    public static Paint Paint(string ean, Role role, int? volume = null) => new()
    {
        Id = $"p/{ean}", Name = "Red", Ean = ean, Role = role, Status = Status.Current, FirstSeen = new(2026, 1, 1),
        Details = new() { Set = "Base", VolumeMl = volume, Hex = "", Type = "base" },
    };

    public Decided Decide(Product? found = null)
    {
        var product = found ?? Found;
        var (products, report) = Run(product);
        return new(products[0], [.. report.Conflicts.Select(conflict => $"{conflict.Type}: {conflict.Detail}")]);
    }

    public (IReadOnlyList<Product> Products, CategorizeReport Report) Run(Product product) =>
        Categorize.Apply([product], [new(product.Id, [.. Rows.OrderBy(row => row.Speaker).ThenBy(row => row.Stated.Key, StringComparer.Ordinal)])],
            Taxonomy, new PaintIndex(Paints), Read<ProductOverrides>($"{{retract: [], products: {Overrides}}}"));
}

internal sealed record Decided(Product Product, IReadOnlyList<string> Conflicts)
{
    public string Games => $"{string.Join('+', Product.GameSystems)} {Product.GameSystemsBasis}";
    public string Settings => $"{string.Join('+', Product.Settings)} {Product.SettingsBasis}";
}
