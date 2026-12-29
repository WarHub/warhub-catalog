using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

public class LooksTests
{
    /// <summary>What a name or a range says, and the names that only sound like it.</summary>
    [Theory]
    [InlineData("Red", "Base", "")]
    [InlineData("Bronze", "Base", "Metallic")]
    [InlineData("Red", "Metals", "Metallic")]
    [InlineData("Black Base", "Metals", "")]
    [InlineData("Metal Varnish", "Base", "")]
    [InlineData("Silver Primer", "Metals", "")]
    [InlineData("Mirror Silver", "Base", "Metallic Chrome")]
    [InlineData("Chrome", "Base", "Metallic Chrome")]
    [InlineData("Silverchrome", "Metals", "Metallic Chrome")]
    [InlineData("Chrome Silver", "Metals", "Metallic")]
    [InlineData("Super Chrome Silver 2", "Metals", "Metallic Chrome")]
    [InlineData("Blue Green Flip", "Base", "ColourShift")]
    [InlineData("Chrome Yellow", "Base", "")]
    [InlineData("Pearl White", "Base", "Pearl")]
    [InlineData("Pearl Gold", "Base", "Metallic Pearl")]
    [InlineData("Pearl Red", "Metals", "Pearl")]
    [InlineData("Red", "Pearlescent", "Pearl")]
    [InlineData("Red", "Pearl & Metallic", "")]
    [InlineData("Pearl Grey", "Base", "")]
    [InlineData("Pearl Gray FS26493", "Base", "")]
    [InlineData("Pearl Dark Grey", "Base", "Pearl")]
    [InlineData("Red", "Pearl-Pen", "")]
    [InlineData("Iridescent Medium", "Base", "Pearl")]
    [InlineData("Red", "Shifts", "ColourShift")]
    [InlineData("Interference Gold", "Base", "ColourShift")]
    [InlineData("Duochrome Blue Green", "Base", "ColourShift")]
    [InlineData("Holographic Pearl", "Metals", "ColourShift")]
    [InlineData("Iridescent pink/gold", "Base", "ColourShift")]
    [InlineData("Glitter Green", "Metals", "Glitter")]
    [InlineData("Gold Glitter", "Metals", "Metallic Glitter")]
    [InlineData("Glittering Loot", "Base", "Metallic")]
    [InlineData("Metal Flake Red", "Metals", "Glitter")]
    [InlineData("Neon Pink", "Base", "Fluorescent")]
    [InlineData("Red", "Fluo", "Fluorescent")]
    [InlineData("Luminous Red (RAL 3024)", "Base", "Fluorescent")]
    [InlineData("Luminous Flesh", "Base", "")]
    [InlineData("Equipment Black Light", "Base", "")]
    [InlineData("Glow in the Dark", "Base", "Glow")]
    [InlineData("Bugman's Glow", "Base", "")]
    [InlineData("Fluorescent Cleaner", "Base", "")]
    public void The_name_and_the_range_say_what_a_paint_does_besides_its_colour(string name, string set, string expected) =>
        Assert.Equal(expected, string.Join(' ', Made(name, set).Details.Effects));

    [Fact]
    public void The_makers_file_knows_better_than_a_name()
    {
        var small = new Small
        {
            Maker = """
                names:
                  - {name: '^chameleon orange', effects: []}
                  - {name: '^abyss', effects: [glitter, colour-shift]}
                  - {name: '^lake', opacity: semi-transparent}
                  - {name: '^comet', finish: Metallic}
                  - {name: '^meteor', type: Colorshift}
                """,
            Overrides = """
                additions:
                  acme: [{name: Green, set: Lights}, {name: Neon Red, set: Lights}, {name: Chameleon Orange, set: Veils}, {name: Abyss, set: Veils}, {name: Lake, set: Veils}, {name: Comet, set: Veils}, {name: Meteor, set: Metals}]
                """,
        };
        Assert.Equal([Effect.Glow], small["acme/green"].Details.Effects);
        Assert.Equal([Effect.Fluorescent, Effect.Glow], small["acme/neon-red"].Details.Effects);
        Assert.Empty(small["acme/chameleon-orange"].Details.Effects);
        Assert.Equal([Effect.Metallic], small["acme/comet"].Details.Effects);
        Assert.Equal([Effect.ColourShift], small["acme/meteor"].Details.Effects);
        Assert.Equal([Effect.ColourShift, Effect.Glitter], small["acme/abyss"].Details.Effects);
        Assert.Equal((Opacity.SemiOpaque, Opacity.SemiTransparent), (small["acme/abyss"].Details.Opacity, small["acme/lake"].Details.Opacity));
    }

