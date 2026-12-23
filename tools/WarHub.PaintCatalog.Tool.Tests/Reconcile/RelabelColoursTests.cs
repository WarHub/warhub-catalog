using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class RelabelColoursTests
{
    private static readonly PaintGradient Tile = new()
    {
        Axis = "vertical",
        Stops = [new GradientStop { Pos = 0, Hex = "#D23A3A" }, new GradientStop { Pos = 1, Hex = "#5A0A10" }],
    };

    private static PaintRecord Rec(string id, string? lineage = "gw:29-67", string set = "Contrast", int? volume = 18,
        string hex = "", int rgb = 0, string? basis = null, PaintGradient? gradient = null, string? family = null,
        bool? colourless = null) => new()
    {
        Id = id,
        Name = "Baal Red",
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        Lineage = lineage,
        Colourless = colourless,
        Details = new PaintDetails
        {
            Set = set, VolumeMl = volume, Hex = hex, R = rgb, G = rgb, B = rgb, HexBasis = basis,
            Gradient = gradient, ColourFamily = family,
        },
    };

    private static BrandArchive Archive(string slug, params PaintRecord[] paints) =>
        new() { Brand = slug, BrandSlug = slug, Paints = [.. paints] };

    /// <summary>
    /// Baal Red, relabelled: the Citadel record has the archive's hex, the Warhammer record GW's
    /// tile gradient and colour family. Each takes what the other has, the hex with its R/G/B and its
    /// basis; nothing either has is overwritten.
    /// </summary>
    [Fact]
    public void Share_FillsEachSideOfARelabelPairFromTheOther_AndOverwritesNothing()
    {
        (List<BrandArchive> archives, int filled) = RelabelColours.Share(
        [
            Archive("citadel-colour", Rec("citadel-colour/baal-red", hex: "#9C1B21", rgb: 156, family: "Crimson")),
            Archive("warhammer-colour", Rec("warhammer-colour/baal-red", gradient: Tile, family: "Red")),
        ], []);

        Assert.Equal(2, filled);
        PaintDetails citadel = archives[0].Paints[0].Details;
        PaintDetails warhammer = archives[1].Paints[0].Details;
        Assert.Equal(("#9C1B21", 156, null, "Crimson"), (citadel.Hex, citadel.R, citadel.HexBasis, citadel.ColourFamily));
        Assert.Same(Tile, citadel.Gradient);
        Assert.Equal(("#9C1B21", 156, 156, 156, null, "Red"), (warhammer.Hex, warhammer.R, warhammer.G, warhammer.B, warhammer.HexBasis, warhammer.ColourFamily));
    }

    [Fact]
    public void Share_TheHexBasisTravelsWithTheHex()
    {
        (List<BrandArchive> archives, _) = RelabelColours.Share(
        [
            Archive("citadel-colour", Rec("citadel-colour/baal-red")),
            Archive("warhammer-colour", Rec("warhammer-colour/baal-red", hex: "#A01C22", rgb: 160, basis: "gw-tile")),
        ], []);

        Assert.Equal(("#A01C22", "gw-tile"), (archives[0].Paints[0].Details.Hex, archives[0].Paints[0].Details.HexBasis));
    }

    /// <summary>
    /// Only a pair is a relabel: two records of different brands with the same lineage, set and pot
    /// size, and no third. A colourless record neither gives nor takes; a record without a lineage
    /// has no partner.
    /// </summary>
    [Theory]
    [InlineData("another-size")]
    [InlineData("another-set")]
    [InlineData("no-lineage")]
    [InlineData("colourless")]
    [InlineData("three")]
    public void Share_LeavesWhatIsNotARelabelPairAlone(string variant)
    {
        PaintRecord partner = variant switch
        {
            "another-size" => Rec("warhammer-colour/baal-red", volume: 24),
            "another-set" => Rec("warhammer-colour/baal-red", set: "Shade"),
            "no-lineage" => Rec("warhammer-colour/baal-red", lineage: null),
            "colourless" => Rec("warhammer-colour/baal-red", colourless: true),
            _ => Rec("warhammer-colour/baal-red"),
        };
        BrandArchive citadel = Archive("citadel-colour", Rec("citadel-colour/baal-red", hex: "#9C1B21", rgb: 156));
        BrandArchive warhammer = variant switch
        {
            "three" => Archive("warhammer-colour", partner, Rec("warhammer-colour/baal-red-2")),
            _ => Archive("warhammer-colour", partner),
        };

        (List<BrandArchive> archives, int filled) = RelabelColours.Share([citadel, warhammer], []);

        Assert.Equal(0, filled);
        Assert.All(archives[1].Paints, p => Assert.Equal("", p.Details.Hex));
    }

    /// <summary>
    /// Nuln Oil: the archive's chart colour was made for the 24 ml pot and sits on the 18 ml record,
    /// which also carries the current formula's tile. The old pot takes the chart colour alone; a
    /// colour measured on the tile does not travel back to a formula it never showed.
    /// </summary>
    [Theory]
    [InlineData(null, "#9E9A98")]
    [InlineData("gw-tile", "")]
    public void Share_AnOlderPotSizeTakesTheChartColour_AndNothingMeasuredOnTheCurrentPot(string? basis, string expected)
    {
        PaintRecord old = Rec("citadel-colour/nuln-oil-24ml", lineage: "gw:24-14", set: "Shade", volume: 24);
        PaintRecord current = Rec("citadel-colour/nuln-oil", lineage: "gw:24-14", set: "Shade", hex: "#9E9A98", rgb: 158,
            basis: basis, gradient: Tile, family: "Black");

        (List<BrandArchive> archives, int filled) = RelabelColours.Share([Archive("citadel-colour", old, current)], []);

        PaintDetails details = archives[0].Paints[0].Details;
        Assert.Equal(expected.Length > 0 ? 1 : 0, filled);
        Assert.Equal((expected, expected.Length > 0 ? 158 : 0), (details.Hex, details.R));
        Assert.Null(details.Gradient);
        Assert.Null(details.ColourFamily);
        Assert.Null(details.HexBasis);
        Assert.Equal(current, archives[0].Paints[1]);
    }

    /// <summary>Two pot sizes whose chart colours disagree give a third nothing: neither is known to be its colour. A gloss version is another paint.</summary>
    [Fact]
    public void Share_AcrossSizes_RefusesToChooseAndToCrossNames()
    {
        PaintRecord bare = Rec("citadel-colour/a", volume: 24);
        (List<BrandArchive> disagreeing, int filled) = RelabelColours.Share([Archive("citadel-colour", bare,
            Rec("citadel-colour/b", hex: "#9C1B21", rgb: 156), Rec("citadel-colour/c", volume: 12, hex: "#A01C22", rgb: 160))], []);
        Assert.Equal((0, ""), (filled, disagreeing[0].Paints[0].Details.Hex));

        (List<BrandArchive> renamed, filled) = RelabelColours.Share([Archive("citadel-colour", bare,
            Rec("citadel-colour/b", hex: "#9C1B21", rgb: 156) with { Name = "Baal Red Gloss" })], []);
        Assert.Equal((0, ""), (filled, renamed[0].Paints[0].Details.Hex));
    }

    /// <summary>An archive the run only reads (a --brand run's other brand) gives, and is not rewritten.</summary>
    [Fact]
    public void Share_AReadOnlyArchiveGivesButIsNotReturned()
    {
        (List<BrandArchive> archives, int filled) = RelabelColours.Share(
            [Archive("warhammer-colour", Rec("warhammer-colour/baal-red"))],
            [Archive("citadel-colour", Rec("citadel-colour/baal-red", hex: "#9C1B21", rgb: 156))]);

        Assert.Equal(1, filled);
        Assert.Equal("#9C1B21", Assert.Single(Assert.Single(archives).Paints).Details.Hex);
    }

    /// <summary>
    /// A colour either side has is never overwritten, even when the two disagree: each keeps its
    /// own hex, R/G/B, basis, gradient and family, and nothing is counted as filled.
    /// </summary>
    [Fact]
    public void Share_TwoSidesThatBothHaveAColour_KeepTheirOwn()
    {
        var otherTile = new PaintGradient { Axis = "horizontal", Stops = [new GradientStop { Pos = 0, Hex = "#000000" }, new GradientStop { Pos = 1, Hex = "#FFFFFF" }] };
        (List<BrandArchive> archives, int filled) = RelabelColours.Share(
        [
            Archive("citadel-colour", Rec("citadel-colour/baal-red", hex: "#9C1B21", rgb: 156, gradient: Tile, family: "Crimson")),
            Archive("warhammer-colour", Rec("warhammer-colour/baal-red", hex: "#A01C22", rgb: 160, basis: "gw-tile", gradient: otherTile, family: "Red")),
        ], []);

        Assert.Equal(0, filled);
        PaintDetails citadel = archives[0].Paints[0].Details;
        PaintDetails warhammer = archives[1].Paints[0].Details;
        Assert.Equal(("#9C1B21", 156, null, "Crimson"), (citadel.Hex, citadel.R, citadel.HexBasis, citadel.ColourFamily));
        Assert.Same(Tile, citadel.Gradient);
        Assert.Equal(("#A01C22", 160, "gw-tile", "Red"), (warhammer.Hex, warhammer.R, warhammer.HexBasis, warhammer.ColourFamily));
        Assert.Same(otherTile, warhammer.Gradient);
    }
}
