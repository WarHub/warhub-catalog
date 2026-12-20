using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;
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

    /// <summary>
    /// Evidence that fits two releases adopts into neither, even when no other record claims
    /// either of them: a barcode two releases carry cannot say which pot the record is.
    /// </summary>
    [Fact]
    public void Adopt_ARecordWhoseEvidenceFitsTwoReleases_IsAdoptedIntoNeither()
    {
        PaintRecord[] archive = [Rec("Leadbelcher", "Base", ean: "5011921000002")];
        PaintRoster roster = Roster(
            Rel("k-a", "Iron Warriors", "Base", ean: "5011921000002"),
            Rel("k-b", "Runefang Steel", "Base", extra: ["5011921000002"]));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Empty(result.Violations);
        Assert.Null(Assert.Single(result.Records).ReleaseKey);
        Assert.Equal(0, result.Adopted.Values.Sum());
    }

    /// <summary>
    /// GW's trade register cuts descriptions short ('AIR: SIGISMUND YELLOW CL (24ML)'), and the
    /// roster takes a trade name from it. A release nothing adopted whose name begins an unadopted
    /// record's name in the same set (or is begun by it) is that paint until an `adopt:` entry or
    /// corrected evidence says otherwise: inserting it would publish the paint twice.
    /// </summary>
    [Theory]
    [InlineData("Sigismund Yellow Cl", "Air", "Sigismund Yellow Clear", "Air")]
    [InlineData("Cryptek Armourshade", "Shade", "Cryptek Armourshade Gloss", "Shade")]
    [InlineData("Kommando Khaki Foundation", "Foundation", "Kommando Khaki", "Foundation (discontinued)")]
    public void Adopt_RefusesAnOpenReleaseWhoseNameBeginsAnUnadoptedRecordsName(
        string releaseName, string releaseSet, string archivedName, string archivedSet)
    {
        PaintRecord[] archive = [Rec(archivedName, archivedSet)];
        RosterRelease cut = Rel("k-cut", releaseName, releaseSet, code: "99189958112");
        cut.NameSource = "trade";
        PaintRoster roster = Roster(cut);

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Equal($"citadel-colour: release 'k-cut' '{releaseName}' [{releaseSet}] matched no archived record, but "
            + $"'{archivedName}' [{archivedSet}] ({archive[0].Id}) has no release key and the same set, and one of the two names "
            + "begins the other (GW's register cuts trade names short); adopt it with overrides.yaml `adopt:` "
            + "(by its id when another record shares its name and set) or correct the evidence",
            Assert.Single(result.Violations));

        // The `adopt:` entry the refusal asks for settles it.
        AdoptionResult adopted = RosterAdoption.Adopt("citadel-colour", archive, roster,
            new Dictionary<string, string> { [$"{archivedName}|{archivedSet}"] = "k-cut" });
        Assert.Empty(adopted.Violations);
        Assert.Equal("k-cut", Assert.Single(adopted.Records).ReleaseKey);
    }

    /// <summary>
    /// A name that is merely alike is no twin: neither name begins the other, so the release is a
    /// new record (an `adopt:` entry ties the two when they are one paint), and a twin in another
    /// set is no twin either.
    /// </summary>
    [Theory]
    [InlineData("Trollslayer Orange", "Layer")]
    [InlineData("Sigismund Yellow Cl", "Layer")]
    public void Adopt_ANameThatNeitherBeginsNorIsBegun_OrAnotherSet_IsNoTwin(string releaseName, string releaseSet)
    {
        PaintRecord[] archive = [Rec("Troll Slayer Orange", "Layer"), Rec("Sigismund Yellow Clear", "Air")];

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive,
            Roster(Rel("k-new", releaseName, releaseSet)), NoAdoptions);

        Assert.Empty(result.Violations);
        Assert.All(result.Records, r => Assert.Null(r.ReleaseKey));
    }

    /// <summary>
    /// The generator re-keys a release when its pot size becomes attested. The record holding the
    /// old key goes back through the tiers, its code ties it to the new key, and the run reports
    /// the re-key; it is not counted as a first-contact adoption, and no second record is made.
    /// </summary>
    [Fact]
    public void Adopt_ARecordWhoseKeyTheRosterNoLongerCarries_IsReKeyedByEvidence()
    {
        PaintRecord[] archive =
        [
            Rec("Hellion Green", "Dry", code: "99189952007", key: "gw:23-07/dry"),
            Rec("Abaddon Black", "Base", ean: "5011921026814", key: "gw:21-25/base/12ml"),
        ];
        PaintRoster roster = Roster(
            Rel("gw:23-07/dry/12ml", "Hellion Green", "Dry", code: "99189952007"),
            Rel("gw:21-25/base/12ml", "Abaddon Black", "Base", ean: "5011921026814"));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Empty(result.Violations);
        Assert.Equal(["gw:23-07/dry/12ml", "gw:21-25/base/12ml"], result.Records.Select(r => r.ReleaseKey));
        Assert.Equal(new Rekey("'Hellion Green' [Dry] (citadel-colour/hellion-green)", "gw:23-07/dry", "gw:23-07/dry/12ml", "2"),
            Assert.Single(result.Rekeyed));
        Assert.Equal(0, result.Adopted.Values.Sum());
    }

    /// <summary>
    /// A release folded into another: its code is now a SKU of a release another record holds, so
    /// no tier can tie the record holding the old key to anything. The run is refused, naming the
    /// record, the key and the held release its evidence fits, until overrides.yaml retracts it
    /// (the fold) or re-keys it by id.
    /// </summary>
    [Fact]
    public void Adopt_ARecordWhoseReleaseWasFoldedIntoAnother_IsRefused_UntilRetractedOrReKeyed()
    {
        PaintRecord[] archive =
        [
            Rec("Retributor Armour", "Spray", code: "99209999044", key: "gw:62-25-99/spray", id: "citadel-colour/retributor-armour-spray-99209999044"),
            Rec("Retributor Armour", "Spray", code: "99209999025", key: "gw:62-25/spray/400ml", id: "citadel-colour/retributor-armour-spray"),
        ];
        PaintRoster roster = Roster(
            Rel("gw:62-25/spray/400ml", "Retributor Armour", "Spray", code: "99209999025", skus: [("99209999025", null), ("99209999044", null)]));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Equal("citadel-colour: 'Retributor Armour' [Spray] (citadel-colour/retributor-armour-spray-99209999044) holds release "
            + "'gw:62-25-99/spray', which the roster no longer carries, and no barcode, code or name ties it to a release no other "
            + "record holds (its barcode, code or name fits 'gw:62-25/spray/400ml', which 'Retributor Armour' [Spray] "
            + "(citadel-colour/retributor-armour-spray) holds); re-key it with overrides.yaml `adopt:` (by its id), retract it "
            + "(`retract:` 'release:gw:62-25-99/spray') if its release was folded into another, or correct the evidence",
            Assert.Single(result.Violations));
        Assert.Equal("gw:62-25-99/spray", result.Records[0].ReleaseKey);

        // The fold, settled: overrides.yaml retracts the record by the identity it holds.
        AdoptionResult retracted = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions,
            new HashSet<string>(StringComparer.Ordinal) { "release:gw:62-25-99/spray" });
        Assert.Empty(retracted.Violations);

        // Or re-keyed by id, onto a release no record holds.
        PaintRoster split = Roster(
            Rel("gw:62-25/spray/400ml", "Retributor Armour", "Spray", code: "99209999025"),
            Rel("gw:62-25/spray/200ml", "Retributor Armour", "Spray"));
        AdoptionResult rekeyed = RosterAdoption.Adopt("citadel-colour", archive, split,
            new Dictionary<string, string> { ["citadel-colour/retributor-armour-spray-99209999044"] = "gw:62-25/spray/200ml" });
        Assert.Empty(rekeyed.Violations);
        Assert.Equal("gw:62-25/spray/200ml", rekeyed.Records[0].ReleaseKey);
        Assert.Equal(("gw:62-25-99/spray", "adopt"), (Assert.Single(rekeyed.Rekeyed).From, rekeyed.Rekeyed[0].Tier));
    }

    /// <summary>
    /// A record whose release left the roster with nothing in its place -- no release, held or
    /// open, shares its barcode, code or name -- is refused without naming any release.
    /// </summary>
    [Fact]
    public void Adopt_AStaleRecordThatNoReleaseFits_IsRefused_NamingNoRelease()
    {
        PaintRecord[] archive =
        [
            Rec("Hellion Green", "Dry", ean: "5011921999990", code: "99189952007", key: "gw:23-07/dry"),
            Rec("Abaddon Black", "Base", ean: "5011921026814", key: "gw:21-25/base/12ml"),
        ];

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive,
            Roster(Rel("gw:21-25/base/12ml", "Abaddon Black", "Base", ean: "5011921026814")), NoAdoptions);

        Assert.Equal("citadel-colour: 'Hellion Green' [Dry] (citadel-colour/hellion-green) holds release 'gw:23-07/dry', which the "
            + "roster no longer carries, and no barcode, code or name ties it to a release no other record holds; re-key it with "
            + "overrides.yaml `adopt:` (by its id), retract it (`retract:` 'release:gw:23-07/dry') if its release was folded into "
            + "another, or correct the evidence", Assert.Single(result.Violations));
    }

    /// <summary>
    /// A held release the stale record's evidence fits is named whichever test it passes: a
    /// barcode, the product code, or the name and set.
    /// </summary>
    [Theory]
    [InlineData("barcode")]
    [InlineData("additional barcode")]
    [InlineData("code")]
    [InlineData("name")]
    public void Adopt_AStaleRecordWhoseEvidenceFitsAHeldRelease_NamesIt(string fit)
    {
        PaintRecord stale = fit switch
        {
            "barcode" => Rec("Old Spray", "Spray", ean: "5011921000111", key: "gw:62-99/spray"),
            "additional barcode" => Rec("Old Spray", "Spray", extra: ["5011921000111"], key: "gw:62-99/spray"),
            "code" => Rec("Old Spray", "Spray", code: "99209999044", key: "gw:62-99/spray"),
            _ => Rec("Retributor Armour", "Spray", key: "gw:62-99/spray", id: "citadel-colour/retributor-armour-old"),
        };
        PaintRecord[] archive = [stale, Rec("Retributor Armour", "Spray", code: "99209999100", key: "gw:62-25/spray/400ml")];
        PaintRoster roster = Roster(Rel("gw:62-25/spray/400ml", "Retributor Armour", "Spray", code: "99209999100",
            ean: "5011921175390", extra: ["5011921000111"], skus: [("99209999100", null), ("99209999044", null)]));

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions);

        Assert.Contains("(its barcode, code or name fits 'gw:62-25/spray/400ml', which 'Retributor Armour' [Spray] "
            + "(citadel-colour/retributor-armour) holds)", Assert.Single(result.Violations));
    }

    /// <summary>
    /// A stale record is a twin like any other: when its name fits two releases under new keys and
    /// no evidence tells which it is, either would otherwise be inserted beside it.
    /// </summary>
    [Fact]
    public void Adopt_AStaleRecordBesideOpenReleasesOfItsName_IsATwin()
    {
        PaintRecord[] archive = [Rec("Hellion Green", "Dry", key: "gw:23-07/dry")];

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive,
            Roster(Rel("gw:23-07/dry/12ml", "Hellion Green", "Dry"), Rel("gw:23-07/dry/18ml", "Hellion Green", "Dry")), NoAdoptions);

        Assert.Equal(3, result.Violations.Count);
        Assert.StartsWith("citadel-colour: release 'gw:23-07/dry/12ml' 'Hellion Green' [Dry] matched no archived record, but "
            + "'Hellion Green' [Dry] (citadel-colour/hellion-green) holds release 'gw:23-07/dry', which the roster no longer carries, "
            + "and the same name and set", result.Violations[0]);
        Assert.StartsWith("citadel-colour: release 'gw:23-07/dry/18ml'", result.Violations[1]);
        Assert.StartsWith("citadel-colour: 'Hellion Green' [Dry] (citadel-colour/hellion-green) holds release 'gw:23-07/dry'", result.Violations[2]);
        Assert.Equal("gw:23-07/dry", Assert.Single(result.Records).ReleaseKey);
    }

    /// <summary>
    /// An `adopt:` entry names its record by the name and set it had when the entry was written.
    /// Adoption then moves the record to the release's set (here past its "(discontinued)" suffix)
    /// and may give it GW's storefront spelling; the entry has still done its work on every later
    /// run, instead of naming no record and stopping the run.
    /// </summary>
    [Theory]
    [InlineData("Commando Khaki", null)]
    [InlineData("Kommando Khaki", "Commando Khaki")]
    public void Adopt_AnEntryStaysDone_AfterAdoptionMovedTheRecordsSetOrName(string nameAfter, string? formerName)
    {
        PaintRecord[] archive = [Rec("Commando Khaki", "Foundation (discontinued)"), Rec("Abaddon Black", "Base", ean: "E1")];
        PaintRoster roster = Roster(Rel("gw:99-01/foundation/12ml", "Kommando Khaki", "Foundation"), Rel("k-black", "Abaddon Black", "Base", ean: "E1"));
        var adopt = new Dictionary<string, string> { ["Commando Khaki|Foundation (discontinued)"] = "gw:99-01/foundation/12ml" };

        AdoptionResult first = RosterAdoption.Adopt("citadel-colour", archive, roster, adopt);
        Assert.Empty(first.Violations);
        Assert.Equal(1, first.Adopted[RosterAdoption.ByOverride]);

        PaintRecord merged = first.Records[0] with
        {
            Name = nameAfter,
            FormerNames = formerName is null ? null : [formerName],
            Details = first.Records[0].Details with { Set = "Foundation" },
        };
        AdoptionResult next = RosterAdoption.Adopt("citadel-colour", [merged, first.Records[1]], roster, adopt);

        Assert.Empty(next.Violations);
        Assert.Equal(0, next.Adopted.Values.Sum());
    }

    /// <summary>
    /// The entry is done only when the record it names holds the release: an unadopted record it
    /// still names, beside a release another record of that name holds, is the conflict it was.
    /// </summary>
    [Fact]
    public void Adopt_AnEntryIsNotDone_WhileItStillNamesAnUnadoptedRecord()
    {
        PaintRecord[] archive =
        [
            Rec("Nuln Oil", "Shade (discontinued)"),
            Rec("Nuln Oil", "Shade", key: "k-nuln", id: "citadel-colour/nuln-oil-shade"),
        ];

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, Roster(Rel("k-nuln", "Nuln Oil", "Shade")),
            new Dictionary<string, string> { ["Nuln Oil|Shade (discontinued)"] = "k-nuln" });

        Assert.Equal("citadel-colour: overrides.yaml adopt 'Nuln Oil|Shade (discontinued)' -> 'k-nuln': the release is already held by "
            + "'Nuln Oil' [Shade] (citadel-colour/nuln-oil-shade)", Assert.Single(result.Violations));
    }

    /// <summary>
    /// A record overrides.yaml retracts (by the identity it has as loaded) is leaving the archive:
    /// no tier adopts it, it is nobody's twin, and an `adopt:` entry naming it is a contradiction.
    /// </summary>
    [Fact]
    public void Adopt_ARetractedRecord_IsNeitherAdoptedNorATwin()
    {
        PaintRecord[] archive = [Rec("Abaddon Black", "Base", ean: "E1"), Rec("Mephiston Red", "Base")];
        PaintRoster roster = Roster(Rel("k-black", "Abaddon Black", "Base", ean: "E1"), Rel("k-red", "Mephiston Red", "Base"));
        var retracted = new HashSet<string>(StringComparer.Ordinal)
        {
            PaintRecordAdapter.CompositeKey(archive[0]), PaintRecordAdapter.CompositeKey(archive[1]),
        };

        AdoptionResult result = RosterAdoption.Adopt("citadel-colour", archive, roster, NoAdoptions, retracted);
        Assert.Empty(result.Violations);
        Assert.All(result.Records, r => Assert.Null(r.ReleaseKey));

        AdoptionResult named = RosterAdoption.Adopt("citadel-colour", archive, roster,
            new Dictionary<string, string> { ["Mephiston Red|Base"] = "k-red" }, retracted);
        Assert.Equal("citadel-colour: overrides.yaml adopt 'Mephiston Red|Base' -> 'k-red': overrides.yaml retracts the record it names",
            Assert.Single(named.Violations));
    }
}