    [Theory]
    [InlineData("Brown Wash", "Base", Opacity.Transparent)]
    [InlineData("Clear Red", "Base", Opacity.Transparent)]
    [InlineData("Red Ink", "Base", Opacity.Transparent)]
    [InlineData("Red", "Base", null)]
    [InlineData("Gold", "Glazes", null)]
    [InlineData("Clear", "Base", null)]
    public void What_lets_light_through_by_itself_is_transparent_and_of_the_rest_nothing_is_said(string name, string set, Opacity? expected) =>
        Assert.Equal(expected, Made(name, set).Details.Opacity);

    [Fact]
    public void The_makers_word_decides_and_an_ink_for_artists_needs_it()
    {
        const string Rest = "source: mfr-acme, sourceUrl: https://a";
        var small = new Small { Maker = "madeFor: art", Additions = $"[{{name: Red Ink, set: Base, opacity: opaque, {Rest}}}, {{name: Blue Ink, set: Base, {Rest}}}, {{name: Clear Red, set: Base, {Rest}}}, {{name: Transparent Umber, set: Inks, {Rest}}}]" };
        Assert.Equal(Opacity.Transparent, small["acme/transparent-umber"].Details.Opacity);
        Assert.Equal((Opacity.Opaque, null, Opacity.Transparent), (small["acme/red-ink"].Details.Opacity, small["acme/blue-ink"].Details.Opacity, small["acme/clear-red"].Details.Opacity));
        var known = new Small { Upstream = ["Red|A1|Base|#FF0000"], Enrich = $"{{Red|Base: {{opacity: semi-opaque, {Rest}}}}}" };
        Assert.Equal(Opacity.SemiOpaque, known.Paint.Details.Opacity);
    }

    [Theory]
    [InlineData("Chameleon Blue to Violet", "blue, violet")]
    [InlineData("Bright Gold/Brown", "bright gold, brown")]
    [InlineData("Green / Red / Blue", "green, red, blue")]
    [InlineData("C.T. Interference Green-Blue", "green, blue")]
    [InlineData("Flair Fuchsia/Gold", "fuchsia, gold")]
    [InlineData("Aqua Fuchsia", "aqua, fuchsia")]
    [InlineData("Green/Blue Violet", "green, blue violet")]
    [InlineData("Blue Violet Flash", "")]
    [InlineData("Cobalt Blue", "")]
    [InlineData("Green Pearl", "")]
    [InlineData("Blue Green Flip", "blue, green")]
    [InlineData("Prism Blue Black", "blue, black")]
    [InlineData("Pearl/Violet", "pearl, violet")]
    [InlineData("Interference Blue (Fine)", "")]
    [InlineData("Emerald Getaway", "")]
    [InlineData("Spray Chameleon Pinky Blue 400ml", "")]
    public void A_shifting_paint_has_the_hues_that_its_name_gives(string name, string expected) =>
        Assert.Equal(expected, string.Join(", ", Made(name, "Shifts").Details.ShiftColours));

    [Fact]
    public void A_name_with_two_hues_shifts_only_where_the_paint_does() => Assert.Empty(Made("Blue/Violet", "Base").Details.ShiftColours);

    private static Paint Made(string name, string set) => new Small { Overrides = $"{{additions: {{acme: [{{name: \"{name}\", set: \"{set}\"}}]}}}}" }.Paint;
}
