using WarHub.PaintCatalog.Tool.Configuration;
using WarHub.PaintCatalog.Tool.Enrichment;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class PaintTypeClassifierTests
{
    private static string Type(string brand, string range, string name = "Any", string role = RoleClassifier.Colour, string? stated = null, bool metallic = false) =>
        PaintTypeClassifier.Classify(brand, range, name, role, stated, metallic);

    [Theory]
    [InlineData("citadel-colour", "Base", "Base")]
    [InlineData("citadel-colour", "Shade", "Shade")]
    [InlineData("citadel-colour", "Edge", "Layer")]
    [InlineData("citadel-colour", "Foundation (discontinued)", "Base")]
    [InlineData("citadel-colour", "Foundation Wash (discontinued)", "Wash")]
    [InlineData("warhammer-colour", "Contrast", "Contrast")]
    [InlineData("warhammer-colour", "Tone Pro", "Standard")]
    [InlineData("vallejo", "Model Color", "Standard")]
    [InlineData("vallejo", "Model Air", "Air")]
    [InlineData("vallejo", "Metal Color", "Metallic")]
    [InlineData("vallejo", "Xpress Color Intense", "Contrast")]
    [InlineData("vallejo", "Wash FX", "Wash")]
    [InlineData("vallejo", "Weathering FX", "Technical")]
    [InlineData("vallejo", "Hobby Paint", "Spray")]
    [InlineData("army-painter", "Warpaints Fanatic", "Standard")]
    [InlineData("army-painter", "Speedpaint Set 2.0", "Contrast")]
    [InlineData("army-painter", "Quickshade Washes Set", "Wash")]
    [InlineData("army-painter", "Warpaints Primer", "Spray")]
    [InlineData("ak-interactive", "Quick Gen", "Contrast")]
    [InlineData("ak-interactive", "Ink (3rd Gen)", "Ink")]
    [InlineData("kimera-kolors", "Velvet Inks", "Ink")]
    [InlineData("mission-models", "Mission Models RC", "Standard")]
    [InlineData("andrea-color", "Andrea Color", "Standard")]
    [InlineData("mr-paint", "Clear", "Transparent")]
    [InlineData("mission-models", "Mission Models Additives", "Technical")]
    [InlineData("secret-weapon-miniatures", "Mech Acrylics", "Standard")]
    [InlineData("secret-weapon-miniatures", "Washes", "Wash")]
    [InlineData("secret-weapon-miniatures", "Weathering Pigments", "Technical")]
    [InlineData("ttcombat", "Candy Coats", "Transparent")]
    [InlineData("ttcombat", "Metallics", "Metallic")]
    [InlineData("ttcombat", "Paints", "Standard")]
    [InlineData("ttcombat", "Spray Primers", "Spray")]
    [InlineData("ttcombat", "Washes", "Wash")]
    [InlineData("kimera-kolors", "Velvet Light Blender", "Ink")]
    [InlineData("kimera-kolors", "Kimera Kolors Signature Blend", "Standard")]
    [InlineData("ak-interactive", "Spray", "Spray")]
    [InlineData("ak-interactive", "Dual Exo", "Standard")]
    [InlineData("army-painter", "GameMaster", "Spray")]
    [InlineData("army-painter", "Quickshade Dip", "Wash")]
    [InlineData("monument-pro-acryl", "Pro Acryl Spray", "Spray")]
    [InlineData("green-stuff-world", "Dipping Inks", "Contrast")]
    [InlineData("green-stuff-world", "Chameleon Colorshift Metallic", "Colorshift")]
    [InlineData("scale75", "Instant Colors Range", "Contrast")]
    [InlineData("warcolours", "Transparent paints", "Transparent")]
    [InlineData("warcolours", "Layer paints", "Standard")]
    [InlineData("mr-hobby", "Mr Clear Color GX", "Transparent")]
    public void ARangeHasItsType(string brand, string range, string expected) => 
        Assert.Equal(expected, Type(brand, range, metallic: expected == "Metallic"));

    /// <summary>Such as the gloss black AK sells under its Xtreme Metal paints.</summary>
    [Fact]
    public void AColourSoldWithTheMetallics_IsStandard() => Assert.Equal("Standard", Type("ak-interactive", "Xtreme Metal"));

    [Theory]
    [InlineData("two-thin-coats", "Acrylic", "Bone Wash", "Wash")]
    [InlineData("two-thin-coats", "Acrylic", "Blue Glaze", "Glaze")]
    [InlineData("two-thin-coats", "Acrylic", "Abyss Blue", "Standard")]
    [InlineData("vallejo", "Model Color", "Smoke Ink", "Ink")]
    [InlineData("vallejo", "Mecha Color", "Light Rust Wash", "Wash")]
    [InlineData("ak-interactive", "Weathering Effects", "Neutral Grey Filter", "Wash")]
    [InlineData("reaper", "Master Series Paints Core Colors", "Clear Red", "Transparent")]
    [InlineData("reaper", "Master Series Paints Core Colors", "Tinted Red Gloss", "Transparent")]
    [InlineData("citadel-colour", "Foundation (discontinued)", "Magenta Ink", "Ink")]
    [InlineData("ammo-mig", "Acrylics", "Crystal Smoke", "Transparent")]
    [InlineData("tamiya", "Acrylics Mini Gloss", "Smoke", "Transparent")]
    [InlineData("scale75", "Warfront Range", "Smoke Gray", "Standard")]
    [InlineData("ammo-mig", "Acrylics", "Washable Rust", "Standard")]
    [InlineData("foundry", "Foundry Paint System", "Drab Shade", "Standard")]
    [InlineData("coat-darmes", "Fantasy Range", "Deadly Nightshade", "Standard")]
    public void AmongPlainColours_TheNameSaysWhichPaintIsNotOne(string brand, string range, string name, string expected) =>
        Assert.Equal(expected, Type(brand, range, name));

    /// <summary>
    /// The linen of an aircraft, not a clear paint; and a GW shelf is GW's word for what is on it,
    /// even where the paint is a clear tint (the equivalence finder reads the name for that).
    /// </summary>
    [Theory]
    [InlineData("ak-interactive", "Air", "Clear Doped Linen", "Air", false)]
    [InlineData("citadel-colour", "Air", "Angron Red Clear", "Air", true)]
    [InlineData("citadel-colour", "Technical", "Soulstone Blue", "Technical", true)]
    public void AShelfKeepsItsType(string brand, string range, string name, string expected, bool clear)
    {
        Assert.Equal(expected, Type(brand, range, name));
        Assert.Equal(clear, PaintTypeClassifier.IsClearTint(brand, name));
    }

    [Fact]
    public void TheMakersOwnWordGoesFirst()
    {
        Assert.Equal("Metallic", Type("turbo-dork", "Turbo Dork", metallic: true));
        Assert.Equal("Colorshift", Type("turbo-dork", "Turbo Dork", stated: "Colorshift", metallic: true));
    }

    [Fact]
    public void AMetallicsName_DescribesTheMetal()
    {
        Assert.Equal("Standard", Type("reaper", "Master Series Paints Core Colors", "Kraken Ink", metallic: true));
        Assert.Equal("Ink", Type("reaper", "Master Series Paints Core Colors", "Black Ink"));
    }

    [Theory]
    [InlineData("army-painter", "Warpaints Fanatic Wash", RoleClassifier.Primer, "Primer")]
    [InlineData("ak-interactive", "Primer (3rd Gen)", RoleClassifier.Varnish, "Varnish")]
    [InlineData("vallejo", "Premium Airbrush Color", RoleClassifier.Varnish, "Varnish")]
    [InlineData("army-painter", "Warpaints Primer", RoleClassifier.Varnish, "Spray")]
    [InlineData("warhammer-colour", "Technical", RoleClassifier.Varnish, "Technical")]
    public void APrimerOrVarnishIsOneInAnyBottle_ButNotInACanOrOnAGwShelf(string brand, string range, string role, string expected) =>
        Assert.Equal(expected, Type(brand, range, role: role));

    /// <summary>The names in these sets do not tell their kinds apart; the sets' contents lists do.</summary>
    [Theory]
    [InlineData("Grimdark Shadow", "Wash")]
    [InlineData("Bloodmoon Red", "Contrast")]
    [InlineData("Grim Rust", "Technical")]
    [InlineData("Ivory White", "Standard")]
    public void TheMasterclassSets_FollowTheirContentsLists(string name, string expected) =>
        Assert.Equal(expected, Type("army-painter", "John Blanche Masterclass", name));

    [Theory]
    [InlineData("Black Tone", "Wash")]
    [InlineData("Military Shade", "Wash")]
    [InlineData("Rust", "Technical")]
    [InlineData("Dark Feldgrau", "Standard")]
    public void TheHistoricalSets_HoldFourWashesAndARust(string name, string expected) =>
        Assert.Equal(expected, Type("army-painter", "Warpaints Historical", name));

    /// <summary>`Burnt Umber/Brown Wash` is an oil titled with what it is used for.</summary>
    [Fact]
    public void AnOil_IsNotTheWashItIsNamedFor() =>
        Assert.Equal("Standard", Type("ak-interactive", "Abteilung 502 Oils", "Burnt Umber/Brown Wash"));

    [Theory]
    [InlineData("Washes", "Wash")]
    [InlineData("Airbrush Color", "Air")]
    [InlineData("Matt Varnishes", "Varnish")]
    [InlineData("Colour Primer Spray", "Spray")]
    [InlineData("Heritage Colours", "Standard")]
    public void ARangeTheTableDoesNotName_IsGuessedFromItsWords(string range, string expected)
    {
        Assert.Null(RangeTypes.Lookup("unknown-brand", range));
        Assert.Equal(expected, Type("unknown-brand", range));
    }
}
