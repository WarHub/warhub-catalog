using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>
/// What Games Workshop and shops say of a few pots, and the roster that comes of it. Every code and barcode is made up. What a
/// test does not say is empty, but for a box of dice in the trade files.
/// </summary>
internal sealed class SmallRoster
{
    public Observation[] Trade { get; init; } = [];
    public RegisterEvent[] Register { get; init; } = [];
    /// <summary>The pages of Games Workshop's shop.</summary>
    public Observation[] Shop { get; init; } = [];
    public Observation[] FormerShop { get; init; } = [];
    /// <summary>What a person read of the old pots.</summary>
    public PrintedRange[] OldPots { get; init; } = [];
    public Observation[] OtherShops { get; init; } = [];
    public StoreItem[] Shelf { get; init; } = [];
    public Dictionary<string, IReadOnlyList<string>> RejectEans { get; init; } = new(StringComparer.Ordinal);

    public RosterResult Result => field ??= GwRoster.Run(new()
    {
        Evidence = ((Observation[])[.. Trade, Row("99100099999", "BOX OF DICE", "65-01"), .. Shop, .. FormerShop, .. OtherShops]).GroupBy(row => row.SourceId, StringComparer.Ordinal)
            .ToDictionary(source => source.Key, source => (IReadOnlyList<Observation>)[.. source], StringComparer.Ordinal),
        Register = Register,
        RejectEans = RejectEans,
        Makers = new Dictionary<string, PaintMaker>(StringComparer.Ordinal) { ["citadel-colour"] = new() { Name = "Citadel Colour", Maker = "games-workshop" }, ["warhammer-colour"] = new() { Name = "Warhammer Colour", Maker = "games-workshop" } },
        OldPots = new() { Source = "former-shops", Lists = [], Ranges = OldPots },
        Shelf = new() { Stores = new Dictionary<string, StoreSnapshot>(StringComparer.Ordinal), Items = Shelf },
    });

    public IReadOnlyList<string> Refused => Result.Refused;

    /// <summary>The releases of both brands, Citadel Colour's first.</summary>
    public IReadOnlyList<Release> Releases => [.. Result.Rosters.OrderBy(roster => roster.Key, StringComparer.Ordinal).SelectMany(roster => roster.Value.Releases)];

    public Release Citadel(string key) => Result.Rosters["citadel-colour"].Releases.Single(release => release.ReleaseKey == key);

    public Release Warhammer(string key) => Result.Rosters["warhammer-colour"].Releases.Single(release => release.ReleaseKey == key);

    public static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A barcode of Games Workshop's. A higher number is a later one.</summary>
    public static string Ean(int number) => FormattableString.Invariant($"5011921500{number:00}") is var body ? body + Barcode.CheckDigit(body) : "";

    /// <summary>A row of the trade files.</summary>
    public static Observation Row(string code, string name, string? shortCode = "21-01", string? ean = null, int? ml = null, string[]? sheets = null, string? type = null, string[]? replaces = null, string? releaseDate = null, bool archived = false) =>
        Seen($"mfr-gw-trade:{code}", name, code, ean, new()
        {
            ["sscCode"] = shortCode, ["volumeMl"] = ml, ["sheets"] = sheets, ["tradeType"] = type, ["releaseDate"] = releaseDate,
            ["supersedes"] = replaces is null ? default : Hint.Of(replaces.Select(old => new { productCode = old }).ToList()),
        }) with { Archived = archived };

    public static RegisterEvent Inserted(string day, string code, string text = "BASE: RED (12ML)", string shortCode = "21-01") =>
        new() { Event = RegisterEventKind.Insert, Date = Day(day), UnitCode = code, Description = text, Ssc = shortCode, Workbook = "test.xlsx" };

    public static RegisterEvent Deleted(string day, string code, string text = "BASE: RED (12ML)", string shortCode = "21-01") =>
        Inserted(day, code, text, shortCode) with { Event = RegisterEventKind.Delete };

    public static RegisterEvent Recoded(string day, string old, string code, string text = "BASE: RED (12ML)", string shortCode = "21-01") =>
        Inserted(day, code, text, shortCode) with { Event = RegisterEventKind.Recode, OldUnitCode = old, OldSsc = shortCode };

    /// <summary>A page of Games Workshop's shop, read since 20 December. Its picture can show two other codes.</summary>
    public static Observation Page(string? code, string name, string line = "Base", int missed = 0, string? family = "Red", int? ml = null, string[]? shown = null, (string Group, int Tone)? tone = null, string? launched = null, string? image = null) =>
        Seen($"mfr-gw-webstore-paints:{code ?? name}", name, code, null, new()
        {
            ["lines"] = line.Split(" | "), ["colourFamily"] = family, ["volumeMl"] = ml, ["launchDate"] = launched, ["toneGroup"] = tone?.Group, ["tone"] = tone?.Tone,
            ["imageCodes"] = shown is null ? default : Hint.Of(new { row = shown[0], juc = shown[1] }),
        }) with { MissStreak = missed, LastSeen = Day("2026-12-24").AddDays(-missed), Url = $"https://a/{code}", ImageUrl = image };

    /// <summary>A page of the shop that Games Workshop had before.</summary>
    public static Observation FormerPage(string code, string name, string[]? shelves = null, int? ml = null, string url = "https://a/pot") =>
        Seen($"arc-gw-webstore:{name} {code} {url}", name, code, null, new() { ["shelves"] = shelves, ["volumeMl"] = ml }) with { Url = url };

    /// <summary>A range that a person read, with a code and a name for each pot.</summary>
    public static PrintedRange Read(string set, int? ml, params (string? Code, string Name)[] pots) =>
        new() { Set = set, VolumeMl = ml, Paints = [.. pots.Select(pot => new PrintedPaint { Code = pot.Code, Name = pot.Name })] };

    /// <summary>A row of another shop.</summary>
    public static Observation Sold(string shop, string name, string? ean, string? sku = null) => Seen($"{shop}:{name}", name, sku, ean, new());

    private static Observation Seen(string key, string name, string? sku, string? ean, Hints hints) => new()
    {
        Key = key, Name = name, Sku = sku, Ean = ean, Hints = hints, Manufacturer = "games-workshop", Extractor = "test/1", Archived = false,
        FirstSeen = Day("2026-12-20"), LastSeen = Day("2026-12-24"), MissStreak = 0,
    };
}
