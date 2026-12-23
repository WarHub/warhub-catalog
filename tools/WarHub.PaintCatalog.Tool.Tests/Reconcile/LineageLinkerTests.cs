using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;
using WarHub.PaintCatalog.Tool.Roster;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class LineageLinkerTests
{
    private static PaintRecord Rec(string id, string name, string set, string? key = null,
        string? supersededBy = null, List<string>? supersedes = null) => new()
    {
        Id = id,
        Name = name,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        ReleaseKey = key,
        SupersededBy = supersededBy,
        Supersedes = supersedes,
        Details = new PaintDetails { Set = set, R = 0, G = 0, B = 0, Hex = "" },
    };

    private static BrandArchive Archive(string slug, params PaintRecord[] paints) =>
        new() { Brand = slug, BrandSlug = slug, Paints = [.. paints] };

    private static RosterLink To(string slug, string key, string reason = "relabel") =>
        new() { BrandSlug = slug, ReleaseKey = key, Reason = reason };

    private static RosterRelease Rel(string key, RosterLink? supersededBy = null, params RosterLink[] supersedes) => new()
    {
        ReleaseKey = key,
        Name = key,
        NameSource = "storefront",
        Set = "Base",
        Status = "current",
        StatusBasis = "gw-storefront",
        SupersededBy = supersededBy,
        Supersedes = supersedes.Length == 0 ? null : [.. supersedes],
    };

    private static Dictionary<string, PaintRoster> Rosters(params (string Slug, RosterRelease[] Releases)[] rosters) =>
        rosters.ToDictionary(r => r.Slug, r => new PaintRoster { Brand = r.Slug, BrandSlug = r.Slug, Releases = [.. r.Releases] });

    private static readonly Func<string, IReadOnlyDictionary<string, string>> NoOverrides = _ => new Dictionary<string, string>();

    private static PaintRecord Paint(LineageLinkResult result, string id) =>
        result.Archives.SelectMany(a => a.Paints).Single(p => p.Id == id);

    /// <summary>
    /// Only the successor's roster states the relabel; the linker writes both directions, by id,
    /// across the two brands.
    /// </summary>
    [Fact]
    public void Link_ARosterLink_IsWrittenAsIdsBothWays_AcrossBrands()
    {
        LineageLinkResult result = LineageLinker.Link(
            [
                Archive("citadel-colour", Rec("citadel-colour/abaddon-black", "Abaddon Black", "Base", key: "k-black")),
                Archive("warhammer-colour", Rec("warhammer-colour/abaddon-black", "Abaddon Black", "Base", key: "k-black")),
            ],
            [],
            Rosters(("warhammer-colour", [Rel("k-black", null, To("citadel-colour", "k-black"))])),
            NoOverrides);

        Assert.Empty(result.Violations);
        Assert.Equal("warhammer-colour/abaddon-black", Paint(result, "citadel-colour/abaddon-black").SupersededBy);
        Assert.Equal(["citadel-colour/abaddon-black"], Paint(result, "warhammer-colour/abaddon-black").Supersedes);
        Assert.Null(Paint(result, "warhammer-colour/abaddon-black").SupersededBy);
    }

    /// <summary>
    /// The 24 ml Nuln Oil is a release today's roster no longer lists (its record is carried,
    /// unseen); the fresh 18 ml release names it in its <c>supersedes</c>. The pair is linked both
    /// ways all the same, because the link is decided over the whole archive.
    /// </summary>
    [Fact]
    public void Link_AnUnseenPredecessorAndAFreshSuccessor_AreLinkedBothWays()
    {
        LineageLinkResult result = LineageLinker.Link(
            [Archive("citadel-colour",
                Rec("citadel-colour/nuln-oil", "Nuln Oil", "Shade", key: "k-24"),
                Rec("citadel-colour/nuln-oil-18ml", "Nuln Oil", "Shade", key: "k-18"))],
            [],
            Rosters(("citadel-colour", [Rel("k-18", null, To("citadel-colour", "k-24", "resize"))])),
            NoOverrides);

        Assert.Empty(result.Violations);
        Assert.Equal("citadel-colour/nuln-oil-18ml", Paint(result, "citadel-colour/nuln-oil").SupersededBy);
        Assert.Equal(["citadel-colour/nuln-oil"], Paint(result, "citadel-colour/nuln-oil-18ml").Supersedes);
    }

    /// <summary>
    /// A brand without a roster keeps the ids it stores, and the back-link is derived whatever the
    /// successor stored; a stale back-link is dropped.
    /// </summary>
    [Fact]
    public void Link_AStoredLinkIsKept_AndTheBackLinkIsDerived()
    {
        LineageLinkResult result = LineageLinker.Link(
            [Archive("citadel-colour",
                Rec("citadel-colour/hexwraith-flame-technical", "Hexwraith Flame", "Technical", supersededBy: "citadel-colour/hexwraith-flame-contrast"),
                Rec("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast"),
                Rec("citadel-colour/stale", "Stale", "Base", supersedes: ["citadel-colour/hexwraith-flame-technical"]))],
            [], Rosters(), NoOverrides);

        Assert.Empty(result.Violations);
        Assert.Equal("citadel-colour/hexwraith-flame-contrast", Paint(result, "citadel-colour/hexwraith-flame-technical").SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame-technical"], Paint(result, "citadel-colour/hexwraith-flame-contrast").Supersedes);
        Assert.Null(Paint(result, "citadel-colour/stale").Supersedes);
    }

    /// <summary>
    /// A <c>{Name}|{Set}</c> successor becomes an id here, before the lineage rule sees it, whether
    /// the overrides.yaml section declares it for the record (<paramref name="onTheRecord"/> false)
    /// or it came on the record itself, as an addition's or a renaming entry's does (true). It is
    /// trimmed and matched without case, and only among the record's own brand.
    /// </summary>
    [Theory]
    [InlineData("Hexwraith Flame|Contrast", false)]
    [InlineData("Hexwraith Flame|Contrast", true)]
    [InlineData(" hexwraith flame|contrast ", false)]
    [InlineData(" hexwraith flame|contrast ", true)]
    public void Link_ASuccessorNamedByNameAndSet_IsWrittenAsItsId(string successor, bool onTheRecord)
    {
        LineageLinkResult result = LineageLinker.Link(
            [
                Archive("citadel-colour",
                    Rec("citadel-colour/hexwraith-flame-technical", "Hexwraith Flame", "Technical", supersededBy: onTheRecord ? successor : null),
                    Rec("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast")),
                Archive("warhammer-colour", Rec("warhammer-colour/hexwraith-flame", "Hexwraith Flame", "Contrast")),
            ],
            [], Rosters(),
            slug => slug == "citadel-colour" && !onTheRecord
                ? new Dictionary<string, string> { ["Hexwraith Flame|Technical"] = successor }
                : new Dictionary<string, string>());

        Assert.Empty(result.Violations);
        Assert.Equal("citadel-colour/hexwraith-flame-contrast", Paint(result, "citadel-colour/hexwraith-flame-technical").SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame-technical"], Paint(result, "citadel-colour/hexwraith-flame-contrast").Supersedes);
        Assert.Null(Paint(result, "warhammer-colour/hexwraith-flame").Supersedes);
    }

    /// <summary>
    /// A <c>{Name}|{Set}</c> that names no paint of the brand, several paints or the record itself
    /// is one violation and no link, on both ways in.
    /// </summary>
    [Theory]
    [InlineData("Nothing At All|Contrast", "supersededBy 'Nothing At All|Contrast' names no paint in 'c'")]
    [InlineData("Elsewhere|Layer", "supersededBy 'Elsewhere|Layer' names no paint in 'c'")]
    [InlineData("Twin|Layer", "supersededBy 'Twin|Layer' names more than one paint in 'c'; name it by id")]
    [InlineData("Ghost Ash|Technical", "lineage id 'c/ghost-ash' names the record itself")]
    public void Link_ANameAndSetThatNamesNoOtherSinglePaint_IsAViolation(string successor, string expected)
    {
        foreach (bool onTheRecord in (bool[])[false, true])
        {
            LineageLinkResult result = LineageLinker.Link(
                [
                    Archive("c",
                        Rec("c/ghost-ash", "Ghost Ash", "Technical", supersededBy: onTheRecord ? successor : null),
                        Rec("c/twin-a1", "Twin", "Layer"),
                        Rec("c/twin-b2", "Twin", "Layer")),
                    Archive("w", Rec("w/elsewhere", "Elsewhere", "Layer")),
                ],
                [], Rosters(),
                _ => onTheRecord ? new Dictionary<string, string>() : new Dictionary<string, string> { ["Ghost Ash|Technical"] = successor });

            Assert.Equal([$"c: 'Ghost Ash' [Technical]: {expected}"], result.Violations);
            Assert.Null(Paint(result, "c/ghost-ash").SupersededBy);
        }
    }

    /// <summary>
    /// overrides.yaml does not apply to a brand the run only reads, so a <c>{Name}|{Set}</c> there
    /// can only be a stored value, and a stored value is an id.
    /// </summary>
    [Fact]
    public void Link_AReadOnlyBrandHoldingANameAndSet_IsAViolation()
    {
        LineageLinkResult result = LineageLinker.Link([],
            [Archive("citadel-colour",
                Rec("citadel-colour/hexwraith-flame-technical", "Hexwraith Flame", "Technical", supersededBy: "Hexwraith Flame|Contrast"),
                Rec("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast"))],
            Rosters(), NoOverrides);

        Assert.Equal(["citadel-colour: 'Hexwraith Flame' [Technical]: lineage id 'Hexwraith Flame|Contrast' names no paint"], result.Violations);
    }

    /// <summary>A maintainer's overrides.yaml <c>supersededBy</c> wins over the roster, and the run says so.</summary>
    [Fact]
    public void Link_AnOverrideSupersededBy_WinsOverTheRoster_AndIsNoted()
    {
        LineageLinkResult result = LineageLinker.Link(
            [Archive("citadel-colour",
                Rec("citadel-colour/a", "A", "Base", key: "k-a"),
                Rec("citadel-colour/b", "B", "Base", key: "k-b"),
                Rec("citadel-colour/c", "C", "Base", key: "k-c"))],
            [],
            Rosters(("citadel-colour", [Rel("k-a", To("citadel-colour", "k-b", "range")), Rel("k-b"), Rel("k-c")])),
            slug => new Dictionary<string, string> { ["A|Base"] = "C|Base" });

        Assert.Empty(result.Violations);
        Assert.Equal("citadel-colour/c", Paint(result, "citadel-colour/a").SupersededBy);
        Assert.Null(Paint(result, "citadel-colour/b").Supersedes);
        Assert.Equal("citadel-colour: 'A' [Base] overrides.yaml supersededBy 'C|Base' wins over the roster's citadel-colour/b", Assert.Single(result.Notes));
    }

    [Fact]
    public void Link_TwoRosterSuccessorsForOneRelease_IsAViolation()
    {
        LineageLinkResult result = LineageLinker.Link(
            [Archive("citadel-colour",
                Rec("citadel-colour/a", "A", "Base", key: "k-a"),
                Rec("citadel-colour/b", "B", "Base", key: "k-b"),
                Rec("citadel-colour/c", "C", "Base", key: "k-c"))],
            [],
            Rosters(("citadel-colour", [Rel("k-a", To("citadel-colour", "k-b")), Rel("k-b"), Rel("k-c", null, To("citadel-colour", "k-a"))])),
            NoOverrides);

        Assert.Contains("roster link from citadel-colour 'k-a': the rosters name 2 successors (citadel-colour 'k-b', citadel-colour 'k-c')", result.Violations);
    }

    /// <summary>A roster link, or a stored value, that names nothing the archive holds fails the run.</summary>
    [Fact]
    public void Link_ADanglingTarget_IsAViolation()
    {
        LineageLinkResult result = LineageLinker.Link(
            [Archive("citadel-colour",
                Rec("citadel-colour/a", "A", "Base", key: "k-a"),
                Rec("citadel-colour/b", "B", "Base", supersededBy: "citadel-colour/gone"))],
            [],
            Rosters(("citadel-colour", [Rel("k-a", To("warhammer-colour", "k-unheld"))])),
            NoOverrides);

        Assert.Contains("roster link from citadel-colour 'k-a': its successor warhammer-colour 'k-unheld' is held by no record", result.Violations);
        Assert.Contains("citadel-colour: 'B' [Base]: lineage id 'citadel-colour/gone' names no paint", result.Violations);
    }

    /// <summary>
    /// A --brand run's other brands are read, not written: their records keep what they store, and
    /// a roster link one of them would have to take stops the run instead of writing half a pair.
    /// </summary>
    [Fact]
    public void Link_AReadOnlyBrand_KeepsItsLinks_AndARosterThatContradictsIt_IsAViolation()
    {
        BrandArchive citadel = Archive("citadel-colour", Rec("citadel-colour/abaddon-black", "Abaddon Black", "Base", key: "k-black"));
        BrandArchive warhammer = Archive("warhammer-colour", Rec("warhammer-colour/abaddon-black", "Abaddon Black", "Base", key: "k-black"));

        LineageLinkResult result = LineageLinker.Link([warhammer], [citadel],
            Rosters(("warhammer-colour", [Rel("k-black", null, To("citadel-colour", "k-black"))])), NoOverrides);

        Assert.Equal("warhammer-colour", Assert.Single(result.Archives).BrandSlug);
        Assert.Contains("citadel-colour: 'Abaddon Black' [Base]: the roster says superseded by warhammer-colour/abaddon-black, "
            + "but this run does not write citadel-colour; run every roster brand together", result.Violations);

        // Once the read-only record stores the link, the run agrees with it and writes the back-link.
        BrandArchive linked = citadel with { Paints = [citadel.Paints[0] with { SupersededBy = "warhammer-colour/abaddon-black" }] };
        result = LineageLinker.Link([warhammer], [linked],
            Rosters(("warhammer-colour", [Rel("k-black", null, To("citadel-colour", "k-black"))])), NoOverrides);
        Assert.Empty(result.Violations);
        Assert.Equal(["citadel-colour/abaddon-black"], Paint(result, "warhammer-colour/abaddon-black").Supersedes);
    }

    /// <summary>
    /// The roster's link outranks the value a record stored on an earlier run: GW's evidence moved
    /// the successor, and the stored id is only what the last run decided.
    /// </summary>
    [Fact]
    public void Link_ARosterLink_WinsOverADifferentStoredValue()
    {
        LineageLinkResult result = LineageLinker.Link(
            [Archive("citadel-colour",
                Rec("citadel-colour/a", "A", "Base", key: "k-a", supersededBy: "citadel-colour/c"),
                Rec("citadel-colour/b", "B", "Base", key: "k-b"),
                Rec("citadel-colour/c", "C", "Base", key: "k-c"))],
            [],
            Rosters(("citadel-colour", [Rel("k-a", To("citadel-colour", "k-b", "range")), Rel("k-b"), Rel("k-c")])),
            NoOverrides);

        Assert.Empty(result.Violations);
        Assert.Equal("citadel-colour/b", Paint(result, "citadel-colour/a").SupersededBy);
        Assert.Null(Paint(result, "citadel-colour/c").Supersedes);
    }

    /// <summary>
    /// On a roster brand an overrides.yaml <c>supersededBy</c> keeps naming its record after GW's
    /// spelling replaced the archived name (kept as a former name); on any other brand the key is
    /// the record's exact name and set, as it always was.
    /// </summary>
    [Fact]
    public void Link_AnOverrideKeyedByAFormerName_StillNamesARosterRecord()
    {
        PaintRecord renamed = Rec("citadel-colour/nurgles-rot", "Nurgle's Rot", "Technical", key: "k-rot") with { FormerNames = ["Nurgles Rot"] };
        PaintRecord successor = Rec("citadel-colour/nurgles-rot-contrast", "Nurgle's Rot", "Contrast", key: "k-rot-2");
        Func<string, IReadOnlyDictionary<string, string>> declared = _ => new Dictionary<string, string> { ["Nurgles Rot|Technical"] = "citadel-colour/nurgles-rot-contrast" };

        LineageLinkResult result = LineageLinker.Link([Archive("citadel-colour", renamed, successor)], [],
            Rosters(("citadel-colour", [Rel("k-rot"), Rel("k-rot-2")])), declared);

        Assert.Empty(result.Violations);
        Assert.Equal("citadel-colour/nurgles-rot-contrast", Paint(result, "citadel-colour/nurgles-rot").SupersededBy);

        LineageLinkResult unrostered = LineageLinker.Link([Archive("citadel-colour", renamed, successor)], [], Rosters(), declared);
        Assert.Null(Paint(unrostered, "citadel-colour/nurgles-rot").SupersededBy);
    }

    /// <summary>Two keys naming one roster record are a mistake in the file: neither applies.</summary>
    [Fact]
    public void Link_TwoOverrideKeysNamingOneRosterRecord_IsAViolation()
    {
        PaintRecord renamed = Rec("citadel-colour/nurgles-rot", "Nurgle's Rot", "Technical", key: "k-rot") with { FormerNames = ["Nurgles Rot"] };
        PaintRecord successor = Rec("citadel-colour/b", "B", "Base", key: "k-b");

        LineageLinkResult result = LineageLinker.Link([Archive("citadel-colour", renamed, successor)], [],
            Rosters(("citadel-colour", [Rel("k-rot"), Rel("k-b")])),
            _ => new Dictionary<string, string> { ["Nurgles Rot|Technical"] = "B|Base", ["Nurgle's Rot|Technical"] = "B|Base" });

        Assert.Contains("citadel-colour: overrides.yaml names 'Nurgle's Rot' [Technical] (citadel-colour/nurgles-rot) by 2 supersededBy "
            + "keys ('Nurgle's Rot|Technical', 'Nurgles Rot|Technical'); keep one", result.Violations);
        Assert.Null(Paint(result, "citadel-colour/nurgles-rot").SupersededBy);
    }
}
