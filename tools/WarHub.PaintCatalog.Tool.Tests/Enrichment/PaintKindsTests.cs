using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class PaintKindsTests
{
    private const string Core = "Master Series Paints Core Colors";

    private static PaintRecord Record(string name, string set, string? code = null, string? type = null, string? finish = null) => new()
    {
        Name = name,
        Id = "x/" + name.ToLowerInvariant().Replace(' ', '-') + code,
        ProductCode = code,
        Category = "paint",
        Role = RoleClassifier.Colour,
        Status = "current",
        Availability = "unknown",
        Details = new PaintDetails { Set = set, Hex = "#102030", R = 16, G = 32, B = 48, Type = type, Finish = finish },
    };

    private static BrandArchive Archive(string slug, params PaintRecord[] paints) => new() { Brand = slug, BrandSlug = slug, Paints = [.. paints] };

    private static List<(string Name, string? Type, string? Finish)> Kinds(BrandArchive archive, HarvestApplier.BrandHarvest? harvest = null)
    {
        Dictionary<string, HarvestApplier.BrandHarvest> harvests = harvest is null ? [] : new() { [archive.BrandSlug] = harvest };
        return [.. PaintKinds.Apply(archive, harvests).Paints.Select(p => (p.Name, p.Details.Type, p.Details.Finish))];
    }

    /// <summary>What an archived record says of itself is derived, so a run that saw no source for it still corrects it.</summary>
    [Fact]
    public void AnArchivedRecord_FollowsTheCurrentRules()
    {
        BrandArchive archive = Archive("citadel-colour", Record("Nuln Oil Gloss", "Shade", type: "Wash", finish: "Matte"));

        Assert.Equal([("Nuln Oil Gloss", "Shade", "Gloss")], Kinds(archive));
    }

    [Fact]
    public void AStatedKind_ReachesTheRecordItsKeyNames()
    {
        BrandArchive archive = Archive("reaper", Record("Ruby Red", Core, "9100"), Record("New Copper", Core, "9305"), Record("Old Gold", Core));
        var harvest = new HarvestApplier.BrandHarvest
        {
            Enrich = new()
            {
                [$"Ruby Red|{Core}"] = new() { Sku = "9100", Metallic = true },
                [$"New Copper|{Core}"] = new() { Sku = "9305", Metallic = false },
            },
        };

        Assert.Equal(["Metallic", "Matte", "Metallic"], Kinds(archive, harvest).Select(k => k.Finish));
    }

    /// <summary>Two paints can share a name and a set. The entry's own code says which one it describes, and without one it describes neither.</summary>
    [Theory]
    [InlineData("72.094", "Matte", "Metallic")]
    [InlineData(null, "Matte", "Matte")]
    public void AKeyTwoRecordsAnswerTo_IsSettledByTheCode(string? sku, string first, string second)
    {
        BrandArchive archive = Archive("vallejo", Record("Black", "Game Color", "72.051"), Record("Black", "Game Color", "72.094"));
        var harvest = new HarvestApplier.BrandHarvest { Enrich = new() { ["Black|Game Color"] = new() { Sku = sku, Metallic = true } } };

        Assert.Equal([first, second], Kinds(archive, harvest).Select(k => k.Finish));
    }

    [Fact]
    public void AnAddition_StatesTheKindOfItsOwnRecord()
    {
        BrandArchive archive = Archive("turbo-dork", Record("Redrum", "Turbo Dork", "TDK1"), Record("Bullion", "Turbo Dork", "TDK2"));
        var harvest = new HarvestApplier.BrandHarvest
        {
            Additions = [new() { Name = "Redrum", Set = "Turbo Dork", ProductCode = "TDK1", Type = "Colorshift", Metallic = true }],
        };

        Assert.Equal([("Redrum", "Colorshift", "Metallic"), ("Bullion", "Metallic", "Metallic")], Kinds(archive, harvest));
    }

    /// <summary>A medium, varnish or cleaner has no colour to look up. One that has a swatch keeps it: a varnish can be tinted.</summary>
    [Fact]
    public void AnAuxiliaryWithoutASwatch_SaysItIsColourless()
    {
        PaintRecord medium = Record("Glaze Medium", "Pro Acryl Mediums") with { Role = RoleClassifier.Medium };
        PaintRecord bare = medium with { Details = medium.Details with { Hex = "" } };
        PaintRecord unknown = Record("Panzergrey", "Spray");
        unknown = unknown with { Details = unknown.Details with { Hex = "" } };

        BrandArchive result = PaintKinds.Apply(Archive("monument-pro-acryl", bare, medium, unknown), new Dictionary<string, HarvestApplier.BrandHarvest>());

        Assert.Equal([true, null, null], result.Paints.Select(p => p.Colourless));
    }

    [Fact]
    public void ARangeTheTableDoesNotName_IsReportedOnce()
    {
        BrandArchive archive = Archive("vallejo", Record("Red", "Model Color"), Record("Red", "Matt Washes"), Record("Blue", "Matt Washes (discontinued)"));

        string note = Assert.Single(PaintKinds.UnnamedRanges(archive));
        Assert.Equal("vallejo: range 'Matt Washes' has no type in RangeTypes; published as Wash", note);
    }

    /// <summary>
    /// A maker that prints the sheen beside every colour has said it all: its word wins over the rules,
    /// and a metallic one also makes the paint a metallic. Without it Mr Hobby's paints have no finish,
    /// because its colour ranges mix them.
    /// </summary>
    [Theory]
    [InlineData("Satin", "Standard", "Satin")]
    [InlineData("Metallic", "Standard", "Metallic")]
    [InlineData(null, "Standard", null)]
    public void AStatedFinish_IsTheRecordsFinish(string? stated, string type, string? finish)
    {
        BrandArchive archive = Archive("mr-hobby", Record("U.N.T.'s MS Gray", "Mr Color Gundam Color", "UG5"));
        var harvest = new HarvestApplier.BrandHarvest
        {
            Enrich = new() { ["U.N.T.'s MS Gray|Mr Color Gundam Color|UG5"] = new() { Sku = "UG5", Finish = stated } },
        };

        Assert.Equal([("U.N.T.'s MS Gray", type, finish)], Kinds(archive, harvest));
    }
}
