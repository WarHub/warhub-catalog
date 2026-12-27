using WarHub.Catalog.Core;
using static WarHub.Catalog.Swatches.Tests.TestPictures;

namespace WarHub.Catalog.Swatches.Tests;

public class GridImageReaderTests
{
    // Three columns and two rows of cells, 20.5 by 20 pixels, from (10, 5). Each has a black line as its text; the third cell is blank paper, as even as a JPEG keeps it.
    private static readonly GridImage Chart = new()
    {
        Id = "grid", Url = "file://grid",
        Grid = new(20.5, 20, Cols: 3, Rows: 2, OriginX: 10, OriginY: 5),
        Codes = new("A", ["1", "2", "3", "4", "5"]),
        Sample = new(0.1, 0.4, 0.9, 0.9),
    };

    private static byte[] Picture(int width = 72) => Draw(width, 45, (x, y) =>
    {
        var (column, row) = ((int)Math.Floor((x - 10) / 20.5), (y - 5) / 20);
        if (x < 10 || y < 5 || column > 2 || (column, row) == (2, 0)) return x % 2 == 0 ? White : new Rgb(250, 250, 250);
        return (y - 5) % 20 < 4 ? Black : new Rgb((byte)(50 * column), (byte)(100 * row), 200);
    }).ToPng();

    [Fact]
    public void A_cell_has_the_code_of_its_place_and_a_blank_one_uses_its_code_up()
    {
        var readings = GridImageReader.Read(Picture(), Chart);
        Assert.Equal("A1 #0000C8, A2 #3200C8, A4 #0064C8, A5 #3264C8", Show(readings));
        Assert.Equal([20, 21, 20, 21], readings.Select(r => r.Crop.Width)); // the crop is the whole cell, its edges rounded one by one
    }

    [Fact]
    public void A_place_without_a_paint_takes_no_code()
    {
        var readings = GridImageReader.Read(Picture(), Chart with { SkipCells = [1], Codes = null, Names = ["One", "Two", "Three"] });
        Assert.Equal("One #0000C8, Three #0064C8", Show(readings));
    }

    [Fact]
    public void Codes_can_count_up() =>
        Assert.Equal("B007 #0000C8, B008 #3200C8", Show(GridImageReader.Read(Picture(), Chart with { Codes = new("B", Start: 7, Pad: 3, MaxCount: 2) })));

    [Fact]
    public void Chips_in_no_order_are_read_where_a_person_found_them()
    {
        var places = new Dictionary<string, Corner>(StringComparer.Ordinal) { ["B2"] = new(30, 25), ["B1"] = new(10, 5) };
        Assert.Equal("B2 #3264C8, B1 #0000C8", Show(GridImageReader.Read(Picture(), Chart with { Codes = null, Grid = new(20, 20), Places = places })));
    }

    [Fact]
    public void A_cell_beyond_the_picture_is_left_out() => Assert.Equal("A1 #0000C8, A4 #0064C8", Show(GridImageReader.Read(Picture(width: 50), Chart)));

    [Fact]
    public void A_run_of_tones_is_read_in_equal_slices()
    {
        var picture = Draw(100, 20, (x, y) => y < 4 ? Black : new Rgb((byte)(x < 33 ? 0 : x < 67 ? 100 : 200), 0, 0)).ToPng();
        var chart = Chart with
        {
            Grid = new(100, 20, Cols: 1, Rows: 1), GradientStops = 3, Sample = new(0, 0.5, 1, 1),
        };
        var reading = Assert.Single(GridImageReader.Read(picture, chart));
        Assert.Equal([new(0.167m, "#000000"), new(0.5m, "#640000"), new(0.833m, "#C80000")], reading.Stops);
        Assert.Equal((new Rgb(100, 0, 0), Confidence.High), (reading.Colour, reading.Confidence));
    }

    [Fact]
    public void On_a_page_of_a_pdf_the_grid_is_in_points()
    {
        var pdf = new TestPdf().Page().Page().Box(Red, 60, 40, 30, 20).Text("printed", 62, 42).ToBytes();
        var chart = Chart with { Page = 1, Grid = new(30, 20, Cols: 1, Rows: 1, OriginX: 60, OriginY: 40), Sample = new(0.1, 0.6, 0.9, 0.9) };
        var reading = Assert.Single(GridImageReader.Read(pdf, chart));
        Assert.Equal((Red, 1), (reading.Colour, reading.Page));
    }

    private static string Show(IEnumerable<Reading> readings) => string.Join(", ", readings.Select(r => $"{r.Label} {r.Colour.Hex}"));
}
