using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;
using Xunit;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class PaintRecordAdapterTests
{
    private static PaintRecord R(string name = "Black", string set = "Base", string? code = "C1",
        string hex = "#000000", string status = "current", string availability = "unknown",
        int? vol = 12, string? finish = "Matte", string? ean = null, string? firstSeen = "2026-01-01") => new()
    {
        Name = name, Category = "paint", Status = status, Availability = availability,
        FirstSeen = firstSeen, ProductCode = code, Ean = ean, ImageUrl = null,
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = hex, VolumeMl = vol, Container = "pot", Type = "Base", Finish = finish },
    };

    private readonly PaintRecordAdapter _a = new();

    [Fact]
    public void IdentityKey_CombinesSetNameCodeHex_Normalized()
        => Assert.Equal("base|black|c1|#000000", _a.IdentityKey(R(name: "  Black ", set: "Base", code: "C1", hex: "#000000")));

    [Fact]
    public void IdentityKey_DistinguishesSameNameDifferentHex()
        => Assert.NotEqual(_a.IdentityKey(R(hex: "#010101", code: "A")), _a.IdentityKey(R(hex: "#000000", code: "B")));

    [Fact]
    public void Url_IsNull() => Assert.Null(_a.Url(R()));

    [Fact]
    public void Merge_UpdatesPresent_KeepsOnEmpty()
    {
        PaintRecord existing = R(ean: "111", vol: 12, finish: "Matte");
        PaintRecord fresh = R(ean: null, vol: 18, finish: null); // empty ean/finish kept; vol updated
        PaintRecord merged = _a.Merge(existing, fresh);
        Assert.Equal("111", merged.Ean);
        Assert.Equal(18, merged.Details.VolumeMl);
        Assert.Equal("Matte", merged.Details.Finish);
        Assert.Equal("2026-01-01", merged.FirstSeen); // immutable
    }

    [Fact]
    public void Merge_Role_FreshWins_SoARuleChangeReachesEveryLiveRecord()
    {
        // Derived every run: the archive said `colour` under an older rule, the classifier now
        // says `varnish`, and the record must follow -- unlike FirstSeen, which is history.
        PaintRecord merged = _a.Merge(R() with { Role = "colour" }, R() with { Role = "varnish" });
        Assert.Equal("varnish", merged.Role);

        // A fresh record carrying no role (never the tool's, but a caller's) keeps the archived one.
        Assert.Equal("colour", _a.Merge(R() with { Role = "colour" }, R()).Role);
    }

    [Fact]
    public void Merge_RebarcodingKeepsTheDisplacedBarcode()
    {
        // EAN is not part of the identity key, so a fresh harvest carrying a DIFFERENT barcode
        // lands on this same record and takes the primary slot. The barcode it displaced must be
        // retained -- a pot bought years ago has to stay resolvable by the barcode printed on it.
        PaintRecord merged = _a.Merge(R(ean: "5011921172221"), R(ean: "5011921175291"));
        Assert.Equal("5011921175291", merged.Ean);
        Assert.Equal(["5011921172221"], merged.AdditionalEans);
    }

    [Fact]
    public void Merge_ABarcodeInItsOtherSpellingIsTheSameBarcode()
    {
        // A UPC-A is archived in 13 digits like every other barcode, also where the archive or the
        // source still has its 12.
        PaintRecord merged = _a.Merge(
            R(ean: "655368313035") with { AdditionalEans = ["628504411018"] },
            R(ean: "0655368313035") with { AdditionalEans = ["655368313035"] });
        Assert.Equal("0655368313035", merged.Ean);
        Assert.Equal(["0628504411018"], merged.AdditionalEans);

        PaintRecord silent = _a.Merge(R(ean: "655368313035"), R(ean: null));
        Assert.Equal(("0655368313035", null), (silent.Ean, silent.AdditionalEans));
        Assert.Equal("45135797", _a.Merge(R(), R(ean: "45135797")).Ean);
    }

    [Fact]
    public void Merge_UnchangedBarcodeAddsNoExtras()
    {
        // The single-barcode majority must stay byte-identical: null, never an empty list.
        PaintRecord merged = _a.Merge(R(ean: "5011921172221"), R(ean: "5011921172221"));
        Assert.Equal("5011921172221", merged.Ean);
        Assert.Null(merged.AdditionalEans);
    }

    [Fact]
    public void Merge_Status_StickyDiscontinued_AgainstFreshCurrent()
    {
        PaintRecord merged = _a.Merge(R(status: "discontinued"), R(status: "current"));
        Assert.Equal("discontinued", merged.Status);
    }

    [Theory]
    [InlineData("current", "suspected-discontinued")]
    [InlineData("suspected-discontinued", "suspected-discontinued")]
    [InlineData("discontinued", "discontinued")]
    public void Merge_Status_AFreshSuspicionWins_ButNotOverAWithdrawal(string archived, string expected)
    {
        PaintRecord merged = _a.Merge(R(status: archived), R(status: "suspected-discontinued"));
        Assert.Equal(expected, merged.Status);
    }

    [Fact]
    public void Merge_Status_FreshDiscontinuedWins()
    {
        PaintRecord merged = _a.Merge(R(status: "current"), R(status: "discontinued"));
        Assert.Equal("discontinued", merged.Status);
    }

    [Fact]
    public void WithFirstSeen_StampsOnlyWhenAbsent()
    {
        Assert.False(_a.HasFirstSeen(R(firstSeen: null)));
        Assert.Equal("2026-07-07", _a.WithFirstSeen(R(firstSeen: null), "2026-07-07").FirstSeen);
        Assert.True(_a.HasFirstSeen(R(firstSeen: "2026-01-01")));
    }

    [Fact]
    public void ApplyRename_AdoptsFreshIdentityFields_KeepsHistory()
    {
        // Colour-backfill alias: an archived colour-less record renamed onto its
        // hex-carrying fresh twin must ADOPT the fresh identity fields (else the stored
        // record disagrees with the key it sits under and the alias must fire forever),
        // while history (FirstSeen) and backfills (Ean) come from the archive side.
        PaintRecord existing = R(hex: "", ean: "111", firstSeen: "2026-07-23");
        PaintRecord fresh = R(hex: "#8A8D91", ean: null, firstSeen: null);
        PaintRecord renamed = _a.ApplyRename(existing, fresh);

        Assert.Equal("#8A8D91", renamed.Details.Hex);
        Assert.Equal("111", renamed.Ean);
        Assert.Equal("2026-07-23", renamed.FirstSeen);
        Assert.Equal(_a.IdentityKey(fresh), _a.IdentityKey(renamed)); // record matches its new key
    }

    [Fact]
    public void Merge_And_ApplyRename_KeepTheStoredId()
    {
        // The point of storing an id: a match keeps it, and so does a rename that moves the
        // record onto fresh's identity -- a consumer's id survives a renamed or re-coloured paint.
        PaintRecord existing = R(hex: "") with { Id = "citadel-colour/black" };
        PaintRecord fresh = R(name: "Abaddon Black", hex: "#000000");

        Assert.Equal("citadel-colour/black", _a.Merge(existing, fresh).Id);
        Assert.Equal("citadel-colour/black", _a.ApplyRename(existing, fresh).Id);
        // ...even against a fresh record that somehow carries another one.
        Assert.Equal("citadel-colour/black", _a.Merge(existing, fresh with { Id = "citadel-colour/other" }).Id);
        // An archive record that has none yet takes nothing but what fresh offers.
        Assert.Null(_a.Merge(R(), fresh).Id);
    }

    [Fact]
    public void Merge_ReleaseFields_FreshEvidenceWins_SilenceKeeps_AndTheBasisTravelsWithTheStatus()
    {
        PaintRecord existing = R() with
        {
            ReleaseKey = "gw:21-25/base/12ml", Lineage = "gw:21-25", Introduced = "2019-01-01",
            FormerNames = ["Abbadon Black"], Skus = [new PaintSku { Code = "99189950232" }],
            StatusBasis = "gw-trade", StatusDate = "2026-01-01",
        };
        existing = existing with
        {
            Details = existing.Details with
            {
                ColourFamily = "Black", ColourGroup = "Night", Tone = 1,
                Gradient = new PaintGradient { Axis = "vertical", Stops = [new() { Pos = 0, Hex = "#000000" }, new() { Pos = 1, Hex = "#111111" }] },
            },
        };

        // A fresh record that states none of them (every classic source) keeps them all.
        PaintRecord kept = _a.Merge(existing, R());
        Assert.Equal((existing.ReleaseKey, existing.Lineage, existing.Introduced), (kept.ReleaseKey, kept.Lineage, kept.Introduced));
        Assert.Same(existing.FormerNames, kept.FormerNames);
        Assert.Same(existing.Skus, kept.Skus);
        Assert.Equal(existing.Details with { VolumeMl = kept.Details.VolumeMl }, kept.Details);
        Assert.Equal(("gw-trade", "2026-01-01"), (kept.StatusBasis, kept.StatusDate));

        // Fresh evidence wins and silence keeps (the classic merge, a fresh record with no release
        // key); the release key, like the id, is kept once set.
        PaintRecord fresher = _a.Merge(existing, R() with
        {
            Lineage = "gw:21-26", Skus = [new PaintSku { Code = "99189950289" }],
            Details = R().Details with { ColourFamily = "Grey", Tone = 2 },
        });
        Assert.Equal("gw:21-25/base/12ml", fresher.ReleaseKey);
        Assert.Equal("gw:21-26", fresher.Lineage);
        Assert.Equal("99189950289", Assert.Single(fresher.Skus!).Code);
        Assert.Equal(("Grey", 2, "Night"), (fresher.Details.ColourFamily, fresher.Details.Tone, fresher.Details.ColourGroup));

        // A fresh ROSTER record (it carries a release key) is authoritative instead, silence
        // included: MergeRelease, below. The stored key is still the one kept.
        PaintRecord released = _a.Merge(existing, R() with { ReleaseKey = "gw:other", Lineage = "gw:21-26" });
        Assert.Equal(("gw:21-25/base/12ml", "gw:21-26", null), (released.ReleaseKey, released.Lineage, released.Details.ColourGroup));

        // The basis and date describe the status that was kept: the sticky discontinuation brings
        // its own, a fresh `current` (which does not win) leaves the archived pair.
        PaintRecord ended = _a.Merge(existing, R(status: "discontinued") with { StatusBasis = "override", StatusDate = "2026-12-01" });
        Assert.Equal(("discontinued", "override", "2026-12-01"), (ended.Status, ended.StatusBasis, ended.StatusDate));
        PaintRecord stayed = _a.Merge(existing, R() with { StatusBasis = "gw-storefront" });
        Assert.Equal(("current", "gw-trade"), (stayed.Status, stayed.StatusBasis));
    }

    /// <summary>
    /// The basis travels with the hex it describes: a merge (same hex, by identity) takes a basis
    /// this run states and keeps the recorded one when the run states none; a rename that lands
    /// fresh's hex lands fresh's basis with it, null included.
    /// </summary>
    [Fact]
    public void Merge_And_ApplyRename_CarryTheHexBasisWithTheHex()
    {
        PaintRecord charted = R() with { Details = R().Details with { HexBasis = "chart" } };

        Assert.Equal("chart", _a.Merge(charted, R()).Details.HexBasis);
        Assert.Equal("override", _a.Merge(charted, R() with { Details = R().Details with { HexBasis = "override" } }).Details.HexBasis);

        PaintRecord renamed = _a.ApplyRename(charted, R(name: "Blacker", hex: "#010101"));
        Assert.Equal(("#010101", null), (renamed.Details.Hex, renamed.Details.HexBasis));
    }

    private static PaintRecord Released(string name, string key = "gw:21-25/base/12ml") => R(name: name, code: "99189950232", hex: "") with
    {
        ReleaseKey = key,
        Status = "discontinued",
        StatusBasis = "superseded",
        StatusDate = "2026-03-06",
        Lineage = "gw:21-25",
        Introduced = "2019-06-01",
        Ean = "5011921026814",
        Skus = [new PaintSku { Code = "99189950232", Ean = "5011921026814", Introduced = "2019-06-01", Withdrawn = "2026-03-06" }],
    };

    /// <summary>
    /// A roster record is the release a key names, so its identity is the key -- whatever its
    /// name, code or colour -- and the file keeps it where its composite key puts it.
    /// </summary>
    [Fact]
    public void IdentityKey_OfARosterRecord_IsItsReleaseKey_AndTheFileOrderIgnoresIt()
    {
        PaintRecord record = Released("Abaddon Black");
        Assert.Equal("release:gw:21-25/base/12ml", _a.IdentityKey(record));
        Assert.Equal(_a.IdentityKey(record), _a.IdentityKey(record with { Name = "Abaddon Black Renamed", Details = record.Details with { Hex = "#010101" } }));
        Assert.StartsWith(PaintRecordAdapter.CompositeKey(record) + "\u0001", PaintRecordAdapter.FileOrderKey(record));
        Assert.Equal("base|abaddon black|99189950232|", PaintRecordAdapter.CompositeKey(record));
    }

    /// <summary>
    /// MergeRelease (spec #252 section 3): the roster is authoritative for what it states, in both
    /// directions -- the barcodes SHRINK when one moves to another release -- and the archive keeps
    /// what the roster cannot state: the id, the first sighting, a colour, a price.
    /// </summary>
    [Fact]
    public void MergeRelease_TheRosterIsAuthoritative_AndTheArchiveKeepsWhatItCannotState()
    {
        PaintRecord existing = R(name: "Abaddon Black", code: null, hex: "#231F20", ean: "5011921026814", vol: 12) with
        {
            Id = "citadel-colour/abaddon-black",
            ReleaseKey = "gw:21-25/base/12ml",
            AdditionalEans = ["5011921187720", "5011921196371"],
            PriceGbp = 9.99m,
            ImageUrl = "https://example.invalid/old.png",
            Details = R().Details with { Hex = "#231F20", R = 35, G = 31, B = 32, HexBasis = null, ColourFamily = "Black", ColourGroup = "Old", Tone = 3 },
        };
        PaintRecord fresh = Released("Abaddon Black") with { FirstSeen = null, Details = Released("x").Details with { VolumeMl = 12, Container = "pot", Hex = "" } };

        PaintRecord merged = new PaintRecordAdapter(new Dictionary<string, string> { ["gw:21-25/base/12ml"] = NameSources.Storefront })
            .Merge(existing, fresh);

        Assert.Equal(("citadel-colour/abaddon-black", "2026-01-01"), (merged.Id, merged.FirstSeen));
        Assert.Equal(("discontinued", "superseded", "2026-03-06"), (merged.Status, merged.StatusBasis, merged.StatusDate));
        Assert.Equal(("gw:21-25", "2019-06-01", "99189950232"), (merged.Lineage, merged.Introduced, merged.ProductCode));
        // The two regional barcodes moved to the relabel's release: the roster no longer lists them.
        Assert.Equal(("5011921026814", null), (merged.Ean, merged.AdditionalEans));
        Assert.Equal("2026-03-06", Assert.Single(merged.Skus!).Withdrawn);
        // No colour in fresh: the archived one stays, with its (unknown) basis.
        Assert.Equal(("#231F20", 35, null), (merged.Details.Hex, merged.Details.R, merged.Details.HexBasis));
        // Colour family, group and tone are the roster's, silence included.
        Assert.Equal((null, null, null), (merged.Details.ColourFamily, merged.Details.ColourGroup, merged.Details.Tone));
        Assert.Equal((9.99m, "https://example.invalid/old.png"), (merged.PriceGbp, merged.ImageUrl));
        Assert.Equal("Abaddon Black", merged.Name);
        Assert.Null(merged.FormerNames);

        // A colour the run does state wins, with its basis; a colourless release clears it.
        PaintRecord tiled = fresh with { Details = fresh.Details with { Hex = "#1A1A1A", R = 26, G = 26, B = 26, HexBasis = "gw-tile" } };
        Assert.Equal(("#1A1A1A", 26, "gw-tile"), (_a.Merge(existing, tiled).Details.Hex, _a.Merge(existing, tiled).Details.R, _a.Merge(existing, tiled).Details.HexBasis));
        PaintRecord cleared = _a.Merge(existing with { Details = existing.Details with { Gradient = Gradient } }, fresh with { Colourless = true });
        Assert.Equal(("", 0, null, true, null), (cleared.Details.Hex, cleared.Details.R, cleared.Details.HexBasis, cleared.Colourless, cleared.Details.Gradient));

        // The pot size is the roster's, silence included; the container is kept when fresh names none.
        PaintRecord unsized = _a.Merge(existing, fresh with { Details = fresh.Details with { VolumeMl = null, Container = null } });
        Assert.Equal((null, "pot"), (unsized.Details.VolumeMl, unsized.Details.Container));
    }

    /// <summary>
    /// What the roster stops stating leaves the record: a primary barcode it no longer lists (the
    /// run's barcode conservation check makes sure another record holds it), a lineage, an
    /// introduction date and SKUs it dropped, and the set the archive had (here the
    /// "(discontinued)" set adoption moved it out of).
    /// </summary>
    [Fact]
    public void MergeRelease_WhatTheRosterNoLongerStates_LeavesTheRecord()
    {
        PaintRecord existing = Released("Nuln Oil") with { Details = Released("Nuln Oil").Details with { Set = "Shade (discontinued)" } };
        PaintRecord fresh = Released("Nuln Oil") with
        {
            Ean = null,
            Lineage = null,
            Introduced = null,
            Skus = null,
            Details = Released("Nuln Oil").Details with { Set = "Shade" },
        };

        PaintRecord merged = _a.Merge(existing, fresh);

        Assert.Equal((null, null, null, null), (merged.Ean, merged.Lineage, merged.Introduced, merged.Skus));
        Assert.Null(merged.AdditionalEans);
        Assert.Equal("Shade", merged.Details.Set);
    }

    private static readonly PaintGradient Gradient = new()
    {
        Axis = "vertical",
        Stops = [new GradientStop { Pos = 0, Hex = "#111111" }, new GradientStop { Pos = 1, Hex = "#EEEEEE" }],
    };

    /// <summary>
    /// The name: GW's storefront spelling (or an overrides.yaml rename) replaces the archived name
    /// when it differs beyond case and spacing, and the old name becomes a former name; a name the
    /// roster derived from a trade description never replaces one. Former names are kept once each.
    /// </summary>
    [Theory]
    [InlineData(NameSources.Storefront, "Abaddon Black", "Abbadon Black")]
    [InlineData(NameSources.Override, "Abaddon Black", "Abbadon Black")]
    [InlineData(NameSources.Trade, "Abbadon Black", null)]
    public void MergeRelease_TheNameFollowsWhereTheRosterGotIt(string source, string expectedName, string? expectedFormer)
    {
        PaintRecord existing = Released("Abbadon Black") with { FormerNames = ["Abaddon  black"] };
        var adapter = new PaintRecordAdapter(new Dictionary<string, string> { ["gw:21-25/base/12ml"] = source });

        PaintRecord merged = adapter.Merge(existing, Released("Abaddon Black") with { FormerNames = ["Chaos Black Base", "abbadon black"] });

        Assert.Equal(expectedName, merged.Name);
        // Renamed: the archived spelling is the former name, the current name never is one (its
        // stored "Abaddon  black" twin included), and the roster's lower-case echo adds nothing.
        // Kept: the stored former name stays, and the roster's echo of the current name is dropped.
        List<string> former = expectedFormer is null
            ? ["Abaddon  black", "Chaos Black Base"]
            : [expectedFormer, "Chaos Black Base"];
        Assert.Equal(former, merged.FormerNames);

        // A difference of case and spacing only keeps the archived spelling.
        Assert.Equal("Abbadon Black", adapter.Merge(existing, Released("abbadon  BLACK")).Name);
    }

    [Fact]
    public void Merge_KeepsLastKnownPrice_WhenFreshQuotesNone()
    {
        // Price is evidence: a run whose bridge simply did not quote a figure must not blank the
        // record, but a fresh figure wins.
        PaintRecord existing = R() with { PriceGbp = 2.75m, PriceUsd = 4.50m };
        PaintRecord fresh = R() with { PriceGbp = 3.30m };
        PaintRecord merged = _a.Merge(existing, fresh);

        Assert.Equal(3.30m, merged.PriceGbp);
        Assert.Equal(4.50m, merged.PriceUsd);
    }

    [Fact]
    public void Merge_KeepsThePicture_UnlessItsSiteIsGone()
    {
        string? Kept(string archived, string? fresh = null) => _a.Merge(R() with { ImageUrl = archived }, R() with { ImageUrl = fresh }).ImageUrl;

        Assert.Equal("https://example.invalid/black.png", Kept("https://example.invalid/black.png"));
        Assert.Null(Kept("https://acrylicosvallejo.com/wp-content/uploads/black.jpg"));
        Assert.Equal("https://example.invalid/new.png", Kept("https://acrylicosvallejo.com/wp-content/uploads/black.jpg", "https://example.invalid/new.png"));
        Assert.Equal(
            "https://cdn.greenstuffworld.com/products/originals/27991.jpg",
            Kept("https://www.greenstuffworld.com/27991-large_default/dipping-ink-60-ml-acid-green-dip.jpg"));
        // The harvest still states the old address for a paint the shop has dropped.
        Assert.Equal(
            "https://cdn.greenstuffworld.com/products/originals/27991.jpg",
            Kept("https://example.invalid/black.png", "https://www.greenstuffworld.com/27991-large_default/dipping-ink-60-ml-acid-green-dip.jpg"));
    }

    [Fact]
    public void Merge_LineageIsDeclarative_FreshWinsIncludingWithdrawal()
    {
        // Unlike evidence fields, lineage comes from overrides.yaml. Withdrawing the declaration
        // has to actually withdraw the link, or a mistaken supersession is unfixable. The archive
        // holds ids; a fresh declaration may still be a {Name}|{Set}, which LineageLinker resolves.
        PaintRecord existing = R() with { SupersededBy = "citadel-colour/black-contrast", Supersedes = ["citadel-colour/old"] };
        PaintRecord declared = _a.Merge(existing, R() with { SupersededBy = "Black|Speedpaint" });
        PaintRecord withdrawn = _a.Merge(existing, R());

        Assert.Equal("Black|Speedpaint", declared.SupersededBy);
        Assert.Null(declared.Supersedes);
        Assert.Null(withdrawn.SupersededBy);
        Assert.Null(withdrawn.Supersedes);
    }

    [Fact]
    public void Merge_SoldSeparatelyIsDeclarative_FreshWinsIncludingWithdrawal()
    {
        // Until 2026-08-11 this with-list simply did not name SoldSeparately, so the declaration
        // reached a record ONLY on the insert path: an already-archived pot could never gain the
        // `false`, and once it had it no edit to overrides.yaml could ever take it back. Both
        // directions have to work -- `null` is not "unset", it is the positive claim that no
        // source said, and restoring it is the whole point of being able to withdraw.
        PaintRecord existing = R();
        PaintRecord declared = _a.Merge(existing, R() with { SoldSeparately = false });
        PaintRecord withdrawn = _a.Merge(R() with { SoldSeparately = false }, R());

        Assert.Null(existing.SoldSeparately);
        Assert.False(declared.SoldSeparately);
        Assert.Null(withdrawn.SoldSeparately);
    }

    [Fact]
    public void ApplyRename_PureNameRename_OnlyChangesName()
    {
        PaintRecord existing = R(name: "Old Name", firstSeen: "2026-01-01");
        PaintRecord fresh = R(name: "New Name", firstSeen: null);
        PaintRecord renamed = _a.ApplyRename(existing, fresh);
        Assert.Equal("New Name", renamed.Name);
        Assert.Equal("2026-01-01", renamed.FirstSeen);
        Assert.Equal(_a.IdentityKey(fresh), _a.IdentityKey(renamed));
    }

    [Fact]
    public void Merge_AFreshWeightRetiresTheVolumeAlreadyCommittedToTheArchive()
    {
        // The last of the three `??` merges that had to fall for the weight change to be visible.
        // Fixing OverrideApplier alone is not enough: the two Green Stuff World tubs already have
        // `volumeMl: 17, container: dropper` ON DISK, and this method used to be
        // `fresh.Details.VolumeMl ?? existing.Details.VolumeMl` with a blank-aware `Pick` on the
        // container -- so the archive would have re-supplied both, forever, over a fresh record
        // that correctly stated neither.
        PaintRecord existing = R(vol: 17);
        PaintRecord fresh = R(vol: null) with
        {
            Details = R().Details with { VolumeMl = null, WeightG = 250, Container = null },
        };

        PaintRecord merged = _a.Merge(existing, fresh);

        Assert.Equal(250, merged.Details.WeightG);
        Assert.Null(merged.Details.VolumeMl);
        Assert.Null(merged.Details.Container);
    }

    [Fact]
    public void Merge_WithNoWeightOnEitherSideIsUnchangedFromTheOldCoalesce()
    {
        // The 8,545 records that are genuinely volume-sold: fresh volume wins, a fresh record
        // silent on volume keeps the stored one, and a blank container still falls back.
        Assert.Equal(18, _a.Merge(R(vol: 12), R(vol: 18)).Details.VolumeMl);
        Assert.Equal(12, _a.Merge(R(vol: 12), R(vol: null)).Details.VolumeMl);
        Assert.Equal("pot", _a.Merge(R(vol: 12), R(vol: 18)).Details.Container);
        Assert.Null(_a.Merge(R(vol: 12), R(vol: 18)).Details.WeightG);
    }

    /// <summary>
    /// The identity does not see capitals, so a correction that only changes those is the same paint and
    /// never comes as a rename: it has to arrive here. A different name never does.
    /// </summary>
    [Theory]
    [InlineData("Blue Fs15044", "Blue FS15044", "Blue FS15044")]
    [InlineData("Blue FS15044", "Navy", "Blue FS15044")]
    public void Merge_TakesThisRunsSpelling_OfTheSameName(string archived, string fresh, string expected) =>
        Assert.Equal(expected, _a.Merge(R(name: archived), R(name: fresh)).Name);
}
