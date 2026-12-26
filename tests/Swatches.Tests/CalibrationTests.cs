using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches.Tests;

public class CalibrationTests
{
    private static readonly Gate Gate = new(2.5m, 5, 10);

    [Fact]
    public void Nine_of_ten_differences_are_at_most_p90()
    {
        Assert.Equal(new Differences(10, 5.5, 9, 10), Differences.Of(Enumerable.Range(1, 10).Select(i => (double)i).Reverse()));
        Assert.Equal(new Differences(11, 6, 10, 11), Differences.Of(Enumerable.Range(1, 11).Select(i => (double)i)));
    }

    [Theory]
    [InlineData(10, 2.5, 5.0, null)]
    [InlineData(9, 9, 9, "n=9 < 10")]
    [InlineData(10, 2.51, 9, "median 2.51 > 2.5")]
    [InlineData(10, 2.5, 5.1, "p90 5.10 > 5")]
    public void The_gate_names_the_first_limit_that_is_missed(int n, double median, double p90, string? refusal) =>
        Assert.Equal(refusal, Calibration.Refusal(new Differences(n, median, p90, 99), Gate));

    [Fact]
    public void A_gradient_is_read_where_most_tiles_come_nearest_to_their_known_colours()
    {
        var tile = Gradient("#000000", "#C0C0C0");
        var known = tile.ColourAt(0.34m)!.Value;
        var fit = Calibration.Fit(TileLayout.Horizontal, [(tile, known), (tile, known), (tile, new Rgb(255, 0, 0))]);
        Assert.Equal((0.34m, 0.0, 49), (fit.Position, fit.Differences.Median, fit.Curve.Count));
        Assert.Null(Calibration.Fit(TileLayout.Horizontal, []).Position);
    }

    [Fact]
    public void Of_positions_with_one_median_the_better_p90_wins_and_then_the_first()
    {
        var (even, tile) = (Gradient("#404040", "#404040"), Gradient("#000000", "#C0C0C0"));
        Assert.Equal(0.5m, Calibration.Fit(TileLayout.Vertical, [(even, new Rgb(64, 64, 64)), (even, new Rgb(64, 64, 64)), (tile, tile.ColourAt(0.5m)!.Value)]).Position);
        Assert.Equal(0.02m, Calibration.Fit(TileLayout.Vertical, [(even, new Rgb(70, 64, 64))]).Position);
    }

    [Fact]
    public void Svg_sets_calibrate_together_and_others_as_configured()
    {
        var chart = Chart(("Base", ["Base", "Layer"]));
        Assert.Equal(["Dry", "Spray"], Calibration.GroupOf(chart, "Spray"));
        Assert.Equal(["Base", "Layer"], Calibration.GroupOf(chart, "Base"));
        Assert.Equal(["Layer"], Calibration.GroupOf(chart, "Layer"));
        Assert.Empty(Calibration.FindFaults(chart));
    }

    [Theory]
    [InlineData("Base", "", "names no set")]
    [InlineData("Air", "Base", "without a layout: Air")]
    [InlineData("Base", "Air", "without a layout: Air")]
    [InlineData("Base", "Shade", "mixes layouts")]
    [InlineData("Dry", "Spray", "calibrate together")]
    public void A_wrong_group_is_named(string set, string member, string fault) =>
        Assert.Contains(fault, Assert.Single(Calibration.FindFaults(Chart((set, member == "" ? [] : [member])))), StringComparison.Ordinal);

    private static TileMeasurement Gradient(string from, string to) => new(TileLayout.Horizontal, null, [new(0.02m, from), new(0.98m, to)], null);

    private static GwTiles Chart((string Set, string[] With) group) => new()
    {
        Id = "gw-tiles", Gate = Gate,
        Layouts = new Dictionary<string, TileLayout>(StringComparer.Ordinal)
        {
            ["Base"] = TileLayout.Flat, ["Layer"] = TileLayout.Flat, ["Shade"] = TileLayout.Vertical, ["Spray"] = TileLayout.Svg, ["Dry"] = TileLayout.Svg,
        },
        CalibrateWith = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [group.Set] = group.With },
    };
}
