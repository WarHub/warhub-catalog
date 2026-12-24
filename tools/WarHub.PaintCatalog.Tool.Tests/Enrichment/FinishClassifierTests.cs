using WarHub.PaintCatalog.Tool.Enrichment;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class FinishClassifierTests
{
    private static string? Finish(string brand, string range, string name, bool? stated = null, string? colourFamily = null, string role = RoleClassifier.Colour) =>
        FinishClassifier.Classify(brand, range, name, FinishClassifier.IsMetallic(brand, range, name, role, stated, colourFamily));

    [Theory]
    [InlineData("Gold")]
    [InlineData("Old Gold")]
    [InlineData("Gun Metal")]
    [InlineData("Shining Mithril")]
    [InlineData("Aluminum (Metallic)")]
    [InlineData("Duraluminum")]
    [InlineData("Metallic Blue")]
    [InlineData("Iridescent Cherry")]
    [InlineData("Pearl Red")]
    [InlineData("Tinplate 17ml")]
    [InlineData("Gilt Metal -85-")]
    [InlineData("Plate Mail Metal")]
    [InlineData("Leadbelcher")]
    [InlineData("Ironbreaker")]
    [InlineData("Plate Armour")]
    [InlineData("Golden Armor")]
    [InlineData("Auryn")]
    public void ANameThatIsAMetal_IsAMetallic(string name) => Assert.True(FinishClassifier.SaysMetallic(name));

    [Theory]
    [InlineData("Bronze Green")]
    [InlineData("Bronze Flesh Tone")]
    [InlineData("Silver Grey No.28")]
    [InlineData("Gold Yellow (RLM 04 Gelb)")]
    [InlineData("Steel Legion Drab")]
    [InlineData("Red Iron Oxide")]
    [InlineData("Heavy Titanium White")]
    [InlineData("Unbleached Titanium")]
    [InlineData("Copper Verdigris")]
    [InlineData("NMM Gold Base")]
    [InlineData("Gloss Black Base for Chrome")]
    [InlineData("Ironclad Grey")]
    [InlineData("Pearl Grey")]
    [InlineData("Golden Yellow")]
    public void AColourCalledAfterAMetal_IsNot(string name) => Assert.False(FinishClassifier.SaysMetallic(name));

    /// <summary>
    /// Reaper files `Ruby Red` with its metallics, and `Tarnished Copper`, of its "NMM Copper
    /// Colors", with its ordinary paints. GW files its metallics under the metal.
    /// </summary>
    [Fact]
    public void TheMakerDecides_BeforeTheNameDoes()
    {
        Assert.Equal("Metallic", Finish("reaper", "Master Series Paints Core Colors", "Ruby Red", stated: true));
        Assert.Equal("Matte", Finish("reaper", "Master Series Paints Core Colors", "Tarnished Copper", stated: false));
        Assert.Equal("Metallic", Finish("warhammer-colour", "Layer", "Skullcrusher", colourFamily: "Brass"));
        Assert.Equal("Matte", Finish("warhammer-colour", "Base", "Silver Lining", colourFamily: "Grey"));
    }

    [Theory]
    [InlineData("vallejo", "Metal Color", "Exhaust Manifold", "Metallic")]
    [InlineData("green-stuff-world", "Chameleon Colorshift Metallic", "Evil Forest", "Metallic")]
    [InlineData("turbo-dork", "Turbo Dork", "Redrum", "Metallic")]
    // A metal in a see-through range is a colour, except in the lines that do include metallics.
    [InlineData("vallejo", "Xpress Color", "Starship Steel", "Matte")]
    [InlineData("reaper", "Master Series Paints Core Colors Wash", "Steel Wash", "Matte")]
    [InlineData("army-painter", "Speedpaint Set 2.0", "Aztec Gold", "Metallic")]
    [InlineData("army-painter", "Speedpaint Set 2.0", "Glittering Loot", "Metallic")]
    public void ARangeSaysWhetherItsMetalsAreMetallics(string brand, string range, string name, string expected) =>
        Assert.Equal(expected, Finish(brand, range, name));

    [Fact]
    public void WhatIsSoldWithTheMetallics_IsNotAllMetallic()
    {
        Assert.Equal("Gloss", Finish("vallejo", "Metal Color", "Gloss Metal Varnish", role: RoleClassifier.Varnish));
        Assert.Equal("Gloss", Finish("ak-interactive", "Xtreme Metal", "Xtreme Metal Black Base 30ml"));
    }

    [Theory]
    [InlineData("citadel-colour", "Technical", "Ardcoat Gloss Varnish", "Gloss")]
    [InlineData("citadel-colour", "Technical", "Stormshield", "Satin")]
    [InlineData("citadel-colour", "Spray", "Purity Seal", "Satin")]
    [InlineData("citadel-colour", "Technical", "Spiritstone Red", "Gloss")]
    [InlineData("citadel-colour", "Shade", "Nuln Oil Gloss", "Gloss")]
    [InlineData("citadel-colour", "Shade", "Nuln Oil", "Matte")]
    [InlineData("vallejo", "Model Color", "Glossy Black", "Gloss")]
    [InlineData("tamiya", "Acrylics Mini Gloss", "Semi gloss black", "Satin")]
    [InlineData("tamiya", "Acrylics Mini Flat", "Buff", "Matte")]
    [InlineData("army-painter", "Warpaints", "Ultramarine Blue", "Matte")]
    // What the maker says of the whole range.
    [InlineData("ak-interactive", "Dual Exo", "Tauro Red", "Satin")]
    [InlineData("vallejo", "True Metallic Metal", "Gold Shade", "Satin", false)]
    [InlineData("ak-interactive", "Dual Exo Scenery", "Mud Brown", "Matte")]
    [InlineData("ak-interactive", "Pastes & Textures", "Water Gel Swamp Green", "Gloss")]
    [InlineData("ak-interactive", "Pastes & Textures", "Water Foam", "Matte")]
    [InlineData("vallejo", "Diorama FX", "Still Water 35 ml", "Gloss")]
    [InlineData("vallejo", "Weathering FX", "Wet Effects", "Gloss")]
    [InlineData("army-painter", "Quickshade Dip", "Strong Tone", "Gloss")]
    // Scale-model makers print sheens that differ from paint to paint, so where nothing states one, it is unknown.
    [InlineData("italeri", "Acrylic Paint", "Grau RLM 02", null)]
    [InlineData("tamiya", "Lacquer Paint", "Buff", null)]
    [InlineData("mission-models", "Mission Models", "Olive Drab US Army", null)]
    [InlineData("mission-models", "Mission Models", "Flat Clear Coat", "Matte")]
    [InlineData("mr-hobby", "Mr Color", "Aircraft Gray", null)]
    [InlineData("mr-paint", "Lacquer", "Dark Sea Grey BS 638", null)]
    [InlineData("mr-paint", "Lacquer", "Exhaust Soot Matt", "Matte")]
    [InlineData("revell", "Auxiliaries", "Color Mix", null)]
    [InlineData("ak-real-color", "Real Colors - Military (Dropper)", "NATO Green", null)]
    [InlineData("ak-real-color", "Real Colors - Standard (Dropper)", "Flat Black RAL 9005", "Matte")]
    public void TheSheenIsWhatTheRangeOrNameStates(string brand, string range, string name, string? expected, bool? stated = null) =>
        Assert.Equal(expected, Finish(brand, range, name, stated: stated));
}
