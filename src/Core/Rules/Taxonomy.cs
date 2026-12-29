using System.Collections.ObjectModel;

namespace WarHub.Catalog.Core;

/// <summary>The words of the catalog: makers, games, settings, armies and kinds of product, and the tables that decide them.</summary>
public sealed class Taxonomy(IReadOnlyDictionary<string, Maker> makers)
{
    private readonly Dictionary<string, string> vendors = Vendors(makers.Values);

    public IReadOnlyDictionary<string, Maker> Makers { get; } = makers;
    public MakerCodes Codes { get; } = new(makers);
    public IReadOnlyDictionary<string, Game> Games { get; init; } = ReadOnlyDictionary<string, Game>.Empty;
    /// <summary>By slug, the label.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>By slug, the label.</summary>
    public IReadOnlyDictionary<string, string> Factions { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>By slug.</summary>
    public IReadOnlyDictionary<string, Language> Languages { get; init; } = ReadOnlyDictionary<string, Language>.Empty;
    public CategoriesFile Words { get; init; } = new() { SchemaVersion = 1, Categories = [], Packaging = [], Roles = [] };
    public Lexicon Lexicon { get; init; } = new("", []);
    /// <summary>By the source or maker they are about.</summary>
    public IReadOnlyDictionary<string, RuleTable> Tables { get; init; } = ReadOnlyDictionary<string, RuleTable>.Empty;
    /// <summary>By source.</summary>
    public IReadOnlyDictionary<string, Mapping> Mappings { get; init; } = ReadOnlyDictionary<string, Mapping>.Empty;
    /// <summary>By maker.</summary>
    public IReadOnlyDictionary<string, ArmiesFile> Armies { get; init; } = ReadOnlyDictionary<string, ArmiesFile>.Empty;

    /// <summary>The maker that shops list under this name. Case does not count.</summary>
    public string? MakerOfVendor(string vendor) => vendors.GetValueOrDefault(vendor);

    /// <summary>The maker whose company number the barcode begins with.</summary>
    public string? MakerOfBarcode(string digits) =>
        Makers.Values.Where(maker => maker.Gs1Prefixes.Any(prefix => digits.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(maker => maker.Slug).Order(StringComparer.Ordinal).FirstOrDefault();

    /// <summary>The army, or null when we have none of that name. The first import wrote "general" where it knew none.</summary>
    public string? KnownFaction(string? slug) => slug is not null && Factions.ContainsKey(slug) ? slug : null;

    public IReadOnlyList<string> SettingsOf(IEnumerable<string> games) =>
        [.. games.Select(game => Games[game].Setting).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    public IReadOnlyList<string> SettingsOf(Product product) => product.SettingsBasis is null ? SettingsOf(product.GameSystems) : product.Settings;

    public RuleTable? TableOf(string sourceOrMaker) => Tables.GetValueOrDefault(sourceOrMaker);

    /// <summary>Empty for a source without one.</summary>
    public Mapping MappingOf(string source) => Mappings.GetValueOrDefault(source) ?? new();

    private static Dictionary<string, string> Vendors(IEnumerable<Maker> makers)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var maker in makers)
            foreach (var vendor in maker.VendorNames.Prepend(maker.Name))
                if (!owners.TryAdd(vendor, maker.Slug) && owners[vendor] != maker.Slug)
                    throw new DataException($"data/{DataFolder.MakersFile}", null, $"'{vendor}' is a name of {owners[vendor]} and of {maker.Slug}");
        return owners;
    }
}
