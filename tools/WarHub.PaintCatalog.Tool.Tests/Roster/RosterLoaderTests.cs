using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Roster;
using WarHub.PaintCatalog.Tool.Tests.Integration;

namespace WarHub.PaintCatalog.Tool.Tests.Roster;

public class RosterLoaderTests
{
    private static string Dir(params (string Slug, string Yaml)[] files)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"rosters-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        foreach ((string slug, string yaml) in files)
            File.WriteAllText(Path.Combine(dir, $"{slug}.yaml"), yaml);
        return dir;
    }

    /// <summary>The roster format of spec #252 section 1.6, as the generator writes it.</summary>
    [Fact]
    public void Load_ReadsBothGwRosters_InTheSpecFormat()
    {
        string dir = Dir(("citadel-colour", GwRosterFixture.CitadelRoster), ("warhammer-colour", GwRosterFixture.WarhammerRoster));
        try
        {
            IReadOnlyDictionary<string, PaintRoster> rosters = RosterLoader.Load(dir);

            Assert.Equal(["citadel-colour", "warhammer-colour"], rosters.Keys.Order(StringComparer.Ordinal));
            Assert.Equal((7, 8), (rosters["citadel-colour"].Releases.Count, rosters["warhammer-colour"].Releases.Count));

            RosterRelease black = rosters["warhammer-colour"].Releases.Single(r => r.ReleaseKey == "gw:21-25/base/12ml");
            Assert.Equal(("Abaddon Black", "storefront", "Base", 12), (black.Name, black.NameSource, black.Set, black.VolumeMl));
            Assert.Equal(("current", "gw-storefront", null, "2026-03-06"), (black.Status, black.StatusBasis, black.StatusDate, black.Introduced));
            Assert.Equal(["5011921200018"], black.AdditionalEans);
            Assert.Equal([("56189960025", "5011921200018", "JUC", null), ("99189960025", "5011921100011", "ROW", true)],
                black.Skus!.Select(s => (s.Code, s.Ean, s.Region, s.Listed)));
            RosterLink older = Assert.Single(black.Supersedes!);
            Assert.Equal(("citadel-colour", "gw:21-25/base/12ml", "relabel"), (older.BrandSlug, older.ReleaseKey, older.Reason));
            Assert.Equal(["5011921100011", "5011921200018", "5011921200018", "5011921100011"], black.Barcodes());
            Assert.Equal(["99189960025", "56189960025", "99189960025"], black.Codes());

            RosterRelease nuln = rosters["citadel-colour"].Releases.Single(r => r.ReleaseKey == "gw:24-12/shade/18ml");
            Assert.Equal(("warhammer-colour", "gw:24-12/shade/18ml", "relabel"),
                (nuln.SupersededBy!.BrandSlug, nuln.SupersededBy.ReleaseKey, nuln.SupersededBy.Reason));
            Assert.Equal("resize", Assert.Single(nuln.Supersedes!).Reason);

            RosterRelease gnarlwood = rosters["warhammer-colour"].Releases.Single(r => r.ReleaseKey == "gw:20-022/tone-pro/12ml");
            Assert.Equal(("Tone Pro", "Gnarlwood", 2, "Brown"), (gnarlwood.Set, gnarlwood.ColourGroup, gnarlwood.Tone, gnarlwood.ColourFamily));
            Assert.True(rosters["warhammer-colour"].Releases.Single(r => r.Name == "Shading Medium").Colourless);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_NoDirectory_IsNoRosters()
    {
        Assert.Empty(RosterLoader.Load(null));
        Assert.Empty(RosterLoader.Load(Path.Combine(Path.GetTempPath(), $"no-rosters-{Guid.NewGuid():N}")));
    }

    private const string Minimal = """
        brand: Warhammer Colour
        brandSlug: warhammer-colour
        releases:
        - releaseKey: gw:20-021/tone-pro/12ml
          lineage: gw:20-021
          name: Gnarlwood 1
          nameSource: storefront
          set: Tone Pro
          volumeMl: 12
          status: current
          statusBasis: gw-storefront
          introduced: '2026-10-24'
          ean: '5011921275571'
          additionalEans: ['5011921275458']
          shopBarcodes:
          - {ean: '5011921275458', statedBy: [ret-gamenerdz]}
          skus:
          - {code: '99189961216', ean: '5011921275571', region: ROW}
          tone: 1
          supersedes:
          - {brandSlug: citadel-colour, releaseKey: gw:21-25/base/12ml, reason: relabel}
        - releaseKey: gw:20-022/tone-pro/12ml
          name: Gnarlwood 2
          nameSource: trade
          set: Tone Pro
          status: upcoming
          statusBasis: gw-code-map

        """;

    [Fact]
    public void Load_TheMinimalRoster_IsValid()
    {
        string dir = Dir(("warhammer-colour", Minimal));
        try
        {
            List<RosterRelease> releases = RosterLoader.Load(dir)["warhammer-colour"].Releases;
            Assert.Equal(2, releases.Count);
            RosterShopBarcode shop = Assert.Single(releases[0].ShopBarcodes!);
            Assert.Equal(("5011921275458", "ret-gamenerdz"), (shop.Ean, Assert.Single(shop.StatedBy!)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// The roster is a contract between two programs, so a row this tool does not understand stops
    /// the run, naming the file and the rule, rather than building a record from half of it.
    /// </summary>
    [Theory]
    [InlineData("  tone: 1\n", "  tone: 1\n  shelf: 3\n", "shelf")]
    [InlineData("brandSlug: warhammer-colour", "brandSlug: citadel-colour", "is not the file's name 'warhammer-colour'")]
    [InlineData("brand: Warhammer Colour", "brand: Warhammer Paints", "brand 'Warhammer Paints' is not the registry's 'Warhammer Colour'")]
    [InlineData("gw:20-022/tone-pro/12ml", "gw:20-021/tone-pro/12ml", "release 'gw:20-021/tone-pro/12ml' is listed twice")]
    [InlineData("nameSource: trade", "nameSource: web", "nameSource 'web' is not one of archive, storefront, trade")]
    [InlineData("status: upcoming", "status: retired", "status 'retired' is not one of")]
    [InlineData("statusBasis: gw-code-map", "statusBasis: override", "statusBasis 'override' is not one of")]
    [InlineData("introduced: '2026-10-24'", "introduced: 24/10/2026", "introduced '24/10/2026' is not YYYY-MM-DD")]
    [InlineData("  tone: 1\n", "  tone: 0\n", "tone 0 is below 1")]
    [InlineData("  volumeMl: 12\n", "  volumeMl: 0\n", "volumeMl 0 is not a volume")]
    [InlineData("ean: '5011921275571', region", "ean: '5011921275588', region", "SKU 99189961216's barcode 5011921275588 is in neither ean nor additionalEans")]
    [InlineData("- {ean: '5011921275458'", "- {ean: '5011921275465'", "the shops' barcode 5011921275465 is in neither ean nor additionalEans")]
    [InlineData("reason: relabel", "reason: rename", "link reason 'rename' is not one of")]
    [InlineData("{brandSlug: citadel-colour,", "{brandSlug: citadel-paints,", "a link names brand 'citadel-paints', which is not registered")]
    [InlineData("{brandSlug: citadel-colour, releaseKey: gw:21-25/base/12ml,", "{brandSlug: warhammer-colour, releaseKey: gw:20-021/tone-pro/12ml,", "links to itself")]
    public void Load_ARosterThatBreaksItsContract_Throws_NamingTheFileAndTheRule(string find, string replace, string problem)
    {
        Assert.Contains(find, Minimal);
        string dir = Dir(("warhammer-colour", Minimal.Replace(find, replace)));
        try
        {
            InvalidDataException ex = Assert.Throws<InvalidDataException>(() => RosterLoader.Load(dir));
            Assert.Contains("warhammer-colour.yaml", ex.Message);
            Assert.Contains(problem, ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>A roster file for a brand the registry does not know is refused, whatever it holds.</summary>
    [Fact]
    public void Load_AnUnregisteredBrand_Throws()
    {
        string dir = Dir(("acme-paints", Minimal.Replace("brandSlug: warhammer-colour", "brandSlug: acme-paints")));
        try
        {
            Assert.Contains("brandSlug 'acme-paints' is not a registered brand",
                Assert.Throws<InvalidDataException>(() => RosterLoader.Load(dir)).Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class RosterPaintsTests
{
    private static RosterRelease Release(string status = "discontinued") => new()
    {
        ReleaseKey = "gw:21-25/base/12ml",
        Lineage = "gw:21-25",
        Name = " Abaddon Black ",
        NameSource = "storefront",
        FormerNames = ["Abbadon Black"],
        Set = "Base",
        VolumeMl = 12,
        Status = status,
        StatusBasis = "superseded",
        StatusDate = "2026-03-06",
        Introduced = "2019-06-01",
        ProductCode = "99189950025",
        Ean = "5011921026814",
        AdditionalEans = ["5011921100011"],
        Skus =
        [
            new RosterSku { Code = "99189950125", Ean = "5011921100011", Region = "JUC" },
            new RosterSku { Code = "99189950025", Ean = "5011921026814", Region = " ", Listed = true, Withdrawn = "2026-03-06" },
        ],
        ColourFamily = "Black",
        ImageUrl = " ",
        SupersededBy = new RosterLink { BrandSlug = "warhammer-colour", ReleaseKey = "gw:21-25/base/12ml", Reason = "relabel" },
    };

    /// <summary>
    /// A release becomes a fresh paint as GW states it: status with basis and date, codes, barcodes
    /// and SKUs (sorted by code). No colour, and no lineage link -- LineageLinker resolves those once
    /// every brand is final.
    /// </summary>
    [Fact]
    public void ToPaint_TakesTheReleaseAsGwStatesIt()
    {
        Paint p = RosterPaints.ToPaint(Release(), "citadel-colour");

        Assert.Equal(("Abaddon Black", "Base", "", 0, null), (p.Name, p.Set, p.Hex, p.R, p.HexBasis));
        Assert.Equal(("discontinued", "superseded", "2026-03-06", "2019-06-01"), (p.Status, p.StatusBasis, p.StatusDate, p.Introduced));
        Assert.Equal(("gw:21-25/base/12ml", "gw:21-25", "99189950025", "5011921026814"), (p.ReleaseKey, p.Lineage, p.ProductCode, p.Ean));
        Assert.Equal(["5011921100011"], p.AdditionalEans);
        Assert.Equal(["Abbadon Black"], p.FormerNames);
        Assert.Equal([("99189950025", null, "2026-03-06"), ("99189950125", "JUC", null)], p.Skus!.Select(s => (s.Code, s.Region, s.Withdrawn)));
        Assert.Equal(("Black", null, null, null), (p.ColourFamily, p.ColourGroup, p.Tone, p.ImageUrl));
        Assert.Equal((null, null, null), (p.SupersededBy, p.Supersedes, p.Colourless));
    }

    [Theory]
    [InlineData("current", false, "unknown")]
    [InlineData("upcoming", false, "unknown")]
    [InlineData("suspected-discontinued", true, "unknown")]
    [InlineData("discontinued", true, "out_of_stock")]
    public void ToPaint_TheDiscontinuedFlagAndTheAvailabilityFollowTheStatus(string status, bool discontinued, string availability)
    {
        Paint p = RosterPaints.ToPaint(Release(status), "citadel-colour");
        Assert.Equal((discontinued, availability), (p.IsDiscontinued, p.Availability));
    }

    /// <summary>
    /// The pot size is the roster's: the VolumeTable gives a Technical pot 24 ml, and the roster's 12
    /// wins, or no size at all when the roster states none. The table still names the container.
    /// </summary>
    [Fact]
    public void ToPaint_TheVolumeIsTheRostersAndTheTableGivesOnlyTheContainer()
    {
        Paint sized = RosterPaints.ToPaint(new RosterRelease
        {
            ReleaseKey = "gw:27-05/technical/12ml", Name = "Blood For The Blood God", NameSource = "storefront", Set = "Technical",
            VolumeMl = 12, Status = "current", StatusBasis = "gw-storefront",
        }, "warhammer-colour");
        Paint unsized = RosterPaints.ToPaint(new RosterRelease
        {
            ReleaseKey = "gw:62-01/spray", Name = "Chaos Black", NameSource = "storefront", Set = "Spray",
            Status = "current", StatusBasis = "gw-storefront",
        }, "warhammer-colour");

        Assert.Equal((12, "pot"), (sized.VolumeMl, sized.Packaging));
        Assert.Equal((null, "spray"), (unsized.VolumeMl, unsized.Packaging));
    }

    /// <summary>The two Tech Pro mediums: colourless releases of the Tone Pro set.</summary>
    [Fact]
    public void ToPaint_AColourlessRelease_IsColourless()
    {
        Paint p = RosterPaints.ToPaint(new RosterRelease
        {
            ReleaseKey = "gw:20-151/tone-pro/12ml", Name = "Blending Medium", NameSource = "storefront", Set = "Tone Pro",
            VolumeMl = 12, Status = "current", StatusBasis = "gw-storefront", Colourless = true,
        }, "warhammer-colour");
        Assert.Equal((true, ""), (p.Colourless, p.Hex));
    }
}
