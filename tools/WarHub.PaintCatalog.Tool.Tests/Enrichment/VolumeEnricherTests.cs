using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class VolumeEnricherTests
{
    private static Paint MakePaint(string set) => new()
    {
        Name = "Test Paint",
        Set = set,
        R = 100,
        G = 100,
        B = 100,
        Hex = "#646464"
    };

    [Theory]
    [InlineData("citadel-colour", "Base", 12, "pot")]
    [InlineData("citadel-colour", "Layer", 12, "pot")]
    [InlineData("citadel-colour", "Shade", 18, "pot")]
    [InlineData("citadel-colour", "Contrast", 18, "pot")]
    [InlineData("citadel-colour", "Technical", 24, "pot")]
    [InlineData("citadel-colour", "Spray", 400, "spray")]
    [InlineData("citadel-colour", "Dry", 12, "pot")]
    // 24, not 12: measured 926/926 `AIR: … (24ML)` rows across every committed trade
    // workbook, zero at 12. See the rule comment in VolumeTable.
    [InlineData("citadel-colour", "Air", 24, "pot")]
    public void Enrich_Citadel_CorrectVolume(string brand, string set, int expectedVolume, string expectedPackaging)
    {
        Paint paint = MakePaint(set);

        Paint enriched = VolumeEnricher.Enrich(paint, brand);

        Assert.Equal(expectedVolume, enriched.VolumeMl);
        Assert.Equal(expectedPackaging, enriched.Packaging);
    }

    [Theory]
    [InlineData("vallejo", "Model Color", 18, "dropper")]
    [InlineData("vallejo", "Game Color", 18, "dropper")]
    [InlineData("vallejo", "Model Air", 18, "dropper")]
    [InlineData("vallejo", "Mecha Color", 18, "dropper")]
    [InlineData("vallejo", "Panzer Aces", 17, "dropper")] // left the range before the 18 ml label
    [InlineData("vallejo", "Pigment FX", 35, "jar")]
    [InlineData("vallejo", "Hobby Paint", 400, "spray")]
    [InlineData("vallejo", "Weathering FX", 40, "jar")]
    [InlineData("vallejo", "Metal Color", 32, "dropper")]
    [InlineData("vallejo", "Xpress Color", 18, "dropper")]
    public void Enrich_Vallejo_CorrectVolume(string brand, string set, int expectedVolume, string? expectedPackaging)
    {
        Paint paint = MakePaint(set);

        Paint enriched = VolumeEnricher.Enrich(paint, brand);

        Assert.Equal(expectedVolume, enriched.VolumeMl);
        Assert.Equal(expectedPackaging, enriched.Packaging);
    }

    // Green Stuff World's brand-wide rule is a 17 ml dropper, which was wrong for 79 records --
    // measured 2026-08-06 against each one's own barcode in the mfr-greenstuffworld evidence. 64 of
    // them are these five sets; the other 15 sit in mixed-volume sets and are asserted per record
    // in data/paints/overrides.yaml. See the rule comment in VolumeTable.
    [Theory]
    [InlineData("Flexible", 240, "dropper")]
    [InlineData("Dry Brush", 30, "dropper")]
    [InlineData("Spray Primer", 400, "spray")]
    [InlineData("Chameleon Spray", 400, "spray")]
    [InlineData("Chrome Spray", 400, "spray")]
    public void Enrich_GreenStuffWorld_SetSpecificRulesBeatTheBrandWideDefault(
        string set, int expectedVolume, string expectedPackaging)
    {
        // This is the ordering test as much as the value test. `Lookup` returns on the FIRST rule
        // matching the brand and the brand-wide rule has a null set list, which matches every set,
        // so a set-specific row placed BELOW it is unreachable and every assertion here comes back
        // 17/dropper. That failure looks exactly like the repair never happening.
        Paint enriched = VolumeEnricher.Enrich(MakePaint(set), "green-stuff-world");

        Assert.Equal(expectedVolume, enriched.VolumeMl);
        Assert.Equal(expectedPackaging, enriched.Packaging);
    }

    // The rules above must not widen the brand's default. `Dipping Inks` is the one that would
    // hurt: it holds 36 records at an evidenced 17 ml (including all 31 pots minted in c709958)
    // beside 33 at an evidenced 60, so any per-set constant for it is wrong for one group or the
    // other -- and the 33 are handled by overrides, which run last.
    [Theory]
    [InlineData("Dipping Inks")]
    [InlineData("Acrylic Colors")]
    [InlineData("Primer")]
    [InlineData("Varnish")]
    [InlineData("Blackest Black")]
    public void Enrich_GreenStuffWorld_UnlistedSetsStillGetTheBrandWideDefault(string set)
    {
        Paint enriched = VolumeEnricher.Enrich(MakePaint(set), "green-stuff-world");

        Assert.Equal(17, enriched.VolumeMl);
        Assert.Equal("dropper", enriched.Packaging);
    }

    // Xtreme Metal landed 2026-08-09 with no rule and took AK's brand-wide 17 ml, contradicting
    // every one of its own record names ("Xtreme Metal Aluminium 30ml" published as volumeMl 17).
    // Measured 2026-08-11: 23 of 23 state 30 in the name, 23 of 23 carried 17.
    [Fact]
    public void Enrich_AkInteractive_XtremeMetalBeatsTheBrandWideDefault()
    {
        // Ordering test as much as a value test, same as the Green Stuff World pair above: AK's
        // brand-wide row has a null set list and so matches everything, and `Lookup` returns on
        // the FIRST match. A row for this set placed below it can never fire, and the failure
        // reads as 17/dropper -- indistinguishable from the repair never having been made.
        Paint enriched = VolumeEnricher.Enrich(MakePaint("Xtreme Metal"), "ak-interactive");

        Assert.Equal(30, enriched.VolumeMl);
        Assert.Equal("dropper", enriched.Packaging);
    }

    [Theory]
    [InlineData("Figures (3rd Gen)", 18, "dropper")]
    [InlineData("Weathering Effects", 35, "jar")]
    [InlineData("AFV", 17, "dropper")] // the range before the 3rd Gen, 17 ml
    public void Enrich_AkInteractive_SizesByRange(string set, double volume, string container)
    {
        Paint enriched = VolumeEnricher.Enrich(MakePaint(set), "ak-interactive");

        Assert.Equal(volume, (double)enriched.VolumeMl!);
        Assert.Equal(container, enriched.Packaging);
    }

    // The table gives a range its usual size. A paint that states its own keeps it: AK sells the
    // Quick Gen medium at 18 ml and at 60 ml.
    [Fact]
    public void Enrich_ThePaintsOwnSize_BeatsItsRanges()
    {
        Paint paint = MakePaint("Quick Gen") with { VolumeMl = 60, Packaging = "bottle" };

        Paint enriched = VolumeEnricher.Enrich(paint, "ak-interactive");

        Assert.Equal(60, (double)enriched.VolumeMl!);
        Assert.Equal("bottle", enriched.Packaging);
    }

    [Fact]
    public void Enrich_ArmyPainter_18mlDropper()
    {
        Paint paint = MakePaint("Warpaints");

        Paint enriched = VolumeEnricher.Enrich(paint, "army-painter");

        Assert.Equal(18, enriched.VolumeMl);
        Assert.Equal("dropper", enriched.Packaging);
    }

    // A brand's usual bottle was stamped on its spray cans, tubes and larger jars until 2026-12-23.
    [Theory]
    [InlineData("army-painter", "Warpaints Air", 18, "dropper")]
    [InlineData("army-painter", "Warpaints Primer", 400, "spray")]
    [InlineData("army-painter", "D&D Underdark Set", 12, "dropper")]
    [InlineData("tamiya", "Tamiya Spray", 100, "spray")]
    [InlineData("tamiya", "Lacquer Paint", 10, "jar")]
    [InlineData("humbrol", "Humbrol Aerosol Sprays - Matt", 150, "spray")]
    [InlineData("humbrol", "Humbrol Acrylics - Gloss", 14, "dropper")]
    [InlineData("mr-hobby", "Mr Color Spray", 100, "spray")]
    [InlineData("mr-hobby", "Mr Color GX", 18, "jar")]
    [InlineData("mr-hobby", "Mr Color Super Metallic", 18, "jar")]
    [InlineData("mr-hobby", "Mr Color Super Metallic 2", 10, "jar")]
    [InlineData("scale75", "Artist Range", 20, "tube")]
    [InlineData("scale75", "Primers", 60, "bottle")]
    [InlineData("scale75", "Soil Works", 30, "bottle")]
    [InlineData("scale75", "Scale Color Range", 17, "dropper")]
    [InlineData("ammo-mig", "Washes", 35, "jar")]
    [InlineData("ammo-mig", "Acrylics", 17, "dropper")]
    [InlineData("coat-darmes", "Military Range", 18, "pot")]
    public void Enrich_ARangeInAnotherContainer_BeatsTheBrandsDefault(string brand, string set, int volume, string container)
    {
        Paint enriched = VolumeEnricher.Enrich(MakePaint(set), brand);

        Assert.Equal(volume, enriched.VolumeMl);
        Assert.Equal(container, enriched.Packaging);
    }

    [Fact]
    public void Enrich_Monument_22mlDropper()
    {
        Paint paint = MakePaint("Pro Acryl");

        Paint enriched = VolumeEnricher.Enrich(paint, "monument-pro-acryl");

        Assert.Equal(22, enriched.VolumeMl);
        Assert.Equal("dropper", enriched.Packaging);
    }

    [Fact]
    public void Enrich_UnknownBrand_LeavesVolumeNull()
    {
        Paint paint = MakePaint("Unknown Set");

        Paint enriched = VolumeEnricher.Enrich(paint, "Unknown Brand");

        Assert.Null(enriched.VolumeMl);
        Assert.Null(enriched.Packaging);
    }

    [Fact]
    public void Enrich_DiscontinuedSet_StillGetsVolume()
    {
        Paint paint = MakePaint("Foundation (discontinued)");

        Paint enriched = VolumeEnricher.Enrich(paint, "citadel-colour");

        // VolumeTable should handle stripping "(discontinued)" suffix
        Assert.NotNull(enriched.VolumeMl);
    }

    [Theory]
    [InlineData("citadel-colour", "Base")]
    [InlineData("green-stuff-world", "Primer")]
    [InlineData("vallejo", "Pigment FX")]
    [InlineData("Unknown Brand", "Unknown Set")]
    public void Enrich_NoRuleInTheTableStatesAMass(string brand, string set)
    {
        // The table CAN carry a weight since 2026-08-06 (VolumeRule gained a trailing `int?
        // WeightG`) and deliberately carries none: measured across 8,547 records, no (brand, set)
        // is weight-sold as a range, and the only two weight-sold records sit in the genuinely
        // mixed Green Stuff World `Primer` set which no constant can describe. `Pigment FX` is
        // here because it is the tempting one -- dry powder, which Vallejo nonetheless sells and
        // labels by volume, 35 ml.
        Assert.Null(VolumeEnricher.Enrich(MakePaint(set), brand).WeightG);
    }

    [Fact]
    public void Enrich_LeavesAnAlreadyStatedMassAloneWhenNoRuleMatches()
    {
        // Ordering insurance. VolumeEnricher runs first in the chain today (PaintCatalogApp.cs:223)
        // so nothing has stated a mass by the time it fires; if that ever stops being true, an
        // unmatched brand must still not silently drop one.
        Paint carried = MakePaint("Unknown Set") with { WeightG = 250 };

        Assert.Equal(250, VolumeEnricher.Enrich(carried, "Unknown Brand").WeightG);
    }

    [Fact]
    public void Enrich_PreservesOtherFields()
    {
        Paint paint = new()
        {
            Name = "Test Paint",
            ProductCode = "70.950",
            Set = "Model Color",
            R = 100,
            G = 100,
            B = 100,
            Hex = "#646464",
            IsDiscontinued = true
        };

        Paint enriched = VolumeEnricher.Enrich(paint, "vallejo");

        Assert.Equal("Test Paint", enriched.Name);
        Assert.Equal("70.950", enriched.ProductCode);
        Assert.Equal("Model Color", enriched.Set);
        Assert.Equal(100, enriched.R);
        Assert.True(enriched.IsDiscontinued);
    }
}
