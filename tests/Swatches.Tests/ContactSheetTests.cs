using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class ContactSheetTests
{
    [Fact]
    public void A_reading_is_shown_beside_its_colour_in_the_order_of_the_codes()
    {
        Reading[] readings =
        [
            new("B", 0, Green, Confidence.High, Draw(240, 64, (_, _) => Red)), // shown at half its size
            new("A", 0, Red, Confidence.Medium, Draw(60, 32, (_, _) => Green)),
        ];
        var sheet = RgbImage.Decode(ContactSheet.Of(readings));
        AssertColour(Green, sheet, 140, 20);
        AssertColour(Red, sheet, 300, 20);
        AssertColour(Red, sheet, 230, 64);
        AssertColour(Green, sheet, 300, 64);
        Assert.True(sheet.Crop(new(0, 0, 100, 40)).Spread > 5, "the text is missing");
    }

    [Fact]
    public void A_tile_is_shown_with_its_sample_and_known_colour_and_framed_when_they_differ()
    {
        var release = Yaml.Parse<Release>("{" + TileColoursTests.Release("one", "Any") + "}", "one");
        JudgedTile Judged(TileMeasurement shown, Rgb known) => new(new(release, shown, "", null, IsNew: true), new(known, "archive", null), Red, null, null, "filled");
        var sheet = RgbImage.Decode(ContactSheet.OfTiles(
        [
            Judged(new(TileLayout.Flat, Black, [], Draw(52, 54, (_, _) => Green)), known: Green),
            Judged(new(TileLayout.Horizontal, null, [new(0, Red.Hex), new(1, Green.Hex)], null), known: Red),
        ], limit: 5));
        Rgb[][] shown = [[Green, Black, Black, Red, Green], [White, Red, Green, Red, Red]];
        for (var row = 0; row < shown.Length; row++)
            foreach (var (x, colour) in new[] { 30, 68, 208, 240, 300 }.Zip(shown[row])) AssertColour(colour, sheet, x, 30 + 70 * row);
        AssertColour(new Rgb(220, 0, 0), sheet, sheet.Width / 2, 4);
        AssertColour(White, sheet, sheet.Width / 2, 74);
    }

    private static void AssertColour(Rgb expected, RgbImage sheet, int x, int y) => Assert.InRange(expected.DistanceTo(sheet[x, y]), 0, 40);
}
