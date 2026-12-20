using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Roster;

namespace WarHub.PaintCatalog.Tool.Tests.Roster;

/// <summary>
/// First contact between a roster and an archive built before it (spec #252 section 3): tiers 1a,
/// 1b, 2 and 3, each unique in both directions; the overrides.yaml <c>adopt:</c> escape hatch; and
/// the twin refusal.
/// </summary>
public class RosterAdoptionTests
{
    private static PaintRecord Rec(string name, string set, string? ean = null, string[]? extra = null,
        string? code = null, string? key = null, string? id = null) => new()
    {
        Name = name,
        Id = id ?? $"citadel-colour/{name.ToLowerInvariant().Replace(' ', '-')}",
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        Ean = ean,
        AdditionalEans = extra?.ToList(),
        ProductCode = code,
        ReleaseKey = key,
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = "" },
    };

    private static RosterRelease Rel(string key, string name, string set, string? ean = null, string[]? extra = null,
        string? code = null, params (string Code, string? Ean)[] skus) => new()
    {
        ReleaseKey = key,
        Name = name,
        NameSource = "storefront",
        Set = set,
        Status = "current",
        StatusBasis = "gw-storefront",
        Ean = ean,
        AdditionalEans = extra?.ToList(),
        ProductCode = code,
        Skus = skus.Length == 0 ? null : [.. skus.Select(s => new RosterSku { Code = s.Code, Ean = s.Ean })],
    };

    private static PaintRoster Roster(params RosterRelease[] releases) =>
        new() { Brand = "Citadel Colour", BrandSlug = "citadel-colour", Releases = [.. releases] };

    private static readonly Dictionary<string, string> NoAdoptions = [];

    private static IEnumerable<(string, int)> Counts(AdoptionResult result) => result.Adopted.Select(kv => (kv.Key, kv.Value));

    [Fact]
    public void Adopt_EachTierAdoptsWhatItAloneCanTell_AndStampsNothingButTheKey()
    {
        PaintRecord[] archive =
        [
            Rec("Abaddon Black", "Base", ean: "5011921026814"),          // 1a: its ean is a SKU's barcode
            Rec("Nuln Oil", "Shade", extra: ["5011921400012"]),          // 1b: an additional ean is the release's
            Rec("Lahmian Medium", "Technical", code: "99189956099"),     // 2: its code is a SKU's
            Rec("Mephiston Red", "Base (discontinued)"),                 // 3: name and set, the suffix aside
            Rec("Old Foundation", "Foundation"),                         // no release: carried as it is
        ];
        PaintRoster roster = Roster(
            Rel("k-black", "Abaddon Black", "Base", skus: ("99189950025", "5011921026814")),
            Rel("k-nuln", "Nuln Oil", "Shade", ean: "5011921400012"),
            Rel("k-lahmian", "Lahmian Medium", "Technical", skus: ("99189956099", null)),
            Rel("k-mephiston", "MEPHISTON  red", "Base"),
            Rel("k-new", "Brand New", "Base"));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Empty(result.Violations);
        Assert.Equal(["k-black", "k-nuln", "k-lahmian", "k-mephiston", null], result.Records.Select(r => r.ReleaseKey));
        Assert.Equal([("1a", 1), ("1b", 1), ("2", 1), ("3", 1), ("adopt", 0)], Counts(result));
        Assert.Equal(archive[0] with { ReleaseKey = "k-black" }, result.Records[0]);
        Assert.Same(archive[4], result.Records[4]);
    }

    /// <summary>
    /// Evidence that fits two candidates adopts neither, and a weaker tier gets to tell them apart:
    /// the two pots share a barcode (tier 1a cannot choose), and their codes differ (tier 2 can).
    /// </summary>
    [Fact]
    public void Adopt_TakesOnlyPairsUniqueInBothDirections_AndLetsAWeakerTierDecide()
    {
        PaintRecord[] archive =
        [
            Rec("Retributor Armour", "Base", ean: "5011921000001", code: "99189950201"),
            Rec("Retributor Armour", "Base", ean: "5011921000001", code: "99189950202", id: "citadel-colour/retributor-armour-2"),
        ];
        PaintRoster roster = Roster(
            Rel("k-1", "Retributor Armour", "Base", ean: "5011921000001", code: "99189950201"),
            Rel("k-2", "Retributor Armour", "Base", code: "99189950202"));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Empty(result.Violations);
        Assert.Equal(["k-1", "k-2"], result.Records.Select(r => r.ReleaseKey));
        Assert.Equal([("1a", 0), ("1b", 0), ("2", 2), ("3", 0), ("adopt", 0)], Counts(result));
    }

    /// <summary>
    /// A release nothing adopted, beside an unadopted archived record of the same name and set,
    /// would be one paint inserted next to itself: the run is refused until an <c>adopt:</c> entry
    /// or corrected evidence decides.
    /// </summary>
    [Fact]
    public void Adopt_RefusesAnOpenReleaseWithAnUnadoptedTwin()
    {
        PaintRecord[] archive =
        [
            Rec("Troll Slayer Orange", "Layer", code: "A"),
            Rec("Troll Slayer Orange", "Layer", code: "B", id: "citadel-colour/troll-slayer-orange-2"),
        ];

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive,
            Roster(Rel("k-tso", "Troll Slayer Orange", "Layer", code: "C")), NoAdoptions);

        Assert.Equal(2, result.Violations.Count);
        Assert.All(result.Violations, v => Assert.StartsWith(
            "citadel-colour: release 'k-tso' 'Troll Slayer Orange' [Layer] matched no archived record, but 'Troll Slayer Orange' [Layer]", v));
        Assert.All(result.Records, r => Assert.Null(r.ReleaseKey));
    }

    /// <summary>
    /// The escape hatch runs first and ties a record no evidence can (GW now spells it differently).
    /// Once adopted, the record takes GW's spelling and keeps the old one as a former name, and the
    /// entry, still naming the old spelling, has done its work.
    /// </summary>
    [Fact]
    public void Adopt_TheOverrideEscapeHatch_RunsFirst_AndIsDoneOnceAdopted()
    {
        PaintRecord[] archive = [Rec("Troll Slayer Orange", "Layer"), Rec("Abaddon Black", "Base", ean: "E1")];
        PaintRoster roster = Roster(Rel("k-tso", "Trollslayer Orange", "Layer"), Rel("k-black", "Abaddon Black", "Base", ean: "E1"));
        var adopt = new Dictionary<string, string> { ["Troll Slayer Orange|Layer"] = "k-tso" };

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, adopt);

        Assert.Empty(result.Violations);
        Assert.Equal(["k-tso", "k-black"], result.Records.Select(r => r.ReleaseKey));
        Assert.Equal([("1a", 1), ("1b", 0), ("2", 0), ("3", 0), ("adopt", 1)], Counts(result));

        PaintRecord[] nextRun = [result.Records[0] with { Name = "Trollslayer Orange", FormerNames = ["Troll Slayer Orange"] }, result.Records[1]];
        AdoptionResult again = RosterAdoption.Adopt("citadel-colour", nextRun, roster, adopt);
        Assert.Empty(again.Violations);
        Assert.Equal(0, again.Adopted.Values.Sum());
    }

    [Theory]
    [InlineData("Troll Slayer Orange|Layer", "k-missing", "the roster has no such release")]
    [InlineData("Nobody|Layer", "k-tso", "names no archived record")]
    [InlineData("Twin|Base", "k-tso", "names 2 archived records; key the entry by the record's id instead")]
    [InlineData("Keyed|Base", "k-tso", "the record already holds release 'k-keyed'")]
    [InlineData("Troll Slayer Orange|Layer", "k-held", "the release is already held by 'Holder' [Base] (citadel-colour/holder)")]
    public void Adopt_AnAdoptEntryThatCannotApply_IsAViolation(string nameAndSet, string releaseKey, string problem)
    {
        PaintRecord[] archive =
        [
            Rec("Troll Slayer Orange", "Layer"),
            Rec("Twin", "Base", code: "T1"),
            Rec("Twin", "Base", code: "T2", id: "citadel-colour/twin-2"),
            Rec("Keyed", "Base", key: "k-keyed"),
            Rec("Holder", "Base", key: "k-held"),
        ];
        PaintRoster roster = Roster(Rel("k-tso", "Trollslayer Orange", "Layer"), Rel("k-keyed", "Keyed", "Base"), Rel("k-held", "Holder", "Base"));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster,
            new Dictionary<string, string> { [nameAndSet] = releaseKey });

        Assert.Equal($"citadel-colour: overrides.yaml adopt '{nameAndSet}' -> '{releaseKey}': {problem}", Assert.Single(result.Violations));
    }

    /// <summary>
    /// Two archived records with one name and set and no barcode or code (the committed Citadel
    /// archive holds such a pair, Kommando Khaki [Foundation (discontinued)], told apart only by an
    /// upstream hex): no tier can tell them apart, and a <c>"{Name}|{Set}"</c> key names both. Their
    /// stored ids can, and once adopted the entries have done their work.
    /// </summary>
    [Fact]
    public void Adopt_AnEntryKeyedByAStoredId_TellsTwinsApart()
    {
        PaintRecord[] archive =
        [
            Rec("Kommando Khaki", "Foundation (discontinued)", id: "citadel-colour/kommando-khaki-1"),
            Rec("Kommando Khaki", "Foundation (discontinued)", id: "citadel-colour/kommando-khaki-2"),
        ];
        PaintRoster roster = Roster(Rel("k-1", "Kommando Khaki", "Foundation"), Rel("k-2", "Kommando Khaki", "Foundation"));
        var adopt = new Dictionary<string, string>
        {
            ["citadel-colour/kommando-khaki-1"] = "k-1",
            ["citadel-colour/kommando-khaki-2"] = "k-2",
        };

        Assert.Equal(4, RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions).Violations.Count);

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, adopt);

        Assert.Empty(result.Violations);
        Assert.Equal(["k-1", "k-2"], result.Records.Select(r => r.ReleaseKey));
        Assert.Equal([("1a", 0), ("1b", 0), ("2", 0), ("3", 0), ("adopt", 2)], Counts(result));

        AdoptionResult again = RosterAdoption.Adopt("citadel-colour", result.Records, roster, adopt);
        Assert.Empty(again.Violations);
        Assert.Equal(0, again.Adopted.Values.Sum());
    }

    /// <summary>Two archived records holding one release key would be one identity twice.</summary>
    [Fact]
    public void Adopt_TwoArchivedRecordsHoldingOneReleaseKey_IsAViolation()
    {
        AdoptionResult result = RosterAdoption.Adopt("citadel-colour",
            [Rec("A", "Base", key: "k"), Rec("B", "Base", key: "k")], Roster(Rel("k", "A", "Base")), NoAdoptions);

        Assert.Equal("citadel-colour: release 'k' is held by two archived records, 'A' [Base] (citadel-colour/a) and 'B' [Base] (citadel-colour/b)",
            Assert.Single(result.Violations));
    }

    [Theory]
    [InlineData("Nuln Oil", "Shade (discontinued)", "nuln oil|shade")]
    [InlineData("  Nuln   OIL ", "Shade", "nuln oil|shade")]
    [InlineData("Nuln Oil", "Shade (Discontinued)", "nuln oil|shade")]
    public void NameAndSet_NormalizesBoth_AndDropsTheDiscontinuedSuffix(string name, string set, string expected)
        => Assert.Equal(expected, RosterAdoption.NameAndSet(name, set));
}
