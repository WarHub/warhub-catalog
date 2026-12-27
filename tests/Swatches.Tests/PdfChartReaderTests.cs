using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class PdfChartReaderTests
{
    // The chip is 20 points wide and stands 30 points to the left of its label.
    private static readonly PdfChart Chart = new()
    {
        Id = "chart", Url = "file://chart", CodePattern = @"A[0-9]\d", Pages = [0, 1],
        Sample = new(-30, 0, 20, 20),
    };

    private static string? NoNames(string printed) => throw new InvalidOperationException($"{printed}: this chart prints codes");

    [Fact]
    public void A_code_takes_the_first_chip_beside_one_of_its_labels()
    {
        var pdf = new TestPdf()
            .Page()
                .Text("A01", 100, 20) // an index: no chip here
                .Box(Green, 0, 40, 15, 20).Text("A01", 25, 40) // the page cuts the chip off
                .Box(Red, 70, 60, 20, 20).Text("A01", 100, 60)
                .Box(Green, 170, 60, 20, 20).Text("A011", 200, 60) // of another list
                .Box(Green, 70, 100, 20, 20).Text("A01", 100, 100)
            .Page()
                .Box(Green, 70, 20, 20, 20).Text("A01", 100, 20)
                .Box(Green, 70, 60, 20, 20).Text("A02", 100, 60);
        var readings = PdfChartReader.Read(pdf.ToBytes(), Chart, NoNames);
        Assert.Equal([("A01", Red, 0), ("A02", Green, 1)], readings.Select(r => (r.Label, r.Colour, r.Page)));
        Assert.All(readings, reading => Assert.Equal((25, 25), (reading.Crop.Width, reading.Crop.Height))); // 12 points of the 20
    }

    [Fact]
    public void A_label_may_hold_more_than_the_code()
    {
        var pdf = new TestPdf().Page().Box(Red, 70, 20, 20, 20).Text("A01:", 100, 20).Box(Green, 70, 60, 20, 20).Text("A02", 100, 60);
        var reading = Assert.Single(PdfChartReader.Read(pdf.ToBytes(), Chart with { Pages = [0], CodePattern = "(?<code>A[0-9]+):" }, NoNames));
        Assert.Equal(("A01", Red), (reading.Label, reading.Colour));
    }

    [Fact]
    public void A_label_beside_the_paper_has_no_chip_whatever_is_printed_in_a_corner_of_the_page()
    {
        var pdf = new TestPdf().Page().Box(Black, 0, 0, 20, 20).Box(Black, 0, 199.5, 400, 0.5).Box(new Rgb(250, 250, 250), 70, 60, 20, 20).Text("A01", 100, 60);
        Assert.Empty(PdfChartReader.Read(pdf.ToBytes(), Chart with { Pages = [0] }, NoNames));
    }

    [Fact]
    public void An_uneven_chip_gives_its_middle_colour_and_less_confidence()
    {
        var pdf = new TestPdf().Page().Text("A01", 100, 20).Box(Red, 70, 50, 12, 20).Box(Black, 82, 50, 8, 20);
        var reading = Assert.Single(PdfChartReader.Read(pdf.ToBytes(), Chart with { Pages = [0], Sample = new(-30, 30, 20, 20) }, NoNames));
        Assert.Equal((Red, Confidence.Medium), (reading.Colour, reading.Confidence));
    }

    [Fact]
    public void A_name_is_found_in_its_column_and_repeated_chips_vote()
    {
        var misprint = new Rgb(20, 20, 200);
        var pdf = new TestPdf()
            .Page()
                .Box(misprint, 20, 20, 20, 20).Text("Broken Brick", 50, 20).Box(Green, 120, 20, 20, 20).Text("Moss", 150, 20)
                .Box(Red, 20, 60, 20, 20).Text("Broken-brick", 50, 60).Text("Unknown Name", 150, 60)
            .Page()
                .Box(Red, 20, 20, 20, 20).Text("Broken Brick", 50, 20);
        string? NameOf(string printed) => new[] { "Broken Brick", "Moss" }.FirstOrDefault(name => NameKey.Letters(name) == NameKey.Letters(printed));
        var readings = PdfChartReader.Read(pdf.ToBytes(), Chart with { AnchorNames = true, CodePattern = null }, NameOf);
        Assert.Equal([("Broken Brick", Red), ("Moss", Green)], readings.Select(r => (r.Label, r.Colour)));
        Assert.Equal((Red, 0), (readings[0].Crop.Median, readings[0].Page)); // the sheet shows the first chip that agrees
    }
}
