using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class PdfCellsReaderTests
{
    private static readonly Rgb Badge = new(0xEE, 0x1D, 0x23);
    private static readonly PdfCells Chart = new()
    {
        Id = "list", Url = "file://list", Pages = [0], Badge = Badge.Hex, BarePrefix = new Dictionary<int, string>(),
        Chip = new(28, 46, 18, 30),
    };

    [Theory]
    [InlineData("UG 02 SG", "", "UG02")]
    [InlineData("LAC 1 0 1 S G", "", "LAC101")]
    [InlineData("NGA 01 3/4M", "", "NGA01")]
    [InlineData("12 M", "H", "H12")]
    [InlineData("12", "", "12")]
    [InlineData("CL104（光沢）", "", "CL104")]
    [InlineData("NEW", "H", null)]
    [InlineData("(UG02)", "", null)]
    public void A_label_starts_with_the_code(string label, string barePrefix, string? code) => Assert.Equal(code, PdfCellsReader.ReadCode(label, barePrefix));

    [Theory]
    [InlineData("C1", "1")]
    [InlineData("UG02", "UG2")]
    [InlineData("CL01", "CL1")]
    [InlineData("SP-7", "SP-7")]
    public void One_code_has_one_canonical_spelling(string code, string canonical) => Assert.Equal(canonical, PdfCellsReader.Canonical(code));

    [Fact]
    public void A_chip_takes_the_code_to_its_left_in_the_catalogs_spelling()
    {
        // The page shows the right half of a spread, and text and shapes are placed on the whole sheet.
        var pdf = new TestPdf().Page(shownFrom: 200)
            .Box(Red, 230, 20, 36, 24).Text("UG", 212, 20).Text("02", 211, 29).Text("SG", 210, 37)
            .Box(Green, 300, 20, 36, 24).Text("UG2", 282, 20) // repeated in a set
            .Picture(Green, 230, 70, 36, 24).Text("07", 226.5, 66.5) // reaches into the chip and stands a little higher
            .Path(Red, [(230, 120), (266, 120), (266, 144), (230, 144)], [(300, 120), (336, 120), (336, 144), (300, 144)])
                .Text("GX", 208, 121.5).Text("1", 220, 121) // printed a little higher than the letters, on their line
                .Text("GX", 278, 121).Text("2", 290, 121)
            .Box(Green, 150, 20, 36, 24).Text("66", 132, 20) // on the half that is not shown
            .Box(Green, 300, 70, 36, 24); // no label
        var readings = PdfCellsReader.Read(pdf.ToBytes(), Chart with { BarePrefix = new Dictionary<int, string> { [0] = "H" } }, ["UG02", "UG2"]);
        Assert.Equal([("UG2", Red), ("GX1", Red), ("GX2", Red), ("H07", Green)], readings.Select(r => (r.Label, r.Colour)));
    }

    [Theory]
    [InlineData(28, 24)]
    [InlineData(46, 24)]
    [InlineData(36, 18)]
    [InlineData(36, 30)]
    public void A_shape_of_another_size_is_no_chip(double width, double height) =>
        Assert.Empty(PdfCellsReader.Read(new TestPdf().Page().Box(Red, 40, 20, width, height).Text("1", 30, 20).ToBytes(), Chart, []));

    [Fact]
    public void A_flat_chip_is_its_colour_under_a_badge()
    {
        var pdf = new TestPdf().Page().Box(Green, 40, 20, 36, 24).Box(Badge, 40, 20, 14, 24).Text("1", 30, 20);
        var reading = Assert.Single(PdfCellsReader.Read(pdf.ToBytes(), Chart, []));
        Assert.Equal((Green, Confidence.High), (reading.Colour, reading.Confidence));
    }

    [Fact]
    public void A_gradient_is_read_where_it_is_darkest_but_not_on_the_badge()
    {
        var pdf = new TestPdf().Page().Box(White, 40, 20, 36, 24);
        for (var i = 0; i < 36; i++) pdf.Box(new Rgb((byte)(200 - i), (byte)(100 + 3 * i), (byte)(110 + 3 * i)), 40 + i, 20, 1, 24); // the eye sees green best
        pdf.Box(Badge, 60, 20, 6, 24).Text("1", 30, 20);
        var reading = Assert.Single(PdfCellsReader.Read(pdf.ToBytes(), Chart, []));
        Assert.Equal(Confidence.Medium, reading.Confidence);
        Assert.InRange(reading.Colour.DistanceTo(new Rgb(192, 124, 134)), 0, 6); // the darkest points inside the inset start at the eighth stripe
    }

    [Fact]
    public void The_rectangle_of_a_chip_is_measured_not_the_outline_around_it()
    {
        TestPdf[] outlines =
        [
            new TestPdf().Page().RoundedBox(Black, 39, 19.5, 40, 25),
            new TestPdf().Page().Path(Black, [(39, 19.5), (79, 19.5), (78, 44.5), (40, 44.5)]), // its sides slant
            new TestPdf().Page().Path(Black, [(39, 19.5), (79, 20), (79, 44), (39, 44.5)]), // its top and bottom do
        ];
        foreach (var outline in outlines)
        {
            var reading = Assert.Single(PdfCellsReader.Read(outline.Box(Red, 40, 20, 36, 24).Text("1", 30, 20).ToBytes(), Chart, []));
            Assert.Equal((45, 30), (reading.Crop.Width, reading.Crop.Height)); // three fifths of 36 by 24 points
        }
    }
}
