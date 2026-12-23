using WarHub.PaintCatalog.Tool.Configuration;
using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

/// <summary>
/// The brand-keyed rules are keyed by SLUG, and the Citadel Colour arms apply to Warhammer Colour
/// as well -- GW sells one range under both labels (spec #252 section 3). Tone Pro is a Warhammer
/// Colour set: a colour range of type Standard and finish Matte, whose two Tech Pro mediums take
/// the role medium.
/// </summary>
public class GwBrandClassificationTests
{
    private static Paint P(string set, string name) => new() { Name = name, Set = set, R = 1, G = 2, B = 3, Hex = "#010203" };

    [Theory]
    [InlineData("Base", "Base")]
    [InlineData("Contrast", "Contrast")]
    [InlineData("Spray", "Spray")]
    [InlineData("Tone Pro", "Standard")]
    public void Type_TheCitadelArmAppliesToBothGwSlugs(string set, string expected)
    {
        Assert.Equal(expected, PaintTypeClassifier.Classify("citadel-colour", set, "Any", RoleClassifier.Colour));
        Assert.Equal(expected, PaintTypeClassifier.Classify("warhammer-colour", set, "Any", RoleClassifier.Colour));
    }

    [Theory]
    [InlineData("Tone Pro", "Doomfire Flame 3", "Matte")]
    [InlineData("Tone Pro", "Shading Medium", "Matte")]
    [InlineData("Contrast", "Baal Red", "Matte")]
    // The metallic checks run first, so a metallic tone still says so ("unless the existing
    // vocabulary says otherwise").
    [InlineData("Tone Pro", "Retributor Gold 4", "Metallic")]
    public void Finish_ToneProIsMatte_UnlessAMetallicRuleSaysOtherwise(string set, string name, string expected)
    {
        bool metallic = FinishClassifier.IsMetallic("warhammer-colour", set, name, RoleClassifier.Colour);
        Assert.Equal(expected, FinishClassifier.Classify("warhammer-colour", set, name, metallic));
    }

    [Theory]
    [InlineData("Tone Pro", "Blending Medium", RoleClassifier.Medium)]
    [InlineData("Tone Pro", "Shading Medium", RoleClassifier.Medium)]
    [InlineData("Tone Pro", "Doomfire Flame 3", RoleClassifier.Colour)]
    [InlineData("Spray", "Chaos Black", RoleClassifier.Primer)]
    [InlineData("Spray", "Munitorum Varnish", RoleClassifier.Varnish)]
    [InlineData("Technical", "Stirland Mud", RoleClassifier.Texture)]
    [InlineData("Air", "Air Caste Thinner", RoleClassifier.Medium)]
    public void Role_TheCitadelArmAppliesToWarhammerColour_AndKnowsTonePro(string set, string name, string expected)
    {
        Assert.Equal(expected, RoleClassifier.Classify("warhammer-colour", set, name));
        Assert.Equal(expected, RoleClassifier.Classify("citadel-colour", set, name));
    }

    /// <summary>
    /// `Shading Medium` needed its qualifier: `shade medium` was in the list and `shading` was not,
    /// so the name fell through to `colour`. No committed record is named so (measured 2026-12-20
    /// over data/paints/brands), so the widening moves nothing already archived.
    /// </summary>
    [Fact]
    public void Role_ShadingMediumIsAMediumInAnyRange()
    {
        Assert.Equal(RoleClassifier.Medium, RoleClassifier.Classify("vallejo", "Auxiliaries", "Shading Medium"));
    }

    [Theory]
    [InlineData("Base", 12, "pot")]
    [InlineData("Air", 24, "pot")]
    [InlineData("Shade", 18, "pot")]
    [InlineData("Spray", 400, "spray")]
    public void VolumeTable_TheCitadelRowsApplyToWarhammerColour(string set, int volume, string container)
    {
        Paint enriched = VolumeEnricher.Enrich(P(set, "Any"), BrandRegistry.WarhammerColour);
        Assert.Equal((volume, container), (enriched.VolumeMl, enriched.Packaging));
    }

    /// <summary>No row states a Tone Pro pot size: the roster states it per release.</summary>
    [Fact]
    public void VolumeTable_HasNoToneProRow()
    {
        Assert.Null(VolumeTable.Lookup(BrandRegistry.WarhammerColour, "Tone Pro"));
    }

    [Fact]
    public void Rules_AreKeyedBySlug_NotByDisplayName()
    {
        Assert.Null(VolumeTable.Lookup("Citadel Colour", "Base"));
        // A display name reaches no row of the table, and the guess reads a Shade range as a wash.
        Assert.Equal("Wash", PaintTypeClassifier.Classify("Citadel Colour", "Shade", "Any", RoleClassifier.Colour));
        Assert.Equal("Shade", PaintTypeClassifier.Classify("citadel-colour", "Shade", "Any", RoleClassifier.Colour));
    }
}
